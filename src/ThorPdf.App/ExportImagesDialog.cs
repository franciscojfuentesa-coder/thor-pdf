using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ThorPdf.Core;
using ThorPdf.Core.Imaging;

namespace ThorPdf.App;

public enum ImageExportFormat
{
    Png,
    Jpeg,
}

/// <summary>Páginas, formato y resolución para exportar páginas como imágenes.</summary>
/// <param name="Quality">Calidad del JPEG, de 1 a 100.</param>
public sealed record ImageExportChoice(int[] Pages, ImageExportFormat Format, int Dpi, int Quality = 90);

/// <summary>Qué páginas exportar y cómo. Dice cuántos píxeles tendrá la imagen antes de hacerla.</summary>
public sealed class ExportImagesDialog : Window
{
    private static readonly int[] Resolutions = [72, 150, 300, 600];

    private readonly TextBox _pages = new() { Width = 220 };
    private readonly RadioButton _all = new() { Content = L.T("Todas"), IsChecked = true, GroupName = "pages" };
    private readonly RadioButton _some = new() { Content = L.T("Páginas:"), GroupName = "pages", VerticalAlignment = VerticalAlignment.Center };
    private readonly RadioButton _png = new() { Content = L.T("PNG (sin pérdida, ideal para texto y gráficos)"), IsChecked = true, GroupName = "format" };
    private readonly RadioButton _jpeg = new() { Content = L.T("JPEG (más liviano, ideal para fotos)"), GroupName = "format" };
    private readonly Slider _quality = new() { Width = 160, Minimum = 40, Maximum = 100, Value = 90, SmallChange = 1, LargeChange = 10, IsSnapToTickEnabled = true, TickFrequency = 5, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _qualityText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly ComboBox _dpi = new() { Width = 220 };
    private readonly TextBox _custom = new() { Width = 70, Text = "200", MaxLength = 4 };
    private readonly StackPanel _customRow, _qualityRow;
    private readonly TextBlock _size = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 440, Opacity = 0.75, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _error = PageDialogParts.Error();
    private readonly IReadOnlyList<(double Width, double Height)> _sheets;
    private readonly int _current;

    public ImageExportChoice? Result { get; private set; }

    /// <param name="sheets">El tamaño de cada página, en puntos.</param>
    internal ExportImagesDialog(IReadOnlyList<(double Width, double Height)> sheets, int currentPage)
    {
        _sheets = sheets;
        _current = currentPage;
        PageDialogParts.Prepare(this, L.T("Exportar páginas como imágenes"));
        _pages.Text = currentPage.ToString(CultureInfo.InvariantCulture);
        _pages.GotFocus += (_, _) => _some.IsChecked = true;
        AutomationProperties.SetName(_pages, L.T("Páginas a exportar"));
        foreach (int r in Resolutions)
        {
            _dpi.Items.Add(r switch
            {
                72 => L.T("72 ppp (pantalla, liviano)"), 150 => L.T("150 ppp (recomendado)"), 300 => L.T("300 ppp (impresión, pesado)"), _ => L.T("600 ppp (máximo detalle, muy pesado)"),
            });
        }
        _dpi.Items.Add(L.T("Otra…"));
        _dpi.SelectedIndex = 1;
        _customRow = PageDialogParts.Row(L.T("Otra resolución:"), _custom, L.F($"ppp, de {ImageSize.MinDpi} a {ImageSize.MaxDpi}"));
        _qualityRow = PageDialogParts.Row(L.T("Calidad:"), _quality);
        _qualityRow.Children.Add(_qualityText);

        var ok = new Button { Content = L.T("Elegir carpeta y exportar…"), IsDefault = true };
        ok.SetResourceReference(StyleProperty, "AccentButtonStyle");
        ok.Click += (_, _) => Accept();

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = L.F($"El documento tiene {sheets.Count} páginas."), Margin = new Thickness(0, 0, 0, 8) },
                _all,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0),
                    Children = { _some, new Border { Width = 8 }, _pages },
                },
                new TextBlock { Text = L.T("Ejemplos: 3   ·   1-5   ·   1,3,8-10"), Opacity = 0.7, FontSize = 12, Margin = new Thickness(24, 2, 0, 0) },
                new TextBlock { Text = L.T("Formato:"), Margin = new Thickness(0, 14, 0, 4) },
                _png,
                _jpeg,
                _qualityRow,
                PageDialogParts.Row(L.T("Resolución:"), _dpi),
                _customRow,
                _size,
                PageDialogParts.Note(L.T("Se crea un archivo por página en la carpeta que elija; los comentarios y los campos rellenados se incluyen tal como se ven.")),
                _error,
                PageDialogParts.Buttons(ok, new Button { Content = L.T("Cancelar"), IsCancel = true }),
            },
        };
        _jpeg.Checked += (_, _) => Update();
        _png.Checked += (_, _) => Update();
        _all.Checked += (_, _) => Update();
        _some.Checked += (_, _) => Update();
        _quality.ValueChanged += (_, _) => Update();
        _dpi.SelectionChanged += (_, _) => Update();
        _custom.TextChanged += (_, _) => Update();
        _pages.TextChanged += (_, _) => Update();
        Update();
    }

    private int? Dpi => _dpi.SelectedIndex < Resolutions.Length ? Resolutions[Math.Max(0, _dpi.SelectedIndex)]
        : int.TryParse(_custom.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int dpi) && dpi is >= ImageSize.MinDpi and <= ImageSize.MaxDpi ? dpi : null;

    private bool TryPages(out int[] pages, out string error)
    {
        error = "";
        pages = _all.IsChecked == true ? [.. Enumerable.Range(0, _sheets.Count)] : [];
        return _all.IsChecked == true || PageRanges.TryParse(_pages.Text, _sheets.Count, out pages, out error);
    }

    /// <summary>Qué va a salir: cuántas imágenes, de qué tamaño, y si alguna no llega a la resolución pedida.</summary>
    private void Update()
    {
        _error.Text = "";
        _qualityRow.Visibility = _jpeg.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _customRow.Visibility = _dpi.SelectedIndex == Resolutions.Length ? Visibility.Visible : Visibility.Collapsed;
        _qualityText.Text = ((int)_quality.Value).ToString(CultureInfo.CurrentCulture) + " %";
        if (Dpi is not { } dpi || !TryPages(out int[] pages, out _) || pages.Length == 0)
        {
            _size.Text = "";
            return;
        }
        int shown = pages.Contains(_current - 1) ? _current - 1 : pages[0];
        var (w, h, _) = ImageSize.Of(_sheets[shown].Width, _sheets[shown].Height, dpi);
        _size.Text = L.F($"{pages.Length} imagen(es). La página {shown + 1} medirá {w} × {h} píxeles.");
        int reduced = pages.Count(p => ImageSize.Of(_sheets[p].Width, _sheets[p].Height, dpi).Dpi < dpi - 1);
        if (reduced > 0) _size.Text += " " + L.F($"{reduced} página(s) son tan grandes que saldrán a menos resolución.");
    }

    internal void Accept()
    {
        if (!TryPages(out int[] pages, out string error))
        {
            _error.Text = error;
            return;
        }
        if (Dpi is not { } dpi)
        {
            _error.Text = L.F($"La resolución debe ser un número entre {ImageSize.MinDpi} y {ImageSize.MaxDpi}.");
            _custom.Focus();
            return;
        }
        Result = new ImageExportChoice(pages, _jpeg.IsChecked == true ? ImageExportFormat.Jpeg : ImageExportFormat.Png, dpi, (int)_quality.Value);
        if (IsLoaded) DialogResult = true; // una prueba puede aceptar sin haberla mostrado
    }

    /// <summary>Para las pruebas: elige sin pasar por el mouse.</summary>
    internal void Choose(string pages, bool jpeg, int dpi, int quality)
    {
        _some.IsChecked = true;
        _pages.Text = pages;
        _jpeg.IsChecked = jpeg;
        _png.IsChecked = !jpeg;
        int known = Array.IndexOf(Resolutions, dpi);
        _dpi.SelectedIndex = known >= 0 ? known : Resolutions.Length;
        if (known < 0) _custom.Text = dpi.ToString(CultureInfo.InvariantCulture);
        _quality.Value = quality;
    }

    internal (string Size, string Error) Said => (_size.Text, _error.Text);

    public static ImageExportChoice? Ask(Window owner, IReadOnlyList<(double Width, double Height)> sheets, int currentPage)
    {
        var dialog = new ExportImagesDialog(sheets, currentPage) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }
}
