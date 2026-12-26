using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ThorPdf.App.Engine;
using ThorPdf.Core;

namespace ThorPdf.App.Printing;

/// <summary>Qué se imprime.</summary>
/// <param name="Pages">Desde 0, en el orden en que salen.</param>
/// <param name="Comments">Las páginas llevan sus comentarios dibujados. No depende de si en pantalla están ocultos.</param>
/// <param name="Summary">Al final, hojas con el texto de los comentarios de esas páginas.</param>
public sealed record PrintChoice(int[] Pages, bool Comments, bool Summary);

/// <summary>
/// Qué páginas imprimir, con o sin comentarios, y cómo queda cada hoja. La impresora, las copias y las dos caras se eligen después, en la ventana de Windows, que no
/// permite páginas sueltas.
/// </summary>
public sealed class PrintWindow : Window
{
    /// <summary>Suficiente para ver qué sale; imprimir usa <see cref="PdfPaginator.PrintDpi"/>.</summary>
    internal const double PreviewDpi = 72;

    private readonly Func<PrintChoice, int, Task<ImageSource>> _preview;
    private readonly Func<PrintChoice, int> _sheets;
    private readonly int _pageCount, _current;
    private readonly RadioButton _all = Page(L.T("Todas")), _this, _some = Page(L.T("Estas:")), _commented = Page(L.T("Solo las que tienen comentarios"));
    private readonly TextBox _range = new() { Width = 190 };
    private readonly ComboBox _parity = PageParityBox.Create();
    private readonly RadioButton _with = new() { GroupName = "comments", IsChecked = true, Content = L.T("Con los comentarios") };
    private readonly RadioButton _without = new() { GroupName = "comments", Content = L.T("Sin comentarios"), Margin = new Thickness(0, 8, 0, 0) };
    private readonly CheckBox _summary = new() { Content = L.T("Agregar al final un resumen con su texto"), Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _error = PageDialogParts.Error(), _count = new() { Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly Image _sheet = new() { Stretch = Stretch.Uniform, Height = 440, Width = 340 };
    private readonly TextBlock _where = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
    private readonly Button _previous = new() { Content = L.T("Anterior") }, _next = new() { Content = L.T("Siguiente") };
    private readonly Button _go = new() { Content = L.T("Continuar…"), IsDefault = true };
    private readonly StackPanel _commentRows = new() { Margin = new Thickness(0, 16, 0, 0) };
    private int[] _pagesWithComments = [];
    private int _at, _asked;

    /// <summary>La vista previa que se pidió última; las pruebas la esperan.</summary>
    internal Task Shown { get; private set; } = Task.CompletedTask;

    internal ImageSource? Sheet => _sheet.Source;
    internal string Where => _where.Text;
    internal string Problem => _error.Text;

    /// <param name="preview">Una hoja, dibujada por lo mismo que imprime (<see cref="PdfPaginator.PreviewAsync"/>).</param>
    /// <param name="sheets">Cuántas hojas saldrían.</param>
    /// <param name="currentPage">Desde 0.</param>
    /// <param name="hiddenOnScreen">En pantalla los comentarios están ocultos: se aclara que aquí se decide aparte.</param>
    public PrintWindow(Func<PrintChoice, int, Task<ImageSource>> preview, Func<PrintChoice, int> sheets, int pages, int currentPage, bool hiddenOnScreen)
    {
        (_preview, _sheets, _pageCount, _current) = (preview, sheets, pages, currentPage);
        PageDialogParts.Prepare(this, L.T("Imprimir"));
        _this = Page(L.F($"La página actual ({currentPage + 1})"));
        _all.IsChecked = true;
        _at = currentPage;

        _go.SetResourceReference(StyleProperty, "AccentButtonStyle");
        _go.Click += (_, _) =>
        {
            if (Choice is not null) DialogResult = true;
        };
        var cancel = new Button { Content = L.T("Cancelar"), IsCancel = true };
        AutomationProperties.SetName(_range, L.T("Páginas a imprimir"));
        AutomationProperties.SetName(_parity, L.T("Pares o impares"));
        AutomationProperties.SetLiveSetting(_count, AutomationLiveSetting.Polite);
        // Al pasar con Tab no se elige nada: solo al pulsar en la casilla o escribir.
        _range.PreviewMouseLeftButtonDown += (_, _) => _some.IsChecked = true;
        _range.TextChanged += (_, _) =>
        {
            if (_range.Text.Trim().Length > 0) _some.IsChecked = true;
            Update();
        };
        _parity.SelectionChanged += (_, _) => Update();
        foreach (var option in new[] { _all, _this, _some, _commented, _with, _without }) option.Checked += (_, _) => Update();
        _summary.Click += (_, _) => Update();
        _previous.Click += (_, _) => Show(_at - 1);
        _next.Click += (_, _) => Show(_at + 1);

        _commentRows.Children.Add(Heading(L.T("Comentarios")));
        _commentRows.Children.Add(_with);
        _commentRows.Children.Add(_without);
        _commentRows.Children.Add(_summary);
        _commentRows.Children.Add(Small(L.T("Son comentarios las notas, los resaltados, los dibujos, los cuadros de texto y los sellos. También las firmas hechas a mano con THOR. Los campos de formulario se imprimen siempre.")));
        if (hiddenOnScreen) _commentRows.Children.Add(Small(L.T("En pantalla los tiene ocultos. Eso no cambia lo que se imprime: se elige aquí.")));
        _commentRows.Visibility = _commented.Visibility = Visibility.Collapsed;

        var choices = new StackPanel
        {
            Width = 320, Margin = new Thickness(0, 0, 24, 0),
            Children =
            {
                Heading(L.T("Páginas")), _all, _this,
                new StackPanel { Orientation = Orientation.Horizontal, Children = { _some, new Border { Width = 8 }, _range } },
                new TextBlock { Text = L.T("Ejemplos: 8,11   ·   1-5   ·   1-5,8,11"), Opacity = 0.7, FontSize = 12, Margin = new Thickness(28, 2, 0, 2) },
                _commented,
                new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Children = { _parity } },
                _error, _count, _commentRows,
            },
        };

        AutomationProperties.SetName(_sheet, L.T("Vista previa de la hoja"));
        var turn = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0), Children = { _previous, _where, _next } };
        var frame = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(8), Child = _sheet };
        frame.SetResourceReference(Border.BorderBrushProperty, "Thor.Border");
        frame.SetResourceReference(Border.BackgroundProperty, "Thor.Canvas");
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Children = { choices, new StackPanel { Children = { frame, turn } } } },
                PageDialogParts.Buttons(_go, cancel),
            },
        };
        Update();

        static TextBlock Heading(string text)
        {
            var heading = new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
            AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
            return heading;
        }

        static TextBlock Small(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.75, FontSize = 12, Margin = new Thickness(0, 10, 0, 0) };
    }

    private static RadioButton Page(string text) => new() { Content = text, GroupName = "pages", Margin = new Thickness(0, 2, 0, 2), VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Ya se sabe qué páginas tienen comentarios: aparecen las opciones que dependen de eso.</summary>
    internal void ShowComments(IEnumerable<int> pages)
    {
        _pagesWithComments = [.. pages.Where(p => p >= 0 && p < _pageCount).Distinct().Order()];
        if (_pagesWithComments.Length == 0) return;
        _commented.Content = L.F($"Solo las que tienen comentarios ({_pagesWithComments.Length})");
        _commentRows.Visibility = _commented.Visibility = Visibility.Visible;
        Update();
    }

    /// <summary>Lo elegido, o null (y se dice por qué) si no sirve.</summary>
    public PrintChoice? Choice { get; private set; }

    private PrintChoice? Read(out string error)
    {
        error = "";
        var parity = PageParityBox.Read(_parity);
        int[] pages;
        if (_some.IsChecked == true)
        {
            if (!PageRanges.TryParse(_range.Text, _pageCount, parity, out pages, out error)) return null;
        }
        else if (_this.IsChecked == true)
        {
            pages = [_current]; // una sola página: pares o impares no viene al caso
        }
        else
        {
            pages = _commented.IsChecked == true ? _pagesWithComments : [.. Enumerable.Range(0, _pageCount)];
            if (parity != PageParity.All) pages = [.. pages.Where(p => p % 2 == (parity == PageParity.Odd ? 0 : 1))];
        }
        if (pages.Length == 0)
        {
            error = L.T("Con esa elección no queda ninguna página que imprimir.");
            return null;
        }
        return new PrintChoice(pages, _without.IsChecked != true, _summary.IsChecked == true && _commentRows.Visibility == Visibility.Visible);
    }

    private void Update()
    {
        if (!IsInitializedYet) return;
        int seen = Choice is { } before && _at < before.Pages.Length ? before.Pages[_at] : _current;
        Choice = Read(out string error);
        _parity.IsEnabled = _this.IsChecked != true;
        _error.Text = _some.IsChecked == true && _range.Text.Trim().Length == 0 ? "" : error; // todavía no escribe nada: no es un error
        _error.Visibility = _error.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _go.IsEnabled = Choice is not null;
        if (Choice is not { } choice)
        {
            _asked++;
            _sheet.Source = null;
            _where.Text = _count.Text = "";
            _previous.IsEnabled = _next.IsEnabled = false;
            return;
        }
        int sheets = _sheets(choice);
        _count.Text = sheets == choice.Pages.Length ? L.F($"Páginas que se imprimirán: {sheets}") : L.F($"Páginas que se imprimirán: {choice.Pages.Length}, más {sheets - choice.Pages.Length} de resumen");
        Show(Math.Max(0, Array.IndexOf(choice.Pages, seen))); // la misma que se estaba mirando, si sigue
    }

    /// <summary>Marcar la primera opción ya avisa, antes de que exista lo demás.</summary>
    private bool IsInitializedYet => Content is not null;

    private void Show(int sheet) => Shown = ShowAsync(sheet);

    private async Task ShowAsync(int sheet)
    {
        if (Choice is not { } choice) return;
        int asked = ++_asked, sheets = _sheets(choice);
        _at = Math.Clamp(sheet, 0, sheets - 1);
        _previous.IsEnabled = _at > 0;
        _next.IsEnabled = _at < sheets - 1;
        _where.Text = _at < choice.Pages.Length ? L.F($"Hoja {_at + 1} de {sheets}: página {choice.Pages[_at] + 1}") : L.F($"Hoja {_at + 1} de {sheets}: resumen");
        try
        {
            var image = await _preview(choice, _at);
            if (asked == _asked) _sheet.Source = image; // si no, ya se pidió otra
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException or ObjectDisposedException or OperationCanceledException)
        {
            if (asked != _asked) return;
            _sheet.Source = null;
            _where.Text = L.T("No se pudo mostrar la vista previa.");
        }
    }

    /// <summary>Para las pruebas: elige como lo haría la persona.</summary>
    /// <param name="pages">Null, todas; «actual»; «comentarios»; u otra cosa, lo escrito en la casilla.</param>
    internal void Choose(string? pages, int parity = 0, bool comments = true, bool summary = false)
    {
        if (pages is not (null or "actual" or "comentarios")) _range.Text = pages;
        (pages switch { null => _all, "actual" => _this, "comentarios" => _commented, _ => _some }).IsChecked = true;
        (_parity.SelectedIndex, _summary.IsChecked) = (parity, summary);
        (comments ? _with : _without).IsChecked = true;
        Update();
    }

    internal void Turn(int sheet) => Show(sheet);
}
