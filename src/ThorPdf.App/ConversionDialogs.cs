using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ThorPdf.Core.Conversion;
using TextBlock = System.Windows.Controls.TextBlock;

namespace ThorPdf.App;

/// <summary>Con qué se convierte a Word.</summary>
public enum WordEngine
{
    /// <summary>Microsoft Word si está y puede abrir el documento; si no, THOR PDF.</summary>
    Automatic,
    BuiltIn,
    Word,
}

/// <summary>
/// Un trabajo largo con su avance y un botón para cancelarlo. Mientras dura, la ventana principal espera; el trabajo no toca el documento original y quien lo
/// hace es responsable de no dejar nada a medias. Cerrar la ventana es cancelar.
/// </summary>
internal sealed class ProgressDialog : Window
{
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _bar = new() { Height = 8, Margin = new Thickness(0, 12, 0, 0), Minimum = 0, Maximum = 1, IsIndeterminate = true };
    private readonly Button _cancel = new() { Content = L.T("Cancelar"), IsCancel = true };
    private readonly CancellationTokenSource _stop = new();
    private bool _finished;

    private ProgressDialog(string title, string first)
    {
        PageDialogParts.Prepare(this, title);
        _text.Text = first;
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(_bar, title);
        Content = new StackPanel { Margin = new Thickness(20), Width = 420, Children = { _text, _bar, PageDialogParts.Buttons(_cancel) } };
        _cancel.Click += (_, _) => Stop();
        Closing += (_, e) =>
        {
            if (_finished) return;
            e.Cancel = true; // se cierra sola cuando el trabajo de verdad termina
            Stop();
        };
    }

    private void Stop()
    {
        if (_stop.IsCancellationRequested) return;
        _cancel.IsEnabled = false;
        _text.Text = L.T("Cancelando…");
        _bar.IsIndeterminate = true;
        _stop.Cancel();
    }

    internal void Show(string text, double done)
    {
        if (_stop.IsCancellationRequested) return;
        _text.Text = text;
        _bar.IsIndeterminate = done < 0;
        if (done >= 0) _bar.Value = Math.Clamp(done, 0, 1);
    }

    /// <summary>Hace el trabajo con la ventana a la vista. Los errores, y la cancelación, llegan a quien lo pidió.</summary>
    /// <param name="work">Recibe cómo contar el avance (de 0 a 1, o negativo si no se sabe) y el aviso de que se canceló.</param>
    internal static T Run<T>(Window owner, string title, string first, Func<Action<string, double>, CancellationToken, Task<T>> work)
    {
        var dialog = new ProgressDialog(title, first) { Owner = owner };
        Task<T>? task = null;
        dialog.Loaded += async (_, _) =>
        {
            try
            {
                task = work(dialog.Show, dialog._stop.Token);
                await task;
            }
            catch (Exception) when (task is not null)
            {
                // La ve quien espera el resultado.
            }
            finally
            {
                dialog._finished = true;
                dialog.Close();
            }
        };
        dialog.ShowDialog();
        dialog._stop.Dispose();
        return task!.GetAwaiter().GetResult();
    }
}

/// <summary>Una pregunta con varias maneras de hacer lo mismo: qué da cada una y qué cuesta. La elegida queda recordada.</summary>
internal abstract class ModeDialog : Window
{
    private readonly RadioButton[] _modes;
    protected int Chosen { get; private set; } = -1;

