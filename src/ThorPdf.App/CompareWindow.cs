using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ThorPdf.App.Engine;

namespace ThorPdf.App;

/// <summary>
/// Antes de guardar lo comprimido: la misma página antes y después, a la misma escala y moviéndose juntas. Si no convence, se descarta y no se escribió nada.
/// </summary>
public sealed class CompareWindow : Window
{
    private static readonly double[] Scales = [0, 1, 2, 4]; // 0: la página entera
    private const double SideWidth = 420, SideHeight = 500;

    private readonly Func<bool, int, double, Task<ImageSource>>? _draw;
    private readonly Func<int, Size> _size;
    private readonly int _pages;
    private readonly ScrollViewer _before = Side(), _after = Side();
    private readonly ComboBox _scale = new() { Width = 130 };
    private readonly TextBlock _where = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
    private readonly Button _previous = new() { Content = L.T("Anterior") }, _next = new() { Content = L.T("Siguiente") };
    private int _page, _asked;

    /// <summary>Lo último que se pidió dibujar; las pruebas lo esperan.</summary>
    internal Task Shown { get; private set; } = Task.CompletedTask;

    internal (Image Before, Image After) Sheets => ((Image)_before.Content, (Image)_after.Content);
    internal (ScrollViewer Before, ScrollViewer After) Sides => (_before, _after);
    internal ComboBox ScaleChoice => _scale;
    internal int Page => _page;

    /// <param name="summary">Los tamaños, y lo que haya que saber del resultado.</param>
    /// <param name="problem">Lo que no se logró, o null.</param>
    /// <param name="size">Tamaño de una página en pantalla al 100 %.</param>
    /// <param name="draw">Una página (después o antes) a esa escala; null si no se puede comparar.</param>
    public CompareWindow(string summary, string? problem, int pages, int firstPage, Func<int, Size> size, Func<bool, int, double, Task<ImageSource>>? draw)
    {
        (_pages, _page, _size, _draw) = (pages, firstPage, size, draw);
        PageDialogParts.Prepare(this, L.T("Comprimir PDF"));

        var save = new Button { Content = L.T("Guardar…"), IsDefault = true };
        save.Click += (_, _) => DialogResult = true;
        var discard = new Button { Content = L.T("Descartar"), IsCancel = true };

        var panel = new StackPanel { Margin = new Thickness(20), MaxWidth = SideWidth * 2 + 40 };
        panel.Children.Add(new TextBlock { Text = summary, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (problem is not null)
        {
            var warning = PageDialogParts.Error();
            warning.MaxWidth = double.PositiveInfinity;
            warning.Text = problem;
            panel.Children.Add(warning);
        }
        if (draw is not null)
        {
            foreach (string name in new[] { L.T("Página entera"), "100 %", "200 %", "400 %" }) _scale.Items.Add(name);
            _scale.SelectedIndex = 0;
            AutomationProperties.SetName(_scale, L.T("Ampliación"));
            _scale.SelectionChanged += (_, _) => Show(_page);
            _previous.Click += (_, _) => Show(_page - 1);
            _next.Click += (_, _) => Show(_page + 1);
            // Se mueven juntas: la misma parte de la página en los dos lados.
            _before.ScrollChanged += (_, _) => Follow(_before, _after);
            _after.ScrollChanged += (_, _) => Follow(_after, _before);

            var sides = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            sides.Children.Add(Titled(L.T("Antes"), _before));
            sides.Children.Add(Titled(L.T("Después"), _after));
            panel.Children.Add(sides);
            panel.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0),
                Children = { _previous, _where, _next, new Border { Width = 20 }, _scale },
            });
        }
        var note = PageDialogParts.Note(draw is null
            ? L.T("No se pudo preparar la comparación. Puede guardar la copia y revisarla antes de usarla. Las fotos pierden detalle; el original no cambia.")
            : L.T("Las fotos pierden detalle, y en la copia no se puede recuperar. Mire con ampliación las letras pequeñas dentro de las fotos. El original no cambia."));
        note.MaxWidth = double.PositiveInfinity;
        panel.Children.Add(note);
        panel.Children.Add(PageDialogParts.Buttons(save, discard));
        Content = panel;
        if (draw is not null) Show(_page);
    }

    private static ScrollViewer Side() => new()
    {
        Width = SideWidth, Height = SideHeight, Focusable = true, Content = new Image { Stretch = Stretch.Fill },
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    private static StackPanel Titled(string title, ScrollViewer side)
    {
        AutomationProperties.SetName(side, title);
        AutomationProperties.SetName((Image)side.Content, title);
        var frame = new Border { BorderThickness = new Thickness(1), Child = side };
        frame.SetResourceReference(Border.BorderBrushProperty, "Thor.Border");
        frame.SetResourceReference(Border.BackgroundProperty, "Thor.Canvas");
        return new StackPanel { Margin = new Thickness(0, 0, 10, 0), Children = { new TextBlock { Text = title, Margin = new Thickness(0, 0, 0, 6) }, frame } };
    }

    private static void Follow(ScrollViewer moved, ScrollViewer other)
    {
        if (Math.Abs(other.HorizontalOffset - moved.HorizontalOffset) > 0.5) other.ScrollToHorizontalOffset(moved.HorizontalOffset);
        if (Math.Abs(other.VerticalOffset - moved.VerticalOffset) > 0.5) other.ScrollToVerticalOffset(moved.VerticalOffset);
    }

    private void Show(int page) => Shown = ShowAsync(page);

    private async Task ShowAsync(int page)
    {
        int asked = ++_asked;
        _page = Math.Clamp(page, 0, _pages - 1);
        _previous.IsEnabled = _page > 0;
        _next.IsEnabled = _page < _pages - 1;
        _where.Text = L.F($"Página {_page + 1} de {_pages}");
        var size = _size(_page);
        double scale = Scales[Math.Max(0, _scale.SelectedIndex)];
        if (scale == 0) scale = Math.Min((SideWidth - 8) / size.Width, (SideHeight - 8) / size.Height);
        double pixels = scale * VisualTreeHelper.GetDpi(this).DpiScaleX;
        try
        {
            var before = await _draw!(false, _page, pixels);
            var after = await _draw(true, _page, pixels);
            if (asked != _asked) return; // ya se pidió otra
            foreach (var (side, sheet) in new[] { (_before, before), (_after, after) })
            {
                var image = (Image)side.Content;
                (image.Source, image.Width, image.Height) = (sheet, size.Width * scale, size.Height * scale);
            }
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException or ObjectDisposedException or OperationCanceledException)
        {
            if (asked == _asked) _where.Text = L.T("No se pudo mostrar la vista previa.");
        }
    }
}
