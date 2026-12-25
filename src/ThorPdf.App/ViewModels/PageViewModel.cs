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

/// <summary>Rectángulo de selección de texto (lienzo 1000 x 1000).</summary>
public sealed record SelectionRect(double X, double Y, double W, double H);

/// <summary>Marco del comentario elegido (lienzo 1000 x 1000); <paramref name="Bounds"/>: su lugar en la página sin girar.</summary>
public sealed record CommentFocus(double X, double Y, double W, double H, HitRect Bounds);

/// <summary>Zona activa de un enlace (lienzo 1000 x 1000).</summary>
public sealed record LinkOverlay(double X, double Y, double W, double H, PageLink Link)
{
    public string ToolTip => Link.Kind switch
    {
        LinkKind.Internal => L.F($"Ir a la página {Link.TargetPage + 1}"),
        LinkKind.Uri => L.F($"Enlace externo: {Link.Target}\n(se pedirá confirmación antes de abrirlo)"),
        _ => L.F($"Acción bloqueada: intenta {Link.Target}"),
    };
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
        AccessibleName = L.F($"Página {index + 1} de {pageCount}");
    }

    /// <summary>Documento al que pertenece la página (para no depender de la pestaña seleccionada).</summary>
    public DocumentViewModel? Owner { get; init; }

    public int Index { get; }
    public int Number => Index + 1;
    public float WidthPt { get; private set; }
    public float HeightPt { get; private set; }

    /// <summary>
    /// La página se giró en el documento abierto: toma su tamaño nuevo y descarta lo calculado con la orientación
    /// anterior (imagen, miniatura, búsqueda, selección y enlaces se vuelven a pedir).
    /// </summary>
    public void ReplaceSize(float widthPt, float heightPt)
    {
        WidthPt = widthPt;
        HeightPt = heightPt;
        SearchHits = null;
        Highlights.Clear();
        SelectionHits = null;
        SelectionRects.Clear();
        RawLinks = null;
        LinksRequested = false;
        Links.Clear();
        Image = null;
        Thumb = null;
        RenderedZoom = 0;
    }
    public string AccessibleName { get; private set; }

    /// <summary>Cambió el idioma de la interfaz.</summary>
    public void RefreshLanguage(int rotation, Func<string, string> convert)
    {
        AccessibleName = convert(AccessibleName);
        OnPropertyChanged(nameof(AccessibleName));
        OnPropertyChanged(nameof(PendingText));
        OnPropertyChanged(nameof(ThumbName));
        if (Error is { } error) Error = convert(error);
        if (Links.Count > 0) RefreshLinks(rotation); // la ayuda de cada enlace
        foreach (var f in FieldProposals) f.RefreshLanguage();
    }

    public double DisplayWidth { get => _displayWidth; private set => Set(ref _displayWidth, value); }
    public double DisplayHeight { get => _displayHeight; private set => Set(ref _displayHeight, value); }
    public double ThumbWidth { get => _thumbWidth; private set => Set(ref _thumbWidth, value); }
    public double ThumbHeight { get => _thumbHeight; private set => Set(ref _thumbHeight, value); }

    /// <summary>El comentario elegido en el panel, marcado sobre la página (null: ninguno de esta).</summary>
    public CommentFocus? CommentFocus { get => _commentFocus; set => Set(ref _commentFocus, value); }
    private CommentFocus? _commentFocus;

    /// <summary>Conversaciones sin resolver de la página, para su miniatura.</summary>
    public int PendingComments
    {
        get => _pendingComments;
        set
        {
            if (!Set(ref _pendingComments, value)) return;
            OnPropertyChanged(nameof(HasPending));
            OnPropertyChanged(nameof(PendingText));
            OnPropertyChanged(nameof(ThumbName));
        }
    }
    private int _pendingComments;
    public bool HasPending => _pendingComments > 0;
    public string PendingText => _pendingComments == 1 ? L.T("1 comentario pendiente") : L.F($"{_pendingComments} comentarios pendientes");
    public string ThumbName => HasPending ? AccessibleName + ". " + PendingText : AccessibleName;

    /// <summary>La cantidad es la de ahora (un cambio en la página la vuelve incierta).</summary>
    internal bool PendingKnown { get; set; }
    internal bool CountingPending { get; set; }

    public ImageSource? Image { get => _image; set => Set(ref _image, value); }
    public ImageSource? Thumb { get => _thumb; set => Set(ref _thumb, value); }

    /// <summary>Giro con el que se dibujó la miniatura actual.</summary>
    public int ThumbRotation { get; set; }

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
    public ReadingMode RenderedMode { get; set; }
    public CommentView RenderedComments { get; set; }

    public bool IsRendering { get; set; }
    public bool IsThumbRendering { get; set; }

    /// <summary>Coincidencias de búsqueda de esta página, normalizadas a la página sin rotar.</summary>
    public HitRect[]? SearchHits { get; set; }

    public ObservableCollection<HighlightRect> Highlights { get; } = [];

    /// <summary>Selección de texto actual en esta página (normalizada a la página sin rotar).</summary>
    public HitRect[]? SelectionHits { get; set; }
    public ObservableCollection<SelectionRect> SelectionRects { get; } = [];

    /// <summary>Enlaces de la página (normalizados a la página sin rotar); null si aún no se pidieron.</summary>
    public PageLink[]? RawLinks { get; set; }
    public bool LinksRequested { get; set; }
    public ObservableCollection<LinkOverlay> Links { get; } = [];

    /// <summary>Imágenes movibles marcadas en la página (solo en Editar → Imágenes).</summary>
    public ObservableCollection<ImageOverlay> ImageOverlays { get; } = [];

    /// <summary>Párrafos editables marcados en la página (solo en «Editar texto»).</summary>
    public ObservableCollection<TextBlockOverlay> TextBlocks { get; } = [];

    /// <summary>Guías de alineación mientras se acomoda un párrafo, texto o imagen.</summary>
    public ObservableCollection<SnapGuide> Guides { get; } = [];

    /// <summary>Campos propuestos al identificar un formulario (solo mientras se revisan).</summary>
    public ObservableCollection<FieldProposalItem> FieldProposals { get; } = [];

    public void RefreshSelection(int rotation)
    {
        SelectionRects.Clear();
        if (SelectionHits is null) return;
        foreach (var r in SelectionHits)
        {
            var (x, y, w, h) = Rotate(r.X, r.Y, r.Width, r.Height, rotation);
            SelectionRects.Add(new SelectionRect(x * 1000, y * 1000, Math.Max(w * 1000, 2), Math.Max(h * 1000, 2)));
        }
    }

    /// <summary>Zonas marcadas para ocultar (normalizadas a la página sin rotar) y su dibujo en la vista.</summary>
    public List<HitRect> RedactionHits { get; } = [];
    public ObservableCollection<SelectionRect> RedactionRects { get; } = [];

    public void RefreshRedactions(int rotation)
    {
        RedactionRects.Clear();
        foreach (var r in RedactionHits)
        {
            var (x, y, w, h) = Rotate(r.X, r.Y, r.Width, r.Height, rotation);
            RedactionRects.Add(new SelectionRect(x * 1000, y * 1000, Math.Max(w * 1000, 2), Math.Max(h * 1000, 2)));
        }
    }

    public void RefreshLinks(int rotation)
    {
        Links.Clear();
        if (RawLinks is null) return;
        foreach (var l in RawLinks)
        {
            var (x, y, w, h) = Rotate(l.Rect.X, l.Rect.Y, l.Rect.Width, l.Rect.Height, rotation);
            Links.Add(new LinkOverlay(x * 1000, y * 1000, w * 1000, h * 1000, l));
        }
    }

    /// <summary>Convierte un punto relativo de la vista rotada (0..1) a la página sin rotar.</summary>
    public static (double X, double Y) Unrotate(double u, double v, int rotation) => rotation switch
    {
        1 => (v, 1 - u),
        2 => (1 - u, 1 - v),
        3 => (1 - v, u),
        _ => (u, v),
    };

    /// <summary>Convierte un punto relativo de la página sin rotar a la vista rotada (lo contrario de <see cref="Unrotate"/>).</summary>
    public static (double U, double V) Rotate(double x, double y, int rotation) => (((rotation % 4) + 4) % 4) switch
    {
        1 => (1 - y, x),
        2 => (1 - x, 1 - y),
        3 => (y, 1 - x),
        _ => (x, y),
    };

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
        foreach (var f in FieldProposals) f.Layout(DisplayWidth, DisplayHeight);
        foreach (var i in ImageOverlays) i.Layout(DisplayWidth, DisplayHeight);
        foreach (var t in TextBlocks) t.Layout(DisplayWidth, DisplayHeight, WidthPt > 0 ? DisplayWidth / WidthPt : 1);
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

    internal static (double X, double Y, double W, double H) Rotate(double x, double y, double w, double h, int rotation) => rotation switch
    {
        1 => (1 - y - h, x, h, w),          // 90° en sentido horario
        2 => (1 - x - w, 1 - y - h, w, h),  // 180°
        3 => (y, 1 - x - w, h, w),          // 270°
        _ => (x, y, w, h),
    };
}
