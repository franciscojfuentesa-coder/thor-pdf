using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Pages;

namespace ThorPdf.App;

/// <summary>Páginas en blanco que se van a insertar.</summary>
public sealed record BlankPageChoice(double WidthPt, double HeightPt, int Count, bool Before);

/// <summary>Piezas que comparten las preguntas sobre páginas.</summary>
internal static class PageDialogParts
{
    public static StackPanel Row(string label, FrameworkElement input, string? hint = null)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        line.Children.Add(new TextBlock { Text = label, Width = 120, VerticalAlignment = VerticalAlignment.Center });
        line.Children.Add(input);
        if (hint is not null) line.Children.Add(new TextBlock { Text = hint, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        AutomationProperties.SetName(input, label.TrimEnd(':'));
        return line;
    }

    /// <summary>
    /// Un campo para un número. Al escribir en él, el tema de Windows pone dentro una «×» para borrar que ocupa 34 puntos: el ancho la cuenta, o taparía lo escrito.
    /// </summary>
    /// <param name="digits">Cuántas cifras, con su coma, tienen que verse a la vez.</param>
    public static TextBox Number(string text, int digits, int maxLength) => new() { Text = text, MaxLength = maxLength, Width = 58 + Math.Ceiling(digits * 8.4) };

    public static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 440, Opacity = 0.75, Margin = new Thickness(0, 14, 0, 0) };

    public static TextBlock Error()
    {
        var error = new TextBlock { Foreground = ThemeBrushes.Danger, TextWrapping = TextWrapping.Wrap, MaxWidth = 440, Margin = new Thickness(0, 8, 0, 0) };
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Assertive);
        return error;
    }

    public static StackPanel Buttons(params Button[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        foreach (var b in buttons)
        {
            b.MinWidth = 96;
            b.Margin = new Thickness(8, 0, 0, 0);
            panel.Children.Add(b);
        }
        return panel;
    }

    public static void Prepare(Window window, string title)
    {
        window.Title = title;
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.ResizeMode = ResizeMode.NoResize;
        window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        window.ShowInTaskbar = false;
    }

    /// <summary>Un número escrito con coma o con punto. Vacío es cero.</summary>
    public static bool TryNumber(string text, out double value)
    {
        text = text.Trim().Replace(',', '.');
        value = 0;
        return text.Length == 0 || (double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && double.IsFinite(value));
    }
}

/// <summary>Cuántas páginas en blanco, de qué tamaño y dónde.</summary>
public sealed class BlankPageDialog : Window
{
    private readonly ComboBox _size = new() { Width = 260 };
    private readonly ComboBox _side = new() { Width = 260 };
    private readonly ComboBox _where = new() { Width = 260 };
    private readonly TextBox _count = PageDialogParts.Number("1", 4, 4);
    private readonly TextBlock _error = PageDialogParts.Error();
    private readonly double _likeWidth, _likeHeight;

    public BlankPageChoice? Choice { get; private set; }

    internal BlankPageDialog(OrganizerItem like, bool chosen)
    {
        PageDialogParts.Prepare(this, L.T("Insertar páginas en blanco"));
        (_likeWidth, _likeHeight) = like.SeenPaperPt;
        _size.Items.Add(chosen ? L.F($"Como la página elegida ({like.SizeText})") : L.F($"Como la última página ({like.SizeText})"));
        foreach (var paper in PaperSize.All) _size.Items.Add(paper.Label);
        _size.SelectedIndex = 0;
        _side.Items.Add(L.T("Vertical"));
        _side.Items.Add(L.T("Horizontal"));
        _side.SelectedIndex = _likeWidth > _likeHeight ? 1 : 0;
        _side.IsEnabled = false;
        _size.SelectionChanged += (_, _) =>
        {
            _side.IsEnabled = _size.SelectedIndex > 0;
            if (_size.SelectedIndex == 0) _side.SelectedIndex = _likeWidth > _likeHeight ? 1 : 0;
        };
        _where.Items.Add(chosen ? L.T("Después de las páginas elegidas") : L.T("Al final del documento"));
        if (chosen) _where.Items.Add(L.T("Antes de las páginas elegidas"));
        _where.SelectedIndex = 0;

        var ok = new Button { Content = L.T("Insertar"), IsDefault = true };
        ok.Click += (_, _) => Accept();
        Content = new StackPanel
        {
            Margin = new Thickness(20, 10, 20, 20),
            Children =
            {
                PageDialogParts.Row(L.T("Tamaño:"), _size), PageDialogParts.Row(L.T("Posición:"), _side), PageDialogParts.Row(L.T("Dónde:"), _where), PageDialogParts.Row(L.T("Cantidad:"), _count),
                _error, PageDialogParts.Buttons(ok, new Button { Content = L.T("Cancelar"), IsCancel = true }),
            },
        };
        Loaded += (_, _) => _size.Focus();
    }

