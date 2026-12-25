using System.Windows;
using System.Windows.Media;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pages;

namespace ThorPdf.App;

/// <summary>Una página en la ventana de organizar: de qué documento viene, cuánto se gira, qué se recorta y qué tamaño tendrá.</summary>
public sealed class OrganizerItem : ObservableObject
{
    public const double Box = 120;

    private readonly double _widthPt, _heightPt;
    private int _turns;
    private int _position;
    private PageShape? _shape;
    private ImageSource? _thumb;

    public OrganizerItem(int source, int pageIndex, string sourceName, double widthPt, double heightPt, int turns, PageShape? shape = null)
    {
        Source = source;
        PageIndex = pageIndex;
        SourceName = sourceName;
        (_widthPt, _heightPt) = (Math.Max(1, widthPt), Math.Max(1, heightPt));
        _turns = turns;
        _shape = shape;
    }

    public static OrganizerItem Blank(double widthPt, double heightPt) => new(PagePick.BlankSource, 0, "", widthPt, heightPt, 0);

    /// <summary>Otra página igual a esta, con su mismo giro y recorte.</summary>
    public OrganizerItem Copy() => new(Source, PageIndex, SourceName, _widthPt, _heightPt, _turns, _shape) { IsCopy = true, _thumb = _thumb };

    public int Source { get; }
    public int PageIndex { get; }
    public string SourceName { get; }
    public bool IsCopy { get; private init; }
    public bool IsBlank => Source == PagePick.BlankSource;
    public bool IsInserted => Source > 0;

    /// <summary>Lo que se le pide al motor. El recorte va sobre la página sin girar.</summary>
    public PagePick Pick
    {
        get
        {
            if (!IsBlank) return new PagePick(Source, PageIndex, Turns, _shape);
            var (w, h) = PaperPt;
            return PagePick.Blank((float)Math.Clamp(w, PageShape.MinPt, PageShape.MaxPt), (float)Math.Clamp(h, PageShape.MinPt, PageShape.MaxPt)) with { QuarterTurns = Turns };
        }
    }

    // ---------------------------------------------------------------- Tamaño y recorte

    /// <summary>Recorte y tamaño, sobre la página sin girar. Null: como está en su documento.</summary>
    public PageShape? Shape
    {
        get => _shape;
        set
        {
            if (!Set(ref _shape, value)) return;
            foreach (string name in (string[])[nameof(ThumbWidth), nameof(ThumbHeight), nameof(ImageLeft), nameof(ImageTop), nameof(ImageWidth), nameof(ImageHeight), nameof(ImageClip), nameof(SizeText), nameof(AccessibleName)])
            {
                OnPropertyChanged(name);
            }
        }
    }

    private (double Width, double Height) PaperPt => _shape?.SizeOf(_widthPt, _heightPt) ?? (_widthPt, _heightPt);

    /// <summary>Tamaño de la página de origen tal como se ve aquí, con el giro.</summary>
    public (double Width, double Height) SeenSourcePt => _turns % 2 == 1 ? (_heightPt, _widthPt) : (_widthPt, _heightPt);

    /// <summary>Tamaño con que quedará, con el giro.</summary>
    public (double Width, double Height) SeenPaperPt => _turns % 2 == 1 ? (PaperPt.Height, PaperPt.Width) : PaperPt;

    private double Scale => Box / Math.Max(PaperPt.Width, PaperPt.Height);
    private (double X, double Y, double Width, double Height) Place => (_shape ?? new PageShape(0, 0, 0, 0)).PlaceOf(_widthPt, _heightPt);

    public double ThumbWidth => Math.Max(16, PaperPt.Width * Scale);
    public double ThumbHeight => Math.Max(16, PaperPt.Height * Scale);
    public double ImageLeft => Place.X * Scale;
    public double ImageTop => Place.Y * Scale;
    public double ImageWidth => Math.Max(1, Place.Width * Scale);
    public double ImageHeight => Math.Max(1, Place.Height * Scale);

    /// <summary>Lo recortado no se ve, aunque la hoja nueva sea más grande.</summary>
    public Geometry? ImageClip
    {
        get
        {
            if (_shape is not { Crops: true } s) return null;
            var clip = new RectangleGeometry(new Rect(ImageWidth * s.Left, ImageHeight * s.Top, ImageWidth * (1 - s.Left - s.Right), ImageHeight * (1 - s.Top - s.Bottom)));
            clip.Freeze();
            return clip;
        }
    }

    public string SizeText
    {
        get
        {
            var (w, h) = SeenPaperPt;
            string size = L.F($"{w / PaperSize.PointsPerMm:0.#} × {h / PaperSize.PointsPerMm:0.#} mm");
            return _shape is { Crops: true } ? L.F($"{size}, recortada") : size;
        }
    }

    // ---------------------------------------------------------------- Lo que se ve

    public Visibility PlaceholderVisibility => IsInserted && _thumb is null ? Visibility.Visible : Visibility.Collapsed;
    public string Placeholder => L.F($"{SourceName}\npágina {PageIndex + 1}");

    public int Turns
    {
        get => _turns;
        set
        {
            if (Set(ref _turns, ((value % 4) + 4) % 4))
            {
                OnPropertyChanged(nameof(Angle));
                OnPropertyChanged(nameof(SizeText));
                OnPropertyChanged(nameof(AccessibleName));
            }
        }
    }

    public double Angle => _turns * 90;

    public ImageSource? Thumb
    {
        get => _thumb;
        set
        {
            if (Set(ref _thumb, value)) OnPropertyChanged(nameof(PlaceholderVisibility));
        }
    }

    public int Position
    {
        get => _position;
        set
        {
            if (Set(ref _position, value))
            {
                OnPropertyChanged(nameof(Caption));
                OnPropertyChanged(nameof(AccessibleName));
            }
        }
    }

    public string Caption => IsBlank ? L.F($"{Position}  (en blanco)")
        : IsInserted ? L.F($"{Position}  (insertada)")
        : IsCopy ? L.F($"{Position}  (copia de {PageIndex + 1})")
        : Position == PageIndex + 1 ? $"{Position}" : L.F($"{Position}  (era {PageIndex + 1})");

    public string AccessibleName
    {
        get
        {
            string turned = Turns != 0 ? L.F($", girada {Turns * 90}°") : "";
            string what = IsBlank ? L.F($"Posición {Position}: página en blanco{turned}")
                : IsInserted ? L.F($"Posición {Position}: página {PageIndex + 1} de {SourceName}{turned}")
                : IsCopy ? L.F($"Posición {Position}: copia de la página {PageIndex + 1}{turned}")
                : L.F($"Posición {Position}: página {PageIndex + 1} del original{turned}");
            return $"{what}, {SizeText}";
        }
    }
}
