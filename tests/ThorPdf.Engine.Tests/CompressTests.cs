using System.Text;
using System.Text.RegularExpressions;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>Compresión: se achican las fotos, y solo ellas. El texto, los dibujos y las transparencias quedan como estaban.</summary>
public class CompressTests
{
    private static readonly CompressRequest High = new(200, 85), Balanced = new(150, 75), Maximum = new(100, 60);

    /// <summary>Algo parecido a una foto: manchas suaves con un poco de grano, que un JPEG no puede guardar en nada.</summary>
    private static byte[] Photo(int w, int h, int seed)
    {
        var random = new Random(seed);
        var rgb = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                double v = 128 + 50 * Math.Sin((x + seed * 40) / 37.0) + 40 * Math.Cos(y / 53.0) + random.Next(-14, 15);
                int o = (y * w + x) * 3;
                rgb[o] = (byte)Math.Clamp(v, 0, 255);
                rgb[o + 1] = (byte)Math.Clamp(v * 0.8 + 20, 0, 255);
                rgb[o + 2] = (byte)Math.Clamp(255 - v, 0, 255);
            }
        }
        return rgb;
    }

    private const string Drawing = "0 0.4 0.2 rg 60 60 120 40 re f 1 0 0 RG 3 w 60 120 m 300 180 l S\n";

    /// <summary>Páginas con una foto a la resolución pedida (en 480 × 360 puntos), un título y un dibujo.</summary>
    private static byte[] Document(int pages = 1, int width = 2000, bool jpeg = true, string extra = "", byte[]? mask = null, int jpegQuality = 92)
    {
        int height = width * 3 / 4;
        var objects = new List<byte[]>
        {
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(i => $"{4 + i * 3} 0 R"))}] >>"),
            MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
        };
        int maskAt = 4 + pages * 3;
        if (mask is not null) extra += $" /SMask {maskAt} 0 R";
        for (int i = 0; i < pages; i++)
        {
            int at = 4 + i * 3;
            byte[] pixels = Photo(width, height, i + 1);
            objects.Add(MiniPdf.Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents {at + 1} 0 R /Resources << /Font << /F 3 0 R >> /XObject << /I {at + 2} 0 R >> >> >>"));
            objects.Add(MiniPdf.Stream("", $"{Drawing}BT /F 24 Tf 60 720 Td (Informe ficticio {i + 1}) Tj ET\nq 480 0 0 360 60 300 cm /I Do Q\n"));
            string common = $"/Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceRGB /BitsPerComponent 8{extra}";
            objects.Add(jpeg
                ? MiniPdf.Stream(common + " /Filter /DCTDecode", JpegEncoder.Encode(pixels, width, height, 3, jpegQuality))
                : MiniPdf.Stream(common + " /Filter /FlateDecode", MiniPdf.Flate(pixels)));
        }
        if (mask is not null)
        {
            objects.Add(MiniPdf.Stream($"/Type /XObject /Subtype /Image /Width {mask.Length} /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode", MiniPdf.Flate(mask)));
        }
        return MiniPdf.Build(objects);
    }

    private static PdfEngine Open(byte[] pdf)
    {
        var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, null));
        return engine;
    }

    private static (CompressResult Result, byte[] Pdf) Compress(byte[] pdf, CompressRequest request)
    {
        using var engine = Open(pdf);
        var result = engine.Compress(request);
        return (result, result.Pdf);
    }

    /// <summary>Lo más que cambia la página, en promedio, en alguna zona de 16 × 16.</summary>
    private static double Difference(byte[] before, byte[] after, int page = 0)
    {
        const int W = 600, H = 800, T = 16;
        byte[] a, b;
        using (var engine = Open(before)) a = engine.RenderToPayload(new RenderPageRequest(page, W, H, 0));
        using (var engine = Open(after)) b = engine.RenderToPayload(new RenderPageRequest(page, W, H, 0));
        double worst = 0;
        for (int ty = 0; ty < H; ty += T)
        {
            for (int tx = 0; tx < W; tx += T)
            {
                long sum = 0, n = 0;
                for (int y = ty; y < Math.Min(H, ty + T); y++)
                {
                    for (int x = tx; x < Math.Min(W, tx + T); x++)
                    {
                        int i = MessageCodec.PageBitmapHeaderSize + (y * W + x) * 4;
                        for (int c = 0; c < 3; c++, n++) sum += Math.Abs(a[i + c] - b[i + c]);
                    }
                }
                worst = Math.Max(worst, (double)sum / n);
            }
        }
        return worst;
    }

    [Fact]
    public void ThreeProfiles_GoFromLargestToSmallest_AndKeepTextAndDrawings()
    {
        byte[] original = Document(pages: 2);
        var sizes = new List<int> { original.Length };
        foreach (var profile in new[] { High, Balanced, Maximum })
        {
            var (result, pdf) = Compress(original, profile);
            Assert.Equal((2, 0), (result.ImagesRecompressed, result.PagesReverted));
            Assert.True(pdf.Length < sizes[^1] * 0.9, $"{profile}: {pdf.Length} no baja de {sizes[^1]}");
            sizes.Add(pdf.Length);
            Assert.InRange(Difference(original, pdf), 0, 12);
            string inside = Encoding.Latin1.GetString(QpdfDump.Uncompressed(pdf, strict: true));
            Assert.Equal(2, Regex.Count(inside, @"\b300 180 l\b")); // el dibujo sigue siendo un dibujo
            Assert.Equal(2, Regex.Count(inside, "/Subtype /Image")); // y no hay páginas convertidas en fotos
            using var engine = Open(pdf);
            Assert.Contains("Informe ficticio 2", engine.ExtractText(new ExtractTextRequest(1)).Text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(255, 60)]
    [InlineData(200, 200)]
    [InlineData(230, 230)]
    public void AnImageWithATransparentMask_KeepsIt(int left, int right)
    {
        byte[] original = Document(jpeg: false, mask: [(byte)left, (byte)right]);
        var (_, pdf) = Compress(original, Maximum);
        Assert.InRange(Difference(original, pdf), 0, 12);
    }

    [Theory]
    [InlineData(" /Decode [1 0 1 0 1 0]")]
    [InlineData(" /Mask [100 160 90 150 90 160]")]
    public void ImagesWithUnusualColors_LookTheSame(string extra)
    {
        foreach (bool jpeg in new[] { true, false })
        {
            byte[] original = Document(jpeg: jpeg, extra: extra);
            var (_, pdf) = Compress(original, Balanced);
            Assert.InRange(Difference(original, pdf), 0, 12);
        }
    }

    [Fact]
    public void AMostlyTextDocument_IsNotTouched()
    {
        byte[] original = Document(width: 80, jpegQuality: 60);
        var (result, _) = Compress(original, Maximum);
        Assert.Equal(0, result.ImagesRecompressed);
    }

    /// <summary>
    /// Una imagen transparente y una foto grande en la misma página: la primera se queda como está y la segunda se comprime igual.
    /// </summary>
    [Fact]
    public void AMaskedImage_DoesNotStopTheOthers()
    {
        byte[] plain = Document(width: 1200, jpeg: false), masked = Document(width: 1200, jpeg: false, mask: [230, 230]);
        Assert.Equal((1, 0, 0), Counts(plain));
        Assert.Equal((0, 0, -1), Counts(masked)); // ni siquiera se intenta: no hay página que devolver

        static (int, int, int) Counts(byte[] pdf)
        {
            var (result, _) = Compress(pdf, Balanced);
            return (result.ImagesRecompressed, result.PagesReverted, result.Page);
        }
    }

    [Fact]
    public void AReasonableJpeg_IsCompressedAgain_OnlyIfAsked()
    {
        byte[] original = Document(width: 800); // 120 ppp
        Assert.Equal(0, Compress(original, new CompressRequest(150, 40)).Result.ImagesRecompressed);
        var (result, pdf) = Compress(original, new CompressRequest(150, 40, Again: true));
        Assert.Equal(1, result.ImagesRecompressed);
        Assert.True(pdf.Length < original.Length * 0.6);
        Assert.InRange(Difference(original, pdf), 0, 12);
    }

    [Theory]
    [InlineData(200, 85)]
    [InlineData(100, 60)]
    [InlineData(72, 25)]
    [InlineData(600, 95)]
    public void TheEstimate_IsCloseToTheResult_AndChangesNothing(int dpi, int quality)
    {
        var request = new CompressRequest(dpi, quality, Again: true);
        byte[] original = Document(pages: 7, width: 1000);
        using var engine = Open(original);
        var estimate = engine.EstimateCompression(request);
        var result = engine.Compress(request);
        Assert.Equal(result.ImagesRecompressed, estimate.Images);
        Assert.InRange(original.Length - estimate.Saved, result.Pdf.Length * 0.85, result.Pdf.Length * 1.15);
        Assert.Equal(estimate, engine.EstimateCompression(request));
    }

    [Fact]
    public async Task EighteenMegabytes_FitInFive_KeepingTheText()
    {
        byte[] original = Document(pages: 9, width: 2400, jpegQuality: 95);
        Assert.InRange(original.Length, 15 << 20, 30 << 20);
        CompressOutcome<CompressResult> found, impossible;
        using (var engine = Open(original)) // uno a la vez: cerrar un motor apaga PDFium para todo el proceso
        {
            found = await CompressPlan.FitAsync(5 << 20, CompressPlan.Steps.Length - 1, request => Task.FromResult(engine.Compress(request)), r => r.Pdf.Length);
            impossible = await CompressPlan.FitAsync(50_000, 2, request => Task.FromResult(engine.Compress(request)), r => r.Pdf.Length);
        }
        Assert.False(impossible.Fits);
        Assert.Equal(120, impossible.Used.MaxDpi); // hasta donde se permitió bajar
        Assert.True(found.Fits);
        Assert.InRange(found.Best.Pdf.Length, 1, 5 << 20);
        using (var compressed = Open(found.Best.Pdf))
        {
            for (int i = 0; i < 9; i++) Assert.Contains($"Informe ficticio {i + 1}", compressed.ExtractText(new ExtractTextRequest(i)).Text, StringComparison.Ordinal);
        }
        Assert.InRange(Difference(original, found.Best.Pdf, 8), 0, 12);
    }
}
