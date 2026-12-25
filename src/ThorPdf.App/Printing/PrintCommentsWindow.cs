using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ThorPdf.App.Engine;

namespace ThorPdf.App.Printing;

/// <summary>
/// Antes de imprimir un documento con comentarios: con ellos o sin ellos, y cómo queda la hoja. No depende de si en pantalla están ocultos. Después sigue
/// la ventana de imprimir de Windows.
/// </summary>
public sealed class PrintCommentsWindow : Window
{
    /// <summary>Suficiente para ver qué sale; imprimir usa <see cref="PdfPaginator.PrintDpi"/>.</summary>
    internal const double PreviewDpi = 72;

    private readonly Func<bool, int, Task<ImageSource>> _preview;
    private readonly int _pages;
    private readonly RadioButton _with = new() { GroupName = "comments", IsChecked = true, Content = L.T("Con los comentarios") };
    private readonly RadioButton _without = new() { GroupName = "comments", Content = L.T("Sin comentarios"), Margin = new Thickness(0, 8, 0, 0) };
    private readonly Image _sheet = new() { Stretch = Stretch.Uniform, Height = 380, Width = 300 };
    private readonly TextBlock _where = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
    private readonly Button _previous = new() { Content = L.T("Anterior") }, _next = new() { Content = L.T("Siguiente") };
    private int _page, _asked;

    /// <summary>Imprimir también los comentarios.</summary>
    public bool Comments => _without.IsChecked != true;

    /// <summary>La vista previa que se pidió última; las pruebas la esperan.</summary>
    internal Task Shown { get; private set; } = Task.CompletedTask;

    internal ImageSource? Sheet => _sheet.Source;

    /// <param name="preview">Una hoja con o sin comentarios, dibujada por lo mismo que imprime (<see cref="PdfPaginator.PreviewAsync"/>).</param>
    /// <param name="hiddenOnScreen">En pantalla están ocultos: se aclara que aquí se decide aparte.</param>
    public PrintCommentsWindow(Func<bool, int, Task<ImageSource>> preview, int pages, int firstPage, bool hiddenOnScreen)
    {
        _preview = preview;
        _pages = pages;
        _page = firstPage;
        PageDialogParts.Prepare(this, L.T("Imprimir"));

        var go = new Button { Content = L.T("Continuar…"), IsDefault = true };
        go.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = L.T("Cancelar"), IsCancel = true };
        _with.Checked += (_, _) => Show(_page);
        _without.Checked += (_, _) => Show(_page);
        _previous.Click += (_, _) => Show(_page - 1);
        _next.Click += (_, _) => Show(_page + 1);

        var choices = new StackPanel { Width = 300, Margin = new Thickness(0, 0, 24, 0) };
        choices.Children.Add(new TextBlock { Text = L.T("Este documento tiene comentarios"), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        choices.Children.Add(_with);
        choices.Children.Add(_without);
        choices.Children.Add(PageDialogParts.Note(
            L.T("Son comentarios las notas, los resaltados, los dibujos, los cuadros de texto y los sellos. También las firmas hechas a mano con THOR. Los campos de formulario se imprimen siempre.")));
        if (hiddenOnScreen) choices.Children.Add(PageDialogParts.Note(L.T("En pantalla los tiene ocultos. Eso no cambia lo que se imprime: se elige aquí.")));

        AutomationProperties.SetName(_sheet, L.T("Vista previa de la hoja"));
        var turn = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0), Children = { _previous, _where, _next } };
        var frame = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(8), Child = _sheet };
        frame.SetResourceReference(Border.BorderBrushProperty, "Thor.Border");
        frame.SetResourceReference(Border.BackgroundProperty, "Thor.Canvas");
        var side = new StackPanel { Children = { frame, turn } };
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Children = { choices, side } },
                PageDialogParts.Buttons(go, cancel),
            },
        };
        Show(_page);
    }

    private void Show(int page) => Shown = ShowAsync(page);

    private async Task ShowAsync(int page)
    {
        int asked = ++_asked;
        _page = Math.Clamp(page, 0, _pages - 1);
        _previous.IsEnabled = _page > 0;
        _next.IsEnabled = _page < _pages - 1;
        _where.Text = L.F($"Página {_page + 1} de {_pages}");
        try
        {
            var sheet = await _preview(Comments, _page);
            if (asked == _asked) _sheet.Source = sheet; // si no, ya se pidió otra
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException or ObjectDisposedException or OperationCanceledException)
        {
            if (asked != _asked) return;
            _sheet.Source = null;
            _where.Text = L.T("No se pudo mostrar la vista previa.");
        }
    }
}
