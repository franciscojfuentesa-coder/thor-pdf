using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ThorPdf.Core.Conversion;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App.Engine;

/// <summary>Las páginas de un documento abierto, para convertirlas. Todo lo que interpreta el PDF ocurre en su motor aislado.</summary>
internal sealed class ClientPages(RenderClient client, int count) : IPageSource
{
    private static readonly Lazy<HashSet<string>> Installed = new(() =>
        new HashSet<string>(Fonts.SystemFontFamilies.SelectMany(f => f.FamilyNames.Values.Append(f.Source)), StringComparer.OrdinalIgnoreCase));

    public int PageCount => count;

    // Cancelar espera a que el motor termine la página en curso: cortar un pedido a medias lo detiene, y es el motor del documento abierto.
    public Task<PageContent> ReadAsync(int page, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return client.GetPageContentAsync(page, CancellationToken.None);
    }

    public async Task<PartImage> DrawAsync(RenderPartRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var bitmap = await client.RenderPartAsync(request, CancellationToken.None).ConfigureAwait(false);
        int size = bitmap.Width * bitmap.Height * 4;
        return new PartImage(bitmap.Offset == 0 && bitmap.Pixels.Length == size ? bitmap.Pixels : bitmap.Pixels.AsSpan(bitmap.Offset, size).ToArray(), bitmap.Width, bitmap.Height);
    }

    public byte[]? Jpeg(PartImage image, int quality)
    {
        var source = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgr32, null, image.Pixels, image.Width * 4);
        var encoder = new JpegBitmapEncoder { QualityLevel = quality };
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    public bool HasFont(string family) => Installed.Value.Contains(family);
}
