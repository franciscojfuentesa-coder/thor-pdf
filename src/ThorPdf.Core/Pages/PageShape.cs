namespace ThorPdf.Core.Pages;

/// <summary>
/// Recorte y tamaño de una página en el documento nuevo. Lo que se recorta de cada lado va como fracción de la página tal como se ve; el tamaño
/// va en puntos (0: el que tenga). Recortar solo esconde: el contenido de los bordes sigue dentro del PDF.
/// </summary>
/// <param name="Scale">Con un tamaño nuevo: agrandar o achicar el contenido para que quepa. Si no, queda igual y centrado.</param>
public sealed record PageShape(float Left, float Top, float Right, float Bottom, float WidthPt = 0, float HeightPt = 0, bool Scale = false)
{
    /// <summary>Entre 1 cm y el máximo que admite el formato PDF (200 pulgadas).</summary>
    public const float MinPt = 28f, MaxPt = 14400f;

    /// <summary>Lo menos que puede quedar a la vista de un lado: recortar más dejaría una página vacía.</summary>
    public const float MinVisible = 0.05f;

    public static PageShape Blank(float widthPt, float heightPt) => new(0, 0, 0, 0, widthPt, heightPt);

    public bool Resizes => WidthPt > 0;
    public bool Crops => Left > 0 || Top > 0 || Right > 0 || Bottom > 0;

    public bool IsValid
    {
        get
        {
            foreach (float side in (float[])[Left, Top, Right, Bottom])
            {
                if (!(side >= 0 && side < 1)) return false; // también rechaza lo que no es un número
            }
            if (Left + Right > 1 - MinVisible || Top + Bottom > 1 - MinVisible) return false;
            if (WidthPt == 0 && HeightPt == 0) return true;
            return WidthPt is >= MinPt and <= MaxPt && HeightPt is >= MinPt and <= MaxPt;
        }
    }

    /// <summary>
    /// El mismo recorte y tamaño, dichos sobre la página antes de girarla <paramref name="turns"/> cuartos de vuelta a la derecha: lo que se ve a la
    /// izquierda de una página girada una vez es su borde de abajo.
    /// </summary>
    public PageShape BeforeTurning(int turns) => (((turns % 4) + 4) % 4) switch
    {
        1 => this with { Left = Top, Top = Right, Right = Bottom, Bottom = Left, WidthPt = HeightPt, HeightPt = WidthPt },
        2 => this with { Left = Right, Top = Bottom, Right = Left, Bottom = Top },
        3 => this with { Left = Bottom, Top = Left, Right = Top, Bottom = Right, WidthPt = HeightPt, HeightPt = WidthPt },
        _ => this,
    };

    /// <summary>Tamaño con el que se ve la página que medía eso.</summary>
    public (double Width, double Height) SizeOf(double widthPt, double heightPt) => Resizes
        ? (WidthPt, HeightPt)
        : (widthPt * (1 - Left - Right), heightPt * (1 - Top - Bottom));

    /// <summary>Dónde queda, en la página nueva, la página entera de antes (también lo recortado). En puntos y desde arriba a la izquierda.</summary>
    public (double X, double Y, double Width, double Height) PlaceOf(double widthPt, double heightPt)
    {
        var (w, h) = SizeOf(widthPt, heightPt);
        double shownW = widthPt * (1 - Left - Right), shownH = heightPt * (1 - Top - Bottom);
        double scale = Resizes && Scale ? Math.Min(w / shownW, h / shownH) : 1;
        return ((w - shownW * scale) / 2 - widthPt * Left * scale, (h - shownH * scale) / 2 - heightPt * Top * scale, widthPt * scale, heightPt * scale);
    }
}

/// <summary>Tamaños de papel con nombre. Las medidas son exactas y están en milímetros, en vertical.</summary>
public sealed record PaperSize(string Name, double WidthMm, double HeightMm)
{
    public const double PointsPerMm = 72 / 25.4;

    public float WidthPt => (float)(WidthMm * PointsPerMm);
    public float HeightPt => (float)(HeightMm * PointsPerMm);

    /// <summary>«Oficio» es el que se usa en Chile, 216 × 330 mm (8,5 × 13 pulgadas). El de Estados Unidos es más largo y se llama Legal.</summary>
    public static IReadOnlyList<PaperSize> All =>
    [
        new(L.T("Carta"), 215.9, 279.4),
        new(L.T("Oficio"), 215.9, 330.2),
        new("Legal", 215.9, 355.6),
        new("A4", 210, 297),
        new("A3", 297, 420),
        new("A5", 148, 210),
    ];

    public string Label => L.F($"{Name} ({WidthMm:0.#} × {HeightMm:0.#} mm)");
}