    internal bool Accept()
    {
        if (!int.TryParse(_count.Text.Trim(), out int count) || count is < 1 or > 1000)
        {
            _error.Text = L.F($"Escriba un número entre 1 y {1000}.");
            _count.Focus();
            return false;
        }
        double w = _likeWidth, h = _likeHeight;
        if (_size.SelectedIndex > 0)
        {
            var paper = PaperSize.All[_size.SelectedIndex - 1];
            (w, h) = _side.SelectedIndex == 1 ? (paper.HeightPt, paper.WidthPt) : (paper.WidthPt, paper.HeightPt);
        }
        Choice = new BlankPageChoice(w, h, count, _where.SelectedIndex == 1);
        if (IsVisible) DialogResult = true;
        return true;
    }

    internal static BlankPageChoice? Ask(Window owner, OrganizerItem like, bool chosen)
    {
        var dialog = new BlankPageDialog(like, chosen) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Choice : null;
    }
}

/// <summary>
/// Recortar los bordes y cambiar el tamaño del papel: dos cosas distintas que se pueden pedir juntas. Deja claro que recortar solo esconde.
/// </summary>
public sealed class PageShapeDialog : Window
{
    private readonly IReadOnlyList<OrganizerItem> _items;
    private readonly TextBox[] _sides = [Side(), Side(), Side(), Side()]; // izquierda, arriba, derecha, abajo
    private readonly ComboBox _size = new() { Width = 230 };
    private readonly ComboBox _side = new() { Width = 230 };
    private readonly CheckBox _scale = new() { Content = L.T("Ajustar el contenido al tamaño nuevo"), IsChecked = true, Margin = new Thickness(120, 10, 0, 0) };
    private readonly TextBlock _error = PageDialogParts.Error();
    private readonly TextBlock _result = new() { HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 0), FontSize = 12 };
    private readonly OrganizerItem _preview;

    /// <summary>Un recorte por página, en el mismo orden. Null en las que quedan como en su documento.</summary>
    public PageShape?[]? Shapes { get; private set; }

    private static TextBox Side() => PageDialogParts.Number("0", 7, 8);

    internal PageShapeDialog(IReadOnlyList<OrganizerItem> items)
    {
        _items = items;
        _preview = items[0].Copy();
        PageDialogParts.Prepare(this, items.Count == 1 ? L.T("Recortar o cambiar el tamaño de la página") : L.F($"Recortar o cambiar el tamaño de {items.Count} páginas"));

        _size.Items.Add(L.T("Sin cambiar"));
        foreach (var paper in PaperSize.All) _size.Items.Add(paper.Label);
        _side.Items.Add(L.T("Como cada página"));
        _side.Items.Add(L.T("Vertical"));
        _side.Items.Add(L.T("Horizontal"));
        _size.SelectedIndex = _side.SelectedIndex = 0;
        Fill(items[0]);

        var crop = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        string[] names = [L.T("Izquierda:"), L.T("Arriba:"), L.T("Derecha:"), L.T("Abajo:")];
        for (int i = 0; i < 4; i++)
        {
            if (i < 2) crop.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (i < 2) crop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var cell = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(i >= 2 ? 24 : 0, i % 2 * 8, 0, 0) };
            cell.Children.Add(new TextBlock { Text = names[i], Width = 76, VerticalAlignment = VerticalAlignment.Center });
            cell.Children.Add(_sides[i]);
            cell.Children.Add(new TextBlock { Text = "mm", Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            AutomationProperties.SetName(_sides[i], L.F($"Recortar, {names[i].TrimEnd(':').ToLowerInvariant()}, en milímetros"));
            Grid.SetRow(cell, i % 2);
            Grid.SetColumn(cell, i / 2);
            crop.Children.Add(cell);
            _sides[i].TextChanged += (_, _) => Refresh();
            _sides[i].GotKeyboardFocus += (s, _) => ((TextBox)s).SelectAll();
        }
        _size.SelectionChanged += (_, _) => Refresh();
        _side.SelectionChanged += (_, _) => Refresh();
        _scale.Click += (_, _) => Refresh();

        var ok = new Button { Content = L.T("Aplicar"), IsDefault = true };
        ok.Click += (_, _) => Accept();
        var reset = new Button { Content = L.T("Quitar recorte y tamaño") };
        reset.Click += (_, _) => Reset();

        static TextBlock Title(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 0) };
        var left = new StackPanel
        {
            Children =
            {
                Title(L.T("Recortar los bordes")), crop,
                Title(L.T("Tamaño del papel")), PageDialogParts.Row(L.T("Tamaño:"), _size), PageDialogParts.Row(L.T("Posición:"), _side), _scale,
            },
        };
        var right = new StackPanel
        {
            Margin = new Thickness(28, 14, 0, 0), Width = 170,
            Children = { new ContentPresenter { Content = _preview, ContentTemplate = OrganizerWindow.PageTemplate, HorizontalAlignment = HorizontalAlignment.Center }, _result },
        };
        Content = new StackPanel
        {
            Margin = new Thickness(20, 4, 20, 20),
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Children = { left, right } },
                PageDialogParts.Note(L.T("Recortar solo esconde los bordes: lo que hay en ellos sigue dentro del PDF y se puede recuperar. Para eliminar información use Proteger → Marcar zonas.")),
                _error,
                PageDialogParts.Buttons(reset, ok, new Button { Content = L.T("Cancelar"), IsCancel = true }),
            },
        };
        Loaded += (_, _) => _sides[0].Focus();
        Refresh();
    }

    /// <summary>Parte de lo que ya tenía la primera página.</summary>
    private void Fill(OrganizerItem item)
    {
        if (item.Shape?.BeforeTurning(-item.Turns) is not { } seen) return;
        var (w, h) = item.SeenSourcePt;
        double[] mm = [seen.Left * w, seen.Top * h, seen.Right * w, seen.Bottom * h];
        for (int i = 0; i < 4; i++) _sides[i].Text = (mm[i] / PaperSize.PointsPerMm).ToString("0.#", CultureInfo.CurrentCulture);
        _scale.IsChecked = seen.Scale || !seen.Resizes;
        if (!seen.Resizes) return;
        for (int i = 0; i < PaperSize.All.Count; i++)
        {
            var paper = PaperSize.All[i];
            if (Math.Abs(Math.Min(seen.WidthPt, seen.HeightPt) - paper.WidthPt) > 0.5 || Math.Abs(Math.Max(seen.WidthPt, seen.HeightPt) - paper.HeightPt) > 0.5) continue;
            _size.SelectedIndex = i + 1;
            _side.SelectedIndex = seen.WidthPt > seen.HeightPt ? 2 : 1;
        }
    }

    /// <summary>El recorte y el tamaño pedidos, para esa página. Los milímetros son los mismos para todas; la proporción, de cada una.</summary>
    private PageShape? ShapeFor(OrganizerItem item, double[] mm)
    {
        var (w, h) = item.SeenSourcePt;
        float Part(int side, double size) => (float)(mm[side] * PaperSize.PointsPerMm / size);
        var shape = new PageShape(Part(0, w), Part(1, h), Part(2, w), Part(3, h));
        if (_size.SelectedIndex > 0)
        {
            var paper = PaperSize.All[_size.SelectedIndex - 1];
            var (shownW, shownH) = shape.SizeOf(w, h);
            bool wide = _side.SelectedIndex == 2 || (_side.SelectedIndex == 0 && shownW > shownH);
            shape = shape with { WidthPt = wide ? paper.HeightPt : paper.WidthPt, HeightPt = wide ? paper.WidthPt : paper.HeightPt, Scale = _scale.IsChecked == true };
        }
        return shape.Crops || shape.Resizes ? shape.BeforeTurning(item.Turns) : null;
    }

    private PageShape?[]? Read(out string error)
    {
        error = "";
        var mm = new double[4];
        for (int i = 0; i < 4; i++)
        {
            if (PageDialogParts.TryNumber(_sides[i].Text, out mm[i]) && mm[i] >= 0) continue;
            error = L.T("Escriba los bordes en milímetros, por ejemplo 12,5.");
            return null;
        }
        var shapes = new PageShape?[_items.Count];
        for (int i = 0; i < shapes.Length; i++)
        {
            shapes[i] = ShapeFor(_items[i], mm);
            if (shapes[i] is null or { IsValid: true }) continue;
            error = L.F($"Ese recorte no deja casi nada de la página {_items[i].Position}. Use valores más pequeños.");
            return null;
        }
        return shapes;
    }

    private void Refresh()
    {
        if (_preview is null || !_sides.All(s => s is not null)) return;
        _side.IsEnabled = _scale.IsEnabled = _size.SelectedIndex > 0;
        var shapes = Read(out string error);
        _error.Text = error;
        if (shapes is null) return;
        _preview.Shape = shapes[0];
        _result.Text = _items.Count == 1 ? _preview.SizeText : L.F($"Página {_items[0].Position}: {_preview.SizeText}");
    }

    internal bool Accept()
    {
        if (Read(out string error) is not { } shapes)
        {
            _error.Text = error;
            return false;
        }
        Shapes = shapes;
        if (IsVisible) DialogResult = true;
        return true;
    }

    private void Reset()
    {
        Shapes = new PageShape?[_items.Count];
        DialogResult = true;
    }

    internal static PageShape?[]? Ask(Window owner, IReadOnlyList<OrganizerItem> items)
    {
        var dialog = new PageShapeDialog(items) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Shapes : null;
    }
}

