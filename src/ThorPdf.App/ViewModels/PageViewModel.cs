using System.Collections.ObjectModel;
using System.Windows.Media;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App.ViewModels;

/// <summary>Resaltado de búsqueda en coordenadas de un lienzo de 1000 x 1000 que se estira sobre la página.</summary>
public sealed record HighlightRect(double X, double Y, double W, double H, bool IsCurrent)
{
    private static readonly Brush Normal = Freeze(new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xD5, 0x00)));
    private static readonly Brush Current = Freeze(new SolidColorBrush(Color.FromArgb(0x88, 0xFF, 0x6D, 0x00)));

    public Brush Brush => IsCurrent ? Current : Normal;

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }
}

public sealed class PageViewModel : ObservableObject
{
    /// <summary>Margen vertical entre páginas, en DIP (Margin 6 arriba + 6 abajo).</summary>
    public const double Gap = 12;

    /// <summary>Lado mayor de una miniatura, en DIP.</summary>
    public const double ThumbBox = 112;

    private double _displayWidth;
    private double _displayHeight;
    private double _thumbWidth;
    private double _thumbHeight;
    private ImageSource? _image;
    private ImageSource? _thumb;
    private string? _error;

    public PageViewModel(int index, int pageCount, float widthPt, float heightPt)
    {
        Index = index;
        WidthPt = widthPt;
        HeightPt = heightPt;
        AccessibleName = $"Página {index + 1} de {pageCount}";
    }

    /// <summary>Documento al que pertenece la página (para no depender de la pestaña seleccionada).</summary>
    public DocumentViewModel? Owner { get; init; }

    public int Index { get; }
    public int Number => Index + 1;
    public float WidthPt { get; }
    public float HeightPt { get; }
    public string AccessibleName { get; }

    public double DisplayWidth { get => _displayWidth; private set => Set(ref _displayWidth, value); }
    public double DisplayHeight { get => _displayHeight; private set => Set(ref _displayHeight, value); }
    public double ThumbWidth { get => _thumbWidth; private set => Set(ref _thumbWidth, value); }
    public double ThumbHeight { get => _thumbHeight; private set => Set(ref _thumbHeight, value); }

    public ImageSource? Image { get => _image; set => Set(ref _image, value); }
    public ImageSource? Thumb { get => _thumb; set => Set(ref _thumb, value); }

    public string? Error
    {
        get => _error;
        set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); }
    }

    public bool HasError => _error is not null;

    /// <summary>La página tiene un contenedor visual creado (está en pantalla o cerca).</summary>
    public bool IsRealized { get; set; }
    public bool IsThumbRealized { get; set; }

    /// <summary>Zoom y rotación con los que se generó la imagen actual.</summary>
    public double RenderedZoom { get; set; }
    public int RenderedRotation { get; set; }

    public bool IsRendering { get; set; }
    public bool IsThumbRendering { get; set; }

    /// <summary>Coincidencias de búsqueda de esta página, normalizadas a la página sin rotar.</summary>
    public HitRect[]? SearchHits { get; set; }

    public ObservableCollection<HighlightRect> Highlights { get; } = [];

    /// <summary>Puntos PDF (1/72") a DIP de WPF (1/96") con el zoom y la rotación (cuartos de vuelta) indicados.</summary>
    public void ApplyZoom(double zoom, int rotation)
    {
        bool swap = rotation % 2 == 1;
        double w = swap ? HeightPt : WidthPt;
        double h = swap ? WidthPt : HeightPt;
        DisplayWidth = Math.Round(w * 96.0 / 72.0 * zoom);
        DisplayHeight = Math.Round(h * 96.0 / 72.0 * zoom);
        double s = ThumbBox / Math.Max(w, h);
        ThumbWidth = Math.Max(8, Math.Round(w * s));
        ThumbHeight = Math.Max(8, Math.Round(h * s));
    }

    /// <summary>Recalcula los resaltados para la rotación de vista actual.</summary>
    public void RefreshHighlights(int rotation, int currentMatch)
    {
        Highlights.Clear();
        if (SearchHits is null) return;
        foreach (var r in SearchHits)
        {
            var (x, y, w, h) = Rotate(r.X, r.Y, r.Width, r.Height, rotation);
            Highlights.Add(new HighlightRect(x * 1000, y * 1000, Math.Max(w * 1000, 2), Math.Max(h * 1000, 2), r.Match == currentMatch));
        }
    }

    /// <summary>Posición vertical relativa (0..1) de una coincidencia en la vista rotada.</summary>
    public double MatchTop(int match, int rotation)
    {
        if (SearchHits is null) return 0;
        foreach (var r in SearchHits)
        {
            if (r.Match == match) return Rotate(r.X, r.Y, r.Width, r.Height, rotation).Y;
        }
        return 0;
    }

    private static (double X, double Y, double W, double H) Rotate(double x, double y, double w, double h, int rotation) => rotation switch
    {
        1 => (1 - y - h, x, h, w),          // 90° en sentido horario
        2 => (1 - x - w, 1 - y - h, w, h),  // 180°
        3 => (y, 1 - x - w, h, w),          // 270°
        _ => (x, y, w, h),
    };
}