    protected ModeDialog(string title, string question, string note, int selected, params (string Id, string Label, string Detail)[] modes)
    {
        PageDialogParts.Prepare(this, title);
        _modes = [.. modes.Select(m => Option(m.Id, m.Label, m.Detail))];
        _modes[selected].IsChecked = true;
        var go = new Button { Content = L.T("Continuar…"), IsDefault = true };
        go.SetResourceReference(StyleProperty, "AccentButtonStyle");
        go.Click += (_, _) =>
        {
            Chosen = Array.FindIndex(_modes, m => m.IsChecked == true);
            DialogResult = true;
        };
        var heading = new TextBlock { Text = question, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        var panel = new StackPanel { Margin = new Thickness(20), Width = 460, Children = { heading } };
        foreach (var m in _modes) panel.Children.Add(m);
        panel.Children.Add(PageDialogParts.Note(note));
        panel.Children.Add(PageDialogParts.Buttons(go, new Button { Content = L.T("Cancelar"), IsCancel = true }));
        Content = panel;
        Loaded += (_, _) => _modes[selected].Focus();
    }

    private static RadioButton Option(string id, string label, string detail)
    {
        var option = new RadioButton
        {
            GroupName = "modalidad", Margin = new Thickness(0, 14, 0, 0), VerticalContentAlignment = VerticalAlignment.Top,
            Content = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = label, FontWeight = FontWeights.SemiBold },
                    new TextBlock { Text = detail, Opacity = 0.75, TextWrapping = TextWrapping.Wrap },
                },
            },
        };
        AutomationProperties.SetName(option, label + ". " + detail);
        AutomationProperties.SetAutomationId(option, "modalidad-" + id);
        return option;
    }
}

/// <summary>Cómo debe quedar el documento de Word.</summary>
internal sealed class WordModeDialog : ModeDialog
{
    private WordModeDialog(WordMode mode)
        : base(L.T("Exportar a Word"), L.T("¿Cómo debe quedar el documento?"), L.T("Convierte THOR PDF en este equipo. El PDF no se modifica. Al terminar verá qué conviene revisar."), (int)mode,
            (nameof(WordMode.Editable), L.T("Editable"), L.T("Texto corrido, para seguir escribiendo. Las páginas pueden cortarse en otro lugar que en el PDF.")),
            (nameof(WordMode.Balanced), L.T("Equilibrada (recomendada)"), L.T("Texto, tablas e imágenes editables, con cada página parecida a la original.")),
            (nameof(WordMode.Layout), L.T("Conservar diseño"), L.T("Lo más parecido posible al original. El texto queda en cuadros, así que editarlo cuesta más; las páginas escaneadas quedan como imagen.")))
    {
    }

    /// <summary>La modalidad elegida, o null si se arrepintió.</summary>
    public static WordMode? Ask(Window owner)
    {
        var dialog = new WordModeDialog(Preferences.WordMode) { Owner = owner };
        return dialog.ShowDialog() == true ? Preferences.WordMode = (WordMode)dialog.Chosen : null;
    }
}

/// <summary>Cómo debe quedar el libro de Excel.</summary>
internal sealed class SheetModeDialog : ModeDialog
{
    private SheetModeDialog(SheetMode mode)
        : base(L.T("Exportar a Excel"), L.T("¿Qué quiere llevar a Excel?"),
            L.T("Los montos, porcentajes y fechas claros quedan como tales. Códigos, RUT y todo lo dudoso quedan como texto, tal como están escritos. No se crean fórmulas."), (int)mode,
            (nameof(SheetMode.Pages), L.T("Una hoja por página (recomendada)"), L.T("Todo el texto y las tablas de cada página, para no perder nada.")),
            (nameof(SheetMode.Tables), L.T("Solo las tablas"), L.T("Cada tabla en su propia hoja. El resto del texto no se incluye.")),
            (nameof(SheetMode.Joined), L.T("Solo las tablas, unidas"), L.T("Si una tabla sigue en la página siguiente, queda completa en una sola hoja, sin repetir los títulos.")),
            (nameof(SheetMode.Picture), L.T("Conservar diseño"), L.T("La imagen de cada página: sirve para mirar o imprimir, no para calcular ni editar.")))
    {
    }

    /// <summary>La modalidad elegida, o null si se arrepintió.</summary>
    public static SheetMode? Ask(Window owner)
    {
        var dialog = new SheetModeDialog(Preferences.SheetMode) { Owner = owner };
        return dialog.ShowDialog() == true ? Preferences.SheetMode = (SheetMode)dialog.Chosen : null;
    }
}

/// <summary>Lo que se logró y, aparte, lo que conviene revisar.</summary>
internal sealed record ConversionNotes(string[] Done, string[] Review)
{
    public override string ToString() => string.Join("\n", [.. Done, .. Review]);

