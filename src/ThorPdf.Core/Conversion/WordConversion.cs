using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Conversion;

/// <summary>Cómo debe quedar el documento de Word.</summary>
public enum WordMode
{
    /// <summary>Texto corrido, fácil de cambiar: no se fuerza el lugar de cada cosa ni el salto de cada página.</summary>
    Editable,

    /// <summary>Texto, tablas e imágenes editables y cada página parecida a la original.</summary>
    Balanced,

    /// <summary>Cada cosa en su lugar exacto, en cuadros de texto sobre el fondo de la página. Se edita con más trabajo.</summary>
    Layout,
}

/// <summary>Los píxeles (BGRA, sin espacio entre filas) de una zona de la página.</summary>
public sealed record PartImage(byte[] Pixels, int Width, int Height);

/// <summary>De dónde salen las páginas: el motor aislado en la aplicación, o uno en el mismo proceso en las pruebas.</summary>
public interface IPageSource
{
    int PageCount { get; }

    Task<PageContent> ReadAsync(int page, CancellationToken ct);

    Task<PartImage> DrawAsync(RenderPartRequest request, CancellationToken ct);

    /// <summary>JPEG de una imagen opaca, o null si aquí no se puede: entonces se usa PNG.</summary>
    byte[]? Jpeg(PartImage image, int quality);

    /// <summary>Si la fuente está en este equipo.</summary>
    bool HasFont(string family);
}

public enum ConversionStage { Reading, Pictures, Writing }

public readonly record struct ConversionProgress(ConversionStage Stage, int Page, int Total);

/// <summary>Lo que se hizo y lo que no se pudo: para que nadie tenga que descubrirlo revisando el archivo.</summary>
public sealed class ConversionReport
{
    public int Pages { get; set; }
    public int Pictures { get; set; }
    public int Tables { get; set; }
    public int Links { get; set; }

    /// <summary>Páginas (desde 1) que quedaron como imagen, sin texto editable.</summary>
    public List<int> PicturePages { get; } = [];

    /// <summary>Páginas (desde 1) cuyo texto viene de un reconocimiento (OCR).</summary>
    public List<int> RecognizedPages { get; } = [];
    public List<int> BlankPages { get; } = [];

    /// <summary>Páginas con demasiado contenido para leerlo entero.</summary>
    public List<int> CutPages { get; } = [];

    /// <summary>Fuentes que no están en este equipo y la que se puso en su lugar.</summary>
    public SortedDictionary<string, string> Fonts { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Páginas con dibujos cuyos rótulos quedaron dentro de la imagen.</summary>
    public SortedSet<int> LabelsInPictures { get; } = [];

    /// <summary>Imágenes que no se incluyeron porque ya no cabían.</summary>
    public int PicturesLeftOut { get; set; }

    /// <summary>Palabras tapadas o invisibles que no se entregaron.</summary>
    public int HiddenWords { get; set; }

    /// <summary>Hojas del libro de Excel, y cuántas tablas se unieron porque seguían en la página siguiente.</summary>
    public int Sheets { get; set; }
    public int JoinedTables { get; set; }

    /// <summary>Celdas que pudieron ser un número o una fecha, pero admitían dos lecturas: quedaron como texto.</summary>
    public int AmbiguousCells { get; set; }

    /// <summary>Números como «1.250» que se leyeron según la región del equipo, porque el documento no lo aclaraba.</summary>
    public int CellsByRegion { get; set; }

    /// <summary>Páginas (desde 1) sin ninguna tabla, cuando solo se pidieron las tablas.</summary>
    public List<int> PagesWithoutTables { get; } = [];

    /// <summary>Páginas (desde 1) con texto fuera de sus tablas, que no se incluyó porque solo se pidieron las tablas.</summary>
    public List<int> TextLeftOut { get; } = [];

    /// <summary>Algo que conviene mirar en el resultado.</summary>
    public bool HasLimits => PicturePages.Count > 0 || RecognizedPages.Count > 0 || CutPages.Count > 0 || Fonts.Count > 0 || LabelsInPictures.Count > 0 || PicturesLeftOut > 0;
}

/// <summary>No hay ni una palabra: es un documento escaneado, y sin OCR solo daría fotos de las páginas.</summary>
public sealed class NoTextException() : Exception("El documento no tiene texto.");

public sealed record WordResult(byte[] Docx, ConversionReport Report);

/// <summary>Convierte un documento a Word: lo lee página por página, prepara sus imágenes y escribe el archivo.</summary>
public static class WordConversion
{
    /// <summary>Hasta aquí llegan las imágenes: un libro escaneado no debe agotar la memoria ni dar un archivo inmanejable.</summary>
    public const long MaxPictures = 200L * 1024 * 1024;

