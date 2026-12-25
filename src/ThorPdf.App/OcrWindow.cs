using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ThorPdf.App.Engine;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>Lo que resultó del OCR, antes de agregarlo al documento.</summary>
internal sealed class OcrSummary
{
    public int Words { get; set; }
    public List<int> Read { get; } = [];
    public List<int> WithText { get; } = [];
    public List<int> AlreadyRead { get; } = [];

    /// <summary>Se reconocieron, pero no se encontró ninguna letra: una foto, o una hoja en blanco.</summary>
    public List<int> Empty { get; } = [];

    /// <summary>No se pudieron dibujar o leer.</summary>
    public List<int> Failed { get; } = [];

    /// <summary>Se leyeron con poca seguridad.</summary>
    public List<int> Doubtful { get; } = [];

    public long Before { get; set; }
    public long After { get; set; }

    public const int DoubtfulBelow = 70;

    public void Add(int page, OcrPageResult result)
    {
        (result.Outcome switch
        {
            OcrOutcome.HasText => WithText,
            OcrOutcome.AlreadyRead => AlreadyRead,
            _ => result.Words > 0 ? Read : Empty,
        }).Add(page);
        Words += result.Words;
        if (result.Words > 0 && result.Confidence < DoubtfulBelow) Doubtful.Add(page);
    }

    /// <summary>«12,4 MB → 12,6 MB (+0,2 MB, +1,6 %)».</summary>
    public string Sizes
    {
        get
        {
            // En KB se resta lo que se muestra: «85 → 88 KB (+2 KB)» parecería un error de cuentas.
            long difference = Math.Max(Before, After) < 1 << 20 ? (After / 1024 - Before / 1024) * 1024 : After - Before;
            string sign = difference < 0 ? "−" : "+";
            string percent = (Before == 0 ? 0 : 100.0 * Math.Abs(After - Before) / Before).ToString("0.#", CultureInfo.CurrentCulture);
            return $"{MainWindow.FormatSize(Before)} → {MainWindow.FormatSize(After)} ({sign}{MainWindow.FormatSize(Math.Abs(difference))}, {sign}{percent} %)";
        }
    }

    public IEnumerable<string> Lines()
    {
        if (Read.Count > 0) yield return L.F($"{Words} palabras reconocidas en {Read.Count} página(s): {ConversionNotes.Pages(Read)}.");
        if (After > 0) yield return L.T("Tamaño del PDF: ") + Sizes;
        if (WithText.Count > 0) yield return L.F($"{WithText.Count} página(s) omitida(s) porque ya tienen texto: {ConversionNotes.Pages(WithText)}.");
        if (AlreadyRead.Count > 0) yield return L.F($"{AlreadyRead.Count} página(s) omitida(s) porque ya tenían un OCR: {ConversionNotes.Pages(AlreadyRead)}.");
        if (Empty.Count > 0) yield return L.F($"{Empty.Count} página(s) sin letras que reconocer: {ConversionNotes.Pages(Empty)}.");
        if (Doubtful.Count > 0) yield return L.F($"Conviene revisar estas páginas, se leyeron con poca seguridad: {ConversionNotes.Pages(Doubtful)}.");
        if (Failed.Count > 0) yield return L.F($"No se pudieron procesar y quedan como estaban: {ConversionNotes.Pages(Failed)}.");
    }
}