    public static ConversionNotes ForWord(ConversionReport report, WordMode mode)
    {
        var done = new List<string> { L.F($"{report.Pages} página(s) convertida(s).") };
        if (report.Pictures > 0) done.Add(L.F($"{report.Pictures} imagen(es) incorporada(s)."));
        if (report.Tables > 0) done.Add(L.F($"{report.Tables} tabla(s) reconocida(s)."));
        if (report.Links > 0) done.Add(L.F($"{report.Links} vínculo(s) conservado(s)."));

        var review = new List<string>();
        if (report.PicturePages.Count > 0)
        {
            review.Add(L.F($"{report.PicturePages.Count} página(s) sin texto quedaron como imagen: para poder editarlas, aplique OCR antes de convertir. Páginas: {Pages(report.PicturePages)}."));
        }
        if (report.LabelsInPictures.Count > 0) review.Add(L.F($"Los rótulos de algunos dibujos quedaron dentro de su imagen y no se pueden editar. Páginas: {Pages(report.LabelsInPictures)}."));
        Common(report, review);
        if (mode == WordMode.Layout) review.Add(L.T("El texto está en cuadros puestos en su lugar: para cambios grandes conviene la modalidad «Equilibrada»."));
        return new ConversionNotes([.. done], [.. review]);
    }

    public static ConversionNotes ForSheets(ConversionReport report, SheetMode mode)
    {
        var done = new List<string> { L.F($"{report.Pages} página(s) convertida(s) en {report.Sheets} hoja(s).") };
        if (report.Tables > 0) done.Add(L.F($"{report.Tables} tabla(s) reconocida(s)."));
        if (report.JoinedTables > 0) done.Add(L.F($"{report.JoinedTables} continuación(es) de tabla unida(s) a la página anterior."));

        var review = new List<string>();
        if (mode == SheetMode.Picture) review.Add(L.T("Las hojas son solo imágenes: no se pueden editar ni calcular. Para trabajar con los datos, elija otra modalidad."));
        else if (report.PicturePages.Count > 0)
        {
            review.Add(L.F($"{report.PicturePages.Count} página(s) sin texto: aplique OCR antes de convertir para obtener sus datos. Páginas: {Pages(report.PicturePages)}."));
        }
        if (report.PagesWithoutTables.Count > 0) review.Add(L.F($"Páginas sin tablas, no incluidas: {Pages(report.PagesWithoutTables)}."));
        if (report.TextLeftOut.Count > 0) review.Add(L.F($"El texto que rodea a las tablas no se incluyó. Páginas: {Pages(report.TextLeftOut)}."));
        if (report.AmbiguousCells > 0) review.Add(L.F($"{report.AmbiguousCells} celda(s) admitían dos lecturas, como 05/06/2026 o 1.250: quedaron como texto."));
        if (report.CellsByRegion > 0)
        {
            string sample = 1250.ToString("N0", CultureInfo.CurrentCulture);
            review.Add(L.F($"{report.CellsByRegion} número(s) sin más pistas se leyeron como se escriben en este Windows: {sample} es mil doscientos cincuenta."));
        }
        Common(report, review);
        return new ConversionNotes([.. done], [.. review]);
    }

    public static ConversionNotes ForSlides(ConversionReport report)
    {
        var review = new List<string>();
        if (report.BlankPages.Count > 0) review.Add(L.F($"Páginas en blanco también en el PDF: {Pages(report.BlankPages)}."));
        Common(report, review);
        return new ConversionNotes([L.F($"{report.Pages} diapositiva(s), una por página, con su imagen exacta."), L.T("El texto de cada página está en las notas del orador. El de la diapositiva no se puede editar.")], [.. review]);
    }

    public static ConversionNotes ForText(ConversionReport report)
    {
        var review = new List<string>();
        if (report.PicturePages.Count > 0) review.Add(L.F($"{report.PicturePages.Count} página(s) sin texto: si son escaneadas, aplique primero el OCR. Páginas: {Pages(report.PicturePages)}."));
        Common(report, review);
        return new ConversionNotes([L.F($"Texto de {report.Pages} página(s), en orden de lectura.")], [.. review]);
    }