/// <summary>De qué otra pestaña, y qué páginas.</summary>
public sealed class TabPagesDialog : Window
{
    private readonly IReadOnlyList<DocumentViewModel> _tabs;
    private readonly ComboBox _tab = new() { Width = 300 };
    private readonly TextBox _range = new() { Width = 300, Text = L.T("todas") };
    private readonly ComboBox _parity = PageParityBox.Create();
    private readonly TextBlock _error = PageDialogParts.Error();

    public (DocumentViewModel Tab, int[] Pages)? Choice { get; private set; }

    internal TabPagesDialog(IReadOnlyList<DocumentViewModel> tabs)
    {
        _tabs = tabs;
        PageDialogParts.Prepare(this, L.T("Insertar páginas de otra pestaña"));
        foreach (var t in tabs) _tab.Items.Add(L.F($"{t.Title} ({t.PageCount} páginas)"));
        _tab.SelectedIndex = 0;
        var ok = new Button { Content = L.T("Insertar"), IsDefault = true };
        ok.Click += (_, _) => Accept();
        Content = new StackPanel
        {
            Margin = new Thickness(20, 10, 20, 20),
            Children =
            {
                PageDialogParts.Row(L.T("Documento:"), _tab), PageDialogParts.Row(L.T("Páginas:"), _range), PageDialogParts.Row(L.T("Incluir:"), _parity),
                PageDialogParts.Note(L.T("Ejemplos: 1-3, 5, 8-  ·  «todas». Se insertan con los cambios que tengan ahora, aunque no los haya guardado. El otro documento no cambia.")),
                _error, PageDialogParts.Buttons(ok, new Button { Content = L.T("Cancelar"), IsCancel = true }),
            },
        };
        Loaded += (_, _) => { _range.Focus(); _range.SelectAll(); };
    }