/// <summary>
/// Reconocer texto (OCR): qué páginas, avance, cancelar en cualquier momento y, antes de tocar el documento, qué se obtuvo y cuánto pesará. El trabajo se hace en un motor aparte que se cierra
/// al terminar: cancelar es cerrarlo, y con él se va su memoria.
/// </summary>
public sealed class OcrWindow : Window
{
    private readonly ComboBox _language = new() { Width = 220 };
    private readonly RadioButton _all = new() { Content = L.T("Todo el documento"), IsChecked = true, GroupName = "pages" };
    private readonly RadioButton _current = new() { GroupName = "pages", Margin = new Thickness(0, 4, 0, 0) };
    private readonly RadioButton _some = new() { Content = L.T("Páginas:"), GroupName = "pages", VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _pages = new() { Width = 200 };
    private readonly CheckBox _skip = new() { Content = L.T("Omitir las páginas que ya tienen texto"), IsChecked = true, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _again = PageDialogParts.Note(L.T("Se volverán a leer las imágenes de todas las páginas elegidas. El texto de un OCR anterior se reemplaza y el digital no se toca: nada queda dos veces."));
    private readonly TextBlock _error = PageDialogParts.Error();
    private readonly ProgressBar _progress = new() { Height = 8, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly StackPanel _options, _working, _result;
    private readonly Button _start = new() { Content = L.T("Reconocer texto"), IsDefault = true };
    private readonly Button _add = new() { Content = L.T("Agregar al documento"), IsDefault = true, Visibility = Visibility.Collapsed };
    private readonly Button _cancel = new() { Content = L.T("Cancelar"), IsCancel = true };
    private readonly Func<Task<byte[]?>> _getDocument;
    private readonly Func<byte[], Task> _save;
    private readonly int _pageCount, _currentPage;
    private CancellationTokenSource? _cts;
    private byte[]? _recognized;
    private bool _adding;

    /// <param name="currentPage">Desde 1.</param>
    /// <param name="getDocument">El documento con sus cambios; null si la persona se arrepintió de escribir la contraseña.</param>
    /// <param name="save">Recibe el resultado, solo si se acepta.</param>
    public OcrWindow(string title, int pageCount, int currentPage, Func<Task<byte[]?>> getDocument, Func<byte[], Task> save)
    {
        (_pageCount, _currentPage, _getDocument, _save) = (pageCount, currentPage, getDocument, save);
        PageDialogParts.Prepare(this, L.T("Reconocer texto (OCR)"));
        _language.Items.Add(L.T("Español e inglés"));
        _language.Items.Add(L.T("Español"));
        _language.Items.Add(L.T("Inglés"));
        _language.SelectedIndex = 0;
        _current.Content = L.F($"Página actual ({currentPage})");
        AutomationProperties.SetName(_pages, L.T("Páginas a reconocer"));
        AutomationProperties.SetName(_progress, L.T("Avance del OCR"));
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _pages.GotFocus += (_, _) => _some.IsChecked = true;
        _again.Visibility = Visibility.Collapsed;
        _skip.Checked += (_, _) => _again.Visibility = Visibility.Collapsed;
        _skip.Unchecked += (_, _) => _again.Visibility = Visibility.Visible;
        _start.SetResourceReference(StyleProperty, "AccentButtonStyle");
        _add.SetResourceReference(StyleProperty, "AccentButtonStyle");
        _start.Click += async (_, _) => await RunAsync();
        _add.Click += async (_, _) => await AddAsync();
        _cancel.Click += (_, _) => Close();

        _options = new StackPanel
        {
            Children =
            {
                PageDialogParts.Row(L.T("Idioma:"), _language),
                new TextBlock { Text = L.T("Páginas:"), Margin = new Thickness(0, 14, 0, 4) },
                _all,
                _current,
                new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0), Children = { _some, new Border { Width = 8 }, _pages } },
                new TextBlock { Text = L.T("Ejemplos: 3   ·   1-5   ·   1,3,8-10"), Opacity = 0.7, FontSize = 12, Margin = new Thickness(24, 2, 0, 0) },
                _skip,
                _again,
                _error,
                PageDialogParts.Note(L.T("El aspecto de las páginas no cambia: se agrega el texto reconocido, invisible, sobre cada palabra, para poder buscar, seleccionar y copiar. Todo ocurre en este equipo, " +
                                         "sin conexión. Antes de agregarlo verá el resultado y cuánto pesará el PDF.")),
            },
        };
        _working = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 14, 0, 0), Children = { _progress, _status } };
        _result = new StackPanel { Visibility = Visibility.Collapsed };
        Content = new StackPanel
        {
            Margin = new Thickness(20), Width = 460,
            Children =
            {
                new TextBlock { Text = L.F($"«{title}» · {pageCount} páginas"), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                _options,
                _working,
                _result,
                PageDialogParts.Buttons(_start, _add, _cancel),
            },
        };
        Closing += (_, e) =>
        {
            if (_adding) e.Cancel = true; // está entregando el resultado: es un instante, y a medias no se puede dejar
            else _cts?.Cancel();
        };
    }

    private string Languages => _language.SelectedIndex switch { 1 => "spa", 2 => "eng", _ => "spa+eng" };

    /// <summary>Las páginas elegidas, en orden y sin repetir; null, y se dice por qué, si lo escrito no sirve.</summary>
    internal int[]? ChosenPages()
    {
        _error.Text = "";
        if (_all.IsChecked == true) return [.. Enumerable.Range(0, _pageCount)];
        if (_current.IsChecked == true) return [_currentPage - 1];
        if (PageRanges.TryParse(_pages.Text, _pageCount, out int[] pages, out string error)) return [.. pages.Order()];
        _error.Text = error;
        _pages.Focus();
        return null;
    }

    private void Switch(UIElement shown)
    {
        foreach (var part in new UIElement[] { _options, _working, _result }) part.Visibility = part == shown ? Visibility.Visible : Visibility.Collapsed;
        _start.Visibility = shown == _options ? Visibility.Visible : Visibility.Collapsed;
        _add.Visibility = shown == _result && _recognized is not null ? Visibility.Visible : Visibility.Collapsed;
        _cancel.Content = shown == _result ? (_recognized is null ? L.T("Cerrar") : L.T("Descartar")) : L.T("Cancelar");
    }

