using System.Windows;
using System.Windows.Controls;
using ThorPdf.Core;

namespace ThorPdf.App;

public enum ImageExportFormat
{
    Png,
    Jpeg,
}

/// <summary>Páginas, formato y resolución para exportar páginas como imágenes.</summary>
public sealed record ImageExportChoice(int[] Pages, ImageExportFormat Format, int Dpi);

public sealed class ExportImagesDialog : Window
{
    private static readonly int[] Resolutions = [72, 150, 300];

    private readonly TextBox _pages = new() { Width = 220 };
    private readonly RadioButton _all = new() { Content = L.T("Todas"), IsChecked = true, GroupName = "pages" };
    private readonly RadioButton _some = new() { Content = L.T("Páginas:"), GroupName = "pages", VerticalAlignment = VerticalAlignment.Center };
    private readonly RadioButton _png = new() { Content = L.T("PNG (sin pérdida, ideal para texto y gráficos)"), IsChecked = true, GroupName = "format" };
    private readonly RadioButton _jpeg = new() { Content = L.T("JPEG (más liviano, ideal para fotos)"), GroupName = "format" };
    private readonly ComboBox _dpi = new() { Width = 220 };
    private readonly TextBlock _error = new() { Foreground = ThemeBrushes.Danger, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
    private readonly int _pageCount;

    public ImageExportChoice? Result { get; private set; }

    private ExportImagesDialog(int pageCount, int currentPage)
    {
        _pageCount = pageCount;
        Title = L.T("Exportar páginas como imágenes");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        _pages.Text = currentPage.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _pages.GotFocus += (_, _) => _some.IsChecked = true;
        System.Windows.Automation.AutomationProperties.SetName(_pages, L.T("Páginas a exportar"));
        foreach (int r in Resolutions)
        {
            _dpi.Items.Add(r switch { 72 => L.T("72 ppp (pantalla, liviano)"), 150 => L.T("150 ppp (recomendado)"), _ => L.T("300 ppp (impresión, pesado)") });
        }
        _dpi.SelectedIndex = 1;

        var ok = new Button { Content = L.T("Elegir carpeta y exportar…"), IsDefault = true, MinWidth = 170, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => Accept();
        var cancel = new Button { Content = L.T("Cancelar"), IsCancel = true, MinWidth = 88 };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = L.F($"El documento tiene {pageCount} páginas."), Margin = new Thickness(0, 0, 0, 8) },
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
                new TextBlock { Text = L.T("Resolución:"), Margin = new Thickness(0, 14, 0, 4) },
                _dpi,
                new TextBlock
                {
                    Text = L.T("Se crea un archivo por página en la carpeta que elija; los comentarios y los campos rellenados se incluyen tal como se ven."),
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Opacity = 0.75, Margin = new Thickness(0, 14, 0, 0),
                },
                _error,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0),
                    Children = { ok, cancel },
                },
            },
        };
    }

    private void Accept()
    {
        _error.Text = "";
        int[] pages;
        if (_all.IsChecked == true)
        {
            pages = [.. Enumerable.Range(0, _pageCount)];
        }
        else if (!PageRanges.TryParse(_pages.Text, _pageCount, out pages, out string error))
        {
            _error.Text = error;
            return;
        }
        Result = new ImageExportChoice(pages, _jpeg.IsChecked == true ? ImageExportFormat.Jpeg : ImageExportFormat.Png, Resolutions[Math.Max(0, _dpi.SelectedIndex)]);
        DialogResult = true;
    }

    public static ImageExportChoice? Ask(Window owner, int pageCount, int currentPage)
    {
        var dialog = new ExportImagesDialog(pageCount, currentPage) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }
}
