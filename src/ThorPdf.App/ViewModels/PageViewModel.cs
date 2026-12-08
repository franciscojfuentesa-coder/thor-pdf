using System.Windows.Media;

namespace ThorPdf.App.ViewModels;

public sealed class PageViewModel : ObservableObject
{
    /// <summary>Margen vertical entre páginas, en DIP.</summary>
    public const double Gap = 12;

    private double _displayWidth;
    private double _displayHeight;
    private ImageSource? _image;
    private string? _error;

    public PageViewModel(int index, int pageCount, float widthPt, float heightPt)
    {
        Index = index;
        WidthPt = widthPt;
        HeightPt = heightPt;
        AccessibleName = $"Página {index + 1} de {pageCount}";
    }

    public int Index { get; }
    public float WidthPt { get; }
    public float HeightPt { get; }
    public string AccessibleName { get; }

    public double DisplayWidth { get => _displayWidth; private set => Set(ref _displayWidth, value); }
    public double DisplayHeight { get => _displayHeight; private set => Set(ref _displayHeight, value); }

    public ImageSource? Image { get => _image; set => Set(ref _image, value); }

    public string? Error
    {
        get => _error;
        set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); }
    }

    public bool HasError => _error is not null;

    /// <summary>La página tiene un contenedor visual creado (está en pantalla o cerca).</summary>
    public bool IsRealized { get; set; }

    /// <summary>Zoom con el que se generó la imagen actual.</summary>
    public double RenderedZoom { get; set; }

    public bool IsRendering { get; set; }

    /// <summary>Puntos PDF (1/72") a DIP de WPF (1/96") con el zoom indicado.</summary>
    public void ApplyZoom(double zoom)
    {
        DisplayWidth = Math.Round(WidthPt * 96.0 / 72.0 * zoom);
        DisplayHeight = Math.Round(HeightPt * 96.0 / 72.0 * zoom);
    }
}
