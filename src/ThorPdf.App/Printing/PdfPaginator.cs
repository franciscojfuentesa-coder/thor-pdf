using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App.Printing;

/// <summary>
/// Imprime páginas rasterizadas por el motor aislado: la cola de impresión de Windows nunca recibe
/// el PDF original, solo imágenes. Cada página se ajusta al área imprimible conservando la proporción
/// y se gira 90° si su orientación no coincide con la del papel.
/// </summary>
public sealed class PdfPaginator : DocumentPaginator
{
    /// <summary>Resolución de impresión. 300 ppp es suficiente para texto nítido sin exceder los límites del motor.</summary>
    public const double PrintDpi = 300;

    private readonly RenderClient _client;
    private readonly IReadOnlyList<PageViewModel> _pages;
    private readonly IReadOnlyList<int> _indices;
    private readonly Action<int, int>? _progress;
    private Size _pageSize;

    public PdfPaginator(RenderClient client, IReadOnlyList<PageViewModel> pages, IReadOnlyList<int> indices, Size paperSize, Action<int, int>? progress)
    {
        _client = client;
        _pages = pages;
        _indices = indices;
        _pageSize = paperSize;
        _progress = progress;
    }

    public override bool IsPageCountValid => true;
    public override int PageCount => _indices.Count;
    public override Size PageSize { get => _pageSize; set => _pageSize = value; }
    public override IDocumentPaginatorSource? Source => null;

    public override DocumentPage GetPage(int pageNumber)
    {
        var page = _pages[_indices[pageNumber]];
        _progress?.Invoke(pageNumber + 1, _indices.Count);

        // Girar si la página es apaisada y el papel vertical, o al revés.
        bool pageLandscape = page.WidthPt > page.HeightPt;
        bool paperLandscape = _pageSize.Width > _pageSize.Height;
        int rotation = pageLandscape != paperLandscape ? 1 : 0;
        double wPt = rotation == 1 ? page.HeightPt : page.WidthPt;
        double hPt = rotation == 1 ? page.WidthPt : page.HeightPt;

        // Ajuste al papel (en DIP, 1/96") con un margen de 1/4".
        const double margin = 24;
        double availW = Math.Max(1, _pageSize.Width - 2 * margin);
        double availH = Math.Max(1, _pageSize.Height - 2 * margin);
        double scale = Math.Min(availW / (wPt * 96 / 72), availH / (hPt * 96 / 72));
        double drawW = wPt * 96 / 72 * scale;
        double drawH = hPt * 96 / 72 * scale;
        var target = new Rect((_pageSize.Width - drawW) / 2, (_pageSize.Height - drawH) / 2, drawW, drawH);

        // Píxeles a 300 ppp para el tamaño impreso, dentro de los límites del motor (se piden sin rotar).
        double pxW = (rotation == 1 ? drawH : drawW) / 96 * PrintDpi;
        double pxH = (rotation == 1 ? drawW : drawH) / 96 * PrintDpi;
        double limit = Math.Min(1.0, Math.Min(Limits.MaxBitmapDimension / Math.Max(pxW, pxH), Math.Sqrt(Limits.MaxBitmapPixels / (pxW * pxH))));
        int w = Math.Max(1, (int)(pxW * limit));
        int h = Math.Max(1, (int)(pxH * limit));

        // GetPage es síncrono por diseño de WPF. RenderClient usa ConfigureAwait(false), así que esperar aquí no bloquea al motor.
        var bitmap = _client.RenderAsync(new RenderPageRequest(page.Index, w, h, rotation), CancellationToken.None).GetAwaiter().GetResult();
        var source = BitmapSource.Create(bitmap.Width, bitmap.Height, PrintDpi, PrintDpi, PixelFormats.Bgr32, null, bitmap.Pixels, bitmap.Width * 4);
        source.Freeze();

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(source, target);
        }
        return new DocumentPage(visual, _pageSize, new Rect(_pageSize), target);
    }
}