    private static void Common(ConversionReport report, List<string> review)
    {
        if (report.RecognizedPages.Count > 0) review.Add(L.F($"{report.RecognizedPages.Count} página(s) con texto reconocido por OCR: puede tener errores de lectura. Páginas: {Pages(report.RecognizedPages)}."));
        if (report.Fonts.Count > 0)
        {
            review.Add(L.T("Fuentes que no están en este equipo, reemplazadas por una parecida: ") + string.Join(", ", report.Fonts.Take(6).Select(f => $"{f.Key} → {f.Value}")) + (report.Fonts.Count > 6 ? "…" : "."));
        }
        if (report.PicturesLeftOut > 0) review.Add(L.F($"{report.PicturesLeftOut} imagen(es) no incluida(s) porque el archivo habría quedado demasiado grande."));
        if (report.CutPages.Count > 0) review.Add(L.F($"Páginas con demasiado contenido, incompletas: {Pages(report.CutPages)}."));
        if (report.HiddenWords > 0) review.Add(L.T("El PDF tiene texto tapado o invisible: no se incluyó."));
    }

    /// <summary>«1, 5-7, 12…»: las páginas, sin llenar la pantalla.</summary>
    internal static string Pages(IEnumerable<int> pages)
    {
        var parts = new List<(int From, int To)>();
        foreach (int p in pages)
        {
            if (parts.Count > 0 && parts[^1].To == p - 1) parts[^1] = (parts[^1].From, p);
            else parts.Add((p, p));
        }
        return string.Join(", ", parts.Take(12).Select(p => p.From == p.To ? $"{p.From}" : $"{p.From}-{p.To}")) + (parts.Count > 12 ? "…" : "");
    }
}

/// <summary>Cómo terminó la conversión: dónde quedó, qué se logró y qué conviene revisar.</summary>
internal sealed class ConversionReportDialog : Window
{
    internal ConversionReportDialog(string title, string path, ConversionNotes notes)
    {
        PageDialogParts.Prepare(this, title);
        var panel = new StackPanel { Width = 480 };
        panel.Children.Add(Heading(L.T("Archivo guardado"), 16, 0, AutomationHeadingLevel.Level1));
        panel.Children.Add(new TextBox { Text = path, IsReadOnly = true, BorderThickness = new Thickness(0), Background = null, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0), Margin = new Thickness(0, 4, 0, 0) });
        foreach (string line in notes.Done) panel.Children.Add(Line(line));
        if (notes.Review.Length > 0)
        {
            panel.Children.Add(Heading(L.T("Conviene revisar"), 14, 16, AutomationHeadingLevel.Level2));
            foreach (string line in notes.Review) panel.Children.Add(Line(line));
        }
        var folder = new Button { Content = L.T("Abrir la carpeta") };
        folder.Click += (_, _) => DialogResult = true;
        var close = new Button { Content = L.T("Cerrar"), IsDefault = true, IsCancel = true };
        var buttons = PageDialogParts.Buttons(folder, close);
        DockPanel.SetDock(buttons, Dock.Bottom);
        Content = new DockPanel
        {
            Margin = new Thickness(20),
            Children = { buttons, new ScrollViewer { Content = panel, MaxHeight = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false } },
        };
        Loaded += (_, _) => close.Focus();
    }

    private static TextBlock Heading(string text, double size, double above, AutomationHeadingLevel level)
    {
        var heading = new TextBlock { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, above, 0, 0) };
        AutomationProperties.SetHeadingLevel(heading, level);
        return heading;
    }

    private static DockPanel Line(string text)
    {
        var dot = new TextBlock { Text = "•", Margin = new Thickness(4, 0, 8, 0) };
        DockPanel.SetDock(dot, Dock.Left);
        return new DockPanel { Margin = new Thickness(0, 6, 0, 0), Children = { dot, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } } };
    }

    /// <summary>Muestra el informe. True si la persona quiere abrir la carpeta.</summary>
    public static bool Show(Window owner, string title, string path, ConversionNotes notes) => new ConversionReportDialog(title, path, notes) { Owner = owner }.ShowDialog() == true;
}