    private const float FineDpi = 200, PageDpi = 150;

    public static async Task<WordResult> ConvertAsync(IPageSource source, WordMode mode, IReadOnlyList<int>? pages = null, IProgress<ConversionProgress>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        pages ??= [.. Enumerable.Range(0, source.PageCount)];
        var contents = new List<PageContent>(pages.Count);
        for (int i = 0; i < pages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new ConversionProgress(ConversionStage.Reading, i + 1, pages.Count));
            contents.Add(await source.ReadAsync(pages[i], ct).ConfigureAwait(false));
        }
        if (mode != WordMode.Layout && contents.TrueForAll(c => c.Words.Length == 0)) throw new NoTextException();
        var document = await Task.Run(() => DocumentReader.Read(contents), ct).ConfigureAwait(false);
        contents.Clear();
        var report = new ConversionReport { Pages = pages.Count };

        long used = 0;
        for (int i = 0; i < document.Pages.Count; i++)
        {
            var page = document.Pages[i];
            progress?.Report(new ConversionProgress(ConversionStage.Pictures, i + 1, pages.Count));
            if (mode == WordMode.Layout) ToLayout(page);
            var figures = page.All().OfType<FigureBlock>().ToList();
            foreach (var figure in figures)
            {
                ct.ThrowIfCancellationRequested();
                if (used >= MaxPictures)
                {
                    report.PicturesLeftOut++;
                    continue;
                }
                figure.Picture = await DrawAsync(source, page, pages[i], figure, ct).ConfigureAwait(false);
                used += figure.Picture?.Data.Length ?? 0;
            }
            Note(report, page, i + 1, mode);
        }
        ct.ThrowIfCancellationRequested();
        progress?.Report(new ConversionProgress(ConversionStage.Writing, pages.Count, pages.Count));
        byte[] docx = await Task.Run(() => WordWriter.Write(document, mode, source.HasFont, report), ct).ConfigureAwait(false);
        return new WordResult(docx, report);
    }

    /// <summary>En «conservar diseño», todo lo que no es texto va en una sola imagen de fondo.</summary>
    private static void ToLayout(PageModel page)
    {
        if (page.Kind == PageKind.Blank) return;
        bool picture = page.Kind is PageKind.Picture or PageKind.Recognized;
        var figures = PageModel.Walk(page.Blocks).OfType<FigureBlock>().Concat(page.Fixed).Where(f => f.Labels.Length > 0 || f.Overlay).ToList();
        page.Fixed.Clear();
        page.Fixed.Add(new FigureBlock { Box = new Box(0, 0, page.Width, page.Height), Place = FigurePlace.Behind, Dpi = FineDpi });
        // El texto reconocido es una copia del que ya se ve en la imagen: encima de ella se vería dos veces.
        var blocks = picture ? [] : Flat(page.Blocks).ToList();
        page.Blocks.Clear();
        page.Blocks.AddRange(blocks);
        if (picture) return;
        // El fondo se dibuja sin textos: los rótulos de un diagrama van con su propia imagen, encima.
        foreach (var f in figures) f.Place = FigurePlace.Floating;
        page.Fixed.AddRange(figures);

        static IEnumerable<PageBlock> Flat(IEnumerable<PageBlock> blocks) => blocks.SelectMany(b =>
        {
            if (b is TableBlock { IsData: true } t) foreach (var c in t.Cells) c.Blocks.RemoveAll(x => x is not ParagraphBlock);
            return b switch
            {
                ParagraphBlock or TableBlock { IsData: true } => [b],
                TableBlock other => Flat(other.Cells.SelectMany(c => c.Blocks)),
                ColumnsBlock c => Flat(c.Columns.SelectMany(x => x)),
                _ => Enumerable.Empty<PageBlock>(),
            };
        });
    }