    internal bool Accept()
    {
        var tab = _tabs[Math.Max(0, _tab.SelectedIndex)];
        if (!PageRanges.TryParse(_range.Text, tab.PageCount, PageParityBox.Read(_parity), out int[] pages, out string error))
        {
            _error.Text = error;
            return false;
        }
        Choice = (tab, pages);
        if (IsVisible) DialogResult = true;
        return true;
    }

    internal static (DocumentViewModel Tab, int[] Pages)? Ask(Window owner, IReadOnlyList<DocumentViewModel> tabs)
    {
        var dialog = new TabPagesDialog(tabs) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Choice : null;
    }
}

/// <summary>Todas, impares o pares: siempre por el número de página, no por el lugar en la lista escrita.</summary>
internal static class PageParityBox
{
    public static ComboBox Create()
    {
        var box = new ComboBox { Width = 220 };
        box.Items.Add(L.T("Pares e impares"));
        box.Items.Add(L.T("Solo las impares"));
        box.Items.Add(L.T("Solo las pares"));
        box.SelectedIndex = 0;
        return box;
    }

    public static PageParity Read(ComboBox box) => box.SelectedIndex switch { 1 => PageParity.Odd, 2 => PageParity.Even, _ => PageParity.All };
}

/// <summary>Intercalar: cómo se van a juntar los dos documentos.</summary>
public sealed class InterleaveDialog : Window
{
    private readonly CheckBox _reversed = new() { Content = L.T("El segundo está al revés: su última página es la primera"), Margin = new Thickness(0, 14, 0, 0) };

