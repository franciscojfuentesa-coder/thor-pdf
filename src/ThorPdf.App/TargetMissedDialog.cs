using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ThorPdf.App;

/// <summary>Qué hacer cuando no se llegó al tamaño pedido.</summary>
public enum TargetMissed
{
    Cancel,
    Save,
    Adjust,
}

/// <summary>
/// No se llegó al tamaño pedido. Antes era una línea roja sobre la comparación, y se guardaba sin haberla visto: ahora hay que decidir. Ningún botón es el de Enter, para
/// que no se acepte sin leer.
/// </summary>
public sealed class TargetMissedDialog : Window
{
    private readonly List<string> _lines = [];
    private readonly Button _save = new() { Content = L.T("Guardar de todas formas") }, _adjust = new() { Content = L.T("Ajustar configuración") }, _cancel = new() { Content = L.T("Cancelar"), IsCancel = true };
    private TargetMissed _answer;

    /// <param name="useful">Si lo logrado pesa bastante menos que el original: si no, guardarlo no sirve de nada.</param>
    internal TargetMissedDialog(long wanted, long original, long best, bool useful)
    {
        PageDialogParts.Prepare(this, L.T("Comprimir PDF"));
        var heading = new TextBlock { Text = L.T("No se pudo alcanzar el tamaño solicitado"), FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "Thor.Danger");
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        AutomationProperties.SetLiveSetting(heading, AutomationLiveSetting.Assertive);

        var table = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        table.ColumnDefinitions.Add(new ColumnDefinition());
        Line(L.T("Tamaño solicitado:"), Size(wanted));
        Line(L.T("Tamaño original:"), Size(original));
        Line(L.T("Mejor resultado obtenido:"), Size(best));
        double saved = 100.0 * (original - best) / original;
        Line(L.T("Reducción conseguida:"), saved < 0.05 ? L.T("ninguna") : saved.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " %");

        string question = useful ? L.T("¿Desea guardar el resultado obtenido? Antes podrá comparar cómo se ve.")
            : L.T("El resultado casi no pesa menos que el original, así que no hay nada útil que guardar.");
        _save.Visibility = useful ? Visibility.Visible : Visibility.Collapsed;
        _save.Click += (_, _) => Answer(TargetMissed.Save);
        _adjust.Click += (_, _) => Answer(TargetMissed.Adjust);
        var note = PageDialogParts.Note(L.T("Es lo más pequeño que se logró sin bajar de la calidad que eligió ni convertir páginas en fotos. El original no cambia."));
        note.MaxWidth = double.PositiveInfinity;
        Content = new StackPanel
        {
            Margin = new Thickness(20), Width = 460,
            Children = { heading, table, new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) }, note, PageDialogParts.Buttons(_save, _adjust, _cancel) },
        };
        Loaded += (_, _) => _adjust.Focus();

        void Line(string label, string value)
        {
            int row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = new TextBlock { Text = label, Margin = new Thickness(0, 3, 20, 3) };
            var shown = new TextBlock { Text = value, Margin = new Thickness(0, 3, 0, 3), FontWeight = FontWeights.SemiBold };
            AutomationProperties.SetName(shown, $"{label} {value}");
            Grid.SetRow(name, row);
            Grid.SetRow(shown, row);
            Grid.SetColumn(shown, 1);
            table.Children.Add(name);
            table.Children.Add(shown);
            _lines.Add($"{label} {value}");
        }

        static string Size(long bytes) => L.F($"{MainWindow.FormatSize(bytes)} ({bytes:N0} bytes)");
    }

    internal IReadOnlyList<string> Lines => _lines;
    internal bool CanSave => _save.Visibility == Visibility.Visible;
    internal (Button Save, Button Adjust, Button Cancel) Choices => (_save, _adjust, _cancel);

    private void Answer(TargetMissed answer)
    {
        _answer = answer;
        DialogResult = answer == TargetMissed.Save;
    }

    /// <summary>Cerrar la ventana es cancelar.</summary>
    internal TargetMissed Ask()
    {
        ShowDialog();
        return _answer;
    }
}