    private static void Note(ConversionReport report, PageModel page, int number, WordMode mode)
    {
        if (page.Kind == PageKind.Blank) report.BlankPages.Add(number);
        else if (page.Kind == PageKind.Picture || (page.Kind == PageKind.Recognized && mode == WordMode.Layout)) report.PicturePages.Add(number);
        else if (page.Kind == PageKind.Recognized) report.RecognizedPages.Add(number);
        if (page.Truncated) report.CutPages.Add(number);
        report.HiddenWords += page.Covered;
        foreach (var b in page.All())
        {
            if (b is FigureBlock { Picture: not null } f)
            {
                report.Pictures++;
                if (f.Labels.Length > 0) report.LabelsInPictures.Add(number);
            }
            else if (b is TableBlock { IsData: true }) report.Tables++;
        }
    }

    internal static async Task<PictureData?> DrawAsync(IPageSource source, PageModel page, int index, FigureBlock figure, CancellationToken ct)
    {
        var box = figure.Box.Cut(new Box(0, 0, page.Width, page.Height));
        if (box.Width < 1 || box.Height < 1) return null;
        bool whole = box.Width >= 0.98f * page.Width && box.Height >= 0.98f * page.Height;
        float dpi = whole ? PageDpi : figure.Dpi <= 0 ? FineDpi : Math.Clamp(figure.Dpi, 96, FineDpi);
        double scale = dpi / 72;
        double pixels = box.Width * scale * box.Height * scale;
        if (pixels > Limits.MaxBitmapPixels) scale *= Math.Sqrt(Limits.MaxBitmapPixels / pixels);
        int w = Math.Max(1, (int)Math.Round(box.Width * scale)), h = Math.Max(1, (int)Math.Round(box.Height * scale));
        if ((long)w * h > Limits.MaxBitmapPixels) (w, h) = (Math.Max(1, w - 1), Math.Max(1, h - 1));
        var image = await source.DrawAsync(new RenderPartRequest(index, box.X0 / page.Width, box.Y0 / page.Height, box.X1 / page.Width, box.Y1 / page.Height, w, h, figure.WithText || page.Kind == PageKind.Picture), ct).ConfigureAwait(false);
        return await Task.Run(() => Encode(source, image, dpi, whole), ct).ConfigureAwait(false);
    }

    /// <summary>JPEG para fotos; PNG para dibujos, transparencias y todo lo que con pocos colores pesa menos. Null si no se ve nada.</summary>
    private static PictureData? Encode(IPageSource source, PartImage image, float dpi, bool whole)
    {
        // Una página entera va sobre el blanco de la hoja: sin transparencia pesa menos y ningún programa deja bordes oscuros.
        if (whole) image = Flatten(image);
        var pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(image.Pixels.AsSpan(0, image.Width * image.Height * 4));
        bool clear = false, seen = false;
        var colors = new HashSet<uint>();
        for (int i = 0; i < pixels.Length; i++)
        {
            uint p = pixels[i];
            clear |= p >> 24 < 255;
            seen |= p >> 24 > 0 && p != 0xFFFFFFFF;
            if (p >> 24 == 0) pixels[i] = p = 0x00FFFFFF; // transparente, pero blanco: al achicarla, algunos programas mezclan ese color en el borde
            if (colors.Count <= 256) colors.Add(p);
        }
        if (!seen) return null;
        if (!clear && colors.Count > 256 && source.Jpeg(image, 88) is { } jpeg) return new PictureData(jpeg, true);
        byte[] png = PngWriter.Encode(image.Pixels, image.Width, image.Height, dpi);
        if (png.Length < 1_500_000 || !clear) return new PictureData(png, false);
        // Una foto grande con un borde suave: sobre el blanco de la hoja se ve igual y pesa mucho menos.
        return source.Jpeg(Flatten(image), 88) is { } small && small.Length < png.Length ? new PictureData(small, true) : new PictureData(png, false);
    }

    /// <summary>La imagen sobre el blanco de la hoja.</summary>
    internal static PartImage Flatten(PartImage image)
    {
        var flat = new byte[image.Width * image.Height * 4];
        for (int i = 0; i < flat.Length; i += 4)
        {
            int a = image.Pixels[i + 3];
            for (int k = 0; k < 3; k++) flat[i + k] = (byte)((image.Pixels[i + k] * a + 255 * (255 - a)) / 255);
            flat[i + 3] = 255;
        }
        return image with { Pixels = flat };
    }
}