    internal InterleaveDialog(string first, int firstPages, string second, int secondPages)
    {
        PageDialogParts.Prepare(this, L.T("Intercalar dos documentos"));
        var order = new TextBlock { Margin = new Thickness(0, 14, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 440 };
        void Show()
        {
            // Las primeras seis, para que se vea el orden sin tener que imaginarlo.
            var plan = Interleave.Plan(Math.Min(firstPages, 3), 1, secondPages, _reversed.IsChecked == true).Take(6)
                .Select(p => p.Source == 0 ? L.F($"{p.PageIndex + 1} del primero") : L.F($"{p.PageIndex + 1} del segundo"));
            string shown = string.Join(" · ", plan);
            order.Text = L.F($"Orden: {shown}…");
        }
        _reversed.Click += (_, _) => Show();
        Show();
        int left = Math.Abs(firstPages - secondPages);
        var ok = new Button { Content = L.T("Continuar…"), IsDefault = true };
        ok.Click += (_, _) => DialogResult = true;
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = L.F($"Primero: «{first}» · {firstPages} páginas"), TextWrapping = TextWrapping.Wrap, MaxWidth = 440 },
                new TextBlock { Text = L.F($"Segundo: «{second}» · {secondPages} páginas"), TextWrapping = TextWrapping.Wrap, MaxWidth = 440, Margin = new Thickness(0, 4, 0, 0) },
                _reversed,
                order,
                PageDialogParts.Note(left == 0 ? L.T("Sirve para juntar los anversos y los reversos que un escáner entregó en dos archivos.")
                    : L.F($"Diferencia: {left} páginas. Las que sobran irán al final, sin perder ninguna.")),
                PageDialogParts.Buttons(ok, new Button { Content = L.T("Cancelar"), IsCancel = true }),
            },
        };
    }

    /// <returns>Si el segundo va invertido, o null si se canceló.</returns>
    internal static bool? Ask(Window owner, string first, int firstPages, string second, int secondPages)
    {
        var dialog = new InterleaveDialog(first, firstPages, second, secondPages) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog._reversed.IsChecked == true : null;
    }
}