    internal async Task RunAsync()
    {
        if (_cts is not null || ChosenPages() is not { } pages) return;
        bool skip = _skip.IsChecked == true;
        string languages = Languages;
        (_progress.Value, _progress.Maximum) = (0, pages.Length);
        _status.Text = L.T("Preparando el documento…");
        Switch(_working);
        var stop = _cts = new CancellationTokenSource();
        try
        {
            byte[]? pdf = await _getDocument();
            if (pdf is null)
            {
                Switch(_options);
                return;
            }
            stop.Token.ThrowIfCancellationRequested();
            var summary = new OcrSummary { Before = pdf.LongLength };
            await using (var client = await RenderClient.StartAsync(probeDirectory: null, stop.Token))
            {
                await client.OpenAsync(pdf, null, stop.Token);
                pdf = null;
                var clock = new Stopwatch();
                int read = 0;
                for (int n = 0; n < pages.Length; n++)
                {
                    int page = pages[n];
                    _status.Text = L.F($"Reconociendo la página {page + 1} ({n + 1} de {pages.Length})…") + Left(clock, read, pages.Length - n);
                    try
                    {
                        clock.Start();
                        var result = await client.OcrPageAsync(new OcrPageRequest(page, languages, skip), stop.Token);
                        clock.Stop();
                        summary.Add(page + 1, result);
                        if (result.Outcome == OcrOutcome.Read) read++;
                    }
                    catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.PageError)
                    {
                        summary.Failed.Add(page + 1); // una página dañada no debe perder lo reconocido en las demás
                    }
                    _progress.Value = n + 1;
                }
                if (summary.Words > 0)
                {
                    _status.Text = L.T("Preparando el resultado…");
                    _recognized = await client.SaveWithChangesAsync(stop.Token);
                    summary.After = _recognized.LongLength;
                }
            }
            ShowResult(summary);
        }
        catch (OperationCanceledException)
        {
            // La ventana ya se cerró: no se guardó nada y el motor del OCR se cerró con todo lo suyo.
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException)
        {
            if (stop.IsCancellationRequested) return;
            Switch(_options);
            ErrorDialog.Show(this, L.T("No se pudo completar el OCR."), ex);
        }
        finally
        {
            _cts = null;
            stop.Dispose();
        }
    }

    /// <summary>Cuánto falta, cuando ya hay con qué calcularlo.</summary>
    private static string Left(Stopwatch clock, int read, int pages)
    {
        if (read < 3) return "";
        double seconds = clock.Elapsed.TotalSeconds / read * pages;
        return " " + (seconds < 60 ? L.T("Falta menos de un minuto.") : L.F($"Faltan unos {Math.Ceiling(seconds / 60):0} minutos."));
    }

    private void ShowResult(OcrSummary summary)
    {
        _result.Children.Clear();
        string heading = _recognized is not null ? L.T("Texto reconocido. ¿Agregarlo al documento?")
            : summary.WithText.Count + summary.AlreadyRead.Count > 0 && summary.Empty.Count + summary.Failed.Count == 0 ? L.T("No hizo falta: las páginas ya tienen texto.")
            : L.T("No se reconoció texto en las páginas elegidas.");
        var title = new TextBlock { Text = heading, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 4) };
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        AutomationProperties.SetLiveSetting(title, AutomationLiveSetting.Polite);
        _result.Children.Add(title);
        foreach (string line in summary.Lines()) _result.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        if (_recognized is not null)
        {
            _result.Children.Add(PageDialogParts.Note(L.T("Quedará en el documento abierto hasta que pulse Guardar (un PDF con contraseña, en una copia nueva). Revise el texto: el OCR puede equivocarse.")));
        }
        Switch(_result);
        (_recognized is null ? _cancel : _add).Focus();
    }

    internal async Task AddAsync()
    {
        if (_recognized is not { } pdf || _adding) return;
        _add.IsEnabled = _cancel.IsEnabled = false;
        _adding = true;
        try
        {
            await _save(pdf);
            _recognized = null;
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException)
        {
            ErrorDialog.Show(this, L.T("No se pudo completar el OCR."), ex);
        }
        finally
        {
            _adding = false;
            _add.IsEnabled = _cancel.IsEnabled = true;
        }
        if (_recognized is null) Close();
    }

    /// <summary>Para las pruebas: elige las páginas (null, todo; vacío, la actual).</summary>
    internal void Choose(string? pages, bool skip)
    {
        (pages is null ? _all : pages.Length == 0 ? _current : _some).IsChecked = true;
        if (pages is { Length: > 0 }) _pages.Text = pages;
        _skip.IsChecked = skip;
    }

    internal (bool Working, double Done, string Error, string[] Result, bool CanAdd) State => (_working.Visibility == Visibility.Visible, _progress.Value, _error.Text,
        [.. _result.Children.OfType<TextBlock>().Select(t => t.Text)], _add.Visibility == Visibility.Visible);
}
