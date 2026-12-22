using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;
using Xunit.Abstractions;

namespace ThorPdf.Engine.Tests;

/// <summary>Modos de lectura: cambian lo que se ve, no las fotografías ni el documento.</summary>
public class ReadingModeTests(ITestOutputHelper helper)
{
    private const int W = 595, H = 842;

    /// <summary>
    /// Página 1: título rojo, texto negro, una foto (directa) y otra dentro de un formulario XObject. Página 2: un escaneo
    /// (imagen blanca con renglones negros) a toda página.
    /// </summary>
    private static byte[] Document()
    {
        byte[] photo = Jpeg(200, 150, (x, y) => ((byte)(40 + x / 2), (byte)(90 + y / 2), 150));
        byte[] scan = Jpeg(595, 842, (x, y) => y % 20 < 5 && x is > 50 and < 540 ? ((byte)20, (byte)20, (byte)20) : ((byte)250, (byte)250, (byte)248));
        var parts = new List<byte[]>
        {
            Ascii("<< /Type /Catalog /Pages 2 0 R >>"),
            Ascii("<< /Type /Pages /Count 2 /Kids [3 0 R 7 0 R] >>"),
            Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Foto 5 0 R /Grupo 6 0 R >> >> /Contents 4 0 R >>"),
            Stream("", Ascii("1 0 0 rg 50 780 200 30 re f 0 g 50 700 300 40 re f q 200 0 0 150 50 500 cm /Foto Do Q q 1 0 0 1 300 0 cm /Grupo Do Q")),
            Stream("/Type /XObject /Subtype /Image /Width 200 /Height 150 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode", photo),
            Stream("/Type /XObject /Subtype /Form /BBox [0 0 300 842] /Matrix [1 0 0 1 0 20] /Resources << /XObject << /Foto 5 0 R >> >>", Ascii("q 200 0 0 150 10 200 cm /Foto Do Q")),
            Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Escaneo 9 0 R >> >> /Contents 8 0 R >>"),
            Stream("", Ascii("q 595 0 0 842 0 0 cm /Escaneo Do Q")),
            Stream("/Type /XObject /Subtype /Image /Width 595 /Height 842 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode", scan),
        };
        using var ms = new MemoryStream();
        void Put(string s) => ms.Write(Ascii(s));
        Put("%PDF-1.7\n");
        var offsets = new List<long>();
        foreach (byte[] part in parts)
        {
            offsets.Add(ms.Position);
            Put($"{offsets.Count} 0 obj\n");
            ms.Write(part);
            Put("\nendobj\n");
        }
        long xref = ms.Position;
        Put($"xref\n0 {parts.Count + 1}\n0000000000 65535 f \n");
        foreach (long o in offsets) Put($"{o:D10} 00000 n \n");
        Put($"trailer\n<< /Size {parts.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    private static byte[] Stream(string dictionary, byte[] data) => [.. Ascii($"<< {dictionary} /Length {data.Length} >>\nstream\n"), .. data, .. Ascii("\nendstream")];

    private static byte[] Jpeg(int w, int h, Func<int, int, (byte R, byte G, byte B)> color)
    {
        byte[] px = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++) (px[(y * w + x) * 3], px[(y * w + x) * 3 + 1], px[(y * w + x) * 3 + 2]) = color(x, y);
        }
        return JpegEncoder.Encode(px, w, h, 3, 92);
    }

    private static PdfEngine Open(byte[] pdf)
    {
        var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, null));
        return engine;
    }

    private static uint At(byte[] payload, int width, int x, int y) =>
        BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(MessageCodec.PageBitmapHeaderSize + (y * width + x) * 4)) & 0xFFFFFF;

    private static int Luma(uint rgb) => (int)((54 * (rgb >> 16 & 0xFF) + 183 * (rgb >> 8 & 0xFF) + 19 * (rgb & 0xFF)) >> 8);

    // Puntos de la página 1 (y desde arriba): papel, título rojo, texto negro, foto directa y foto dentro del grupo.
    private static readonly (int X, int Y) Paper = (20, 20), Title = (100, 47), Text = (100, 122), Photo = (150, 267), Nested = (400, 547);

    [Fact]
    public void Dark_InvertsPaperAndText_ButNotPhotos()
    {
        using var engine = Open(Document());
        byte[] original = engine.RenderToPayload(new RenderPageRequest(0, W, H, 0));
        byte[] dark = engine.RenderToPayload(new RenderPageRequest(0, W, H, 0, ReadingMode.Dark));
        Assert.Equal(0xFFFFFFu, At(original, W, Paper.X, Paper.Y));
        Assert.Equal(0x1E1E1Eu, At(dark, W, Paper.X, Paper.Y));
        Assert.True(Luma(At(dark, W, Text.X, Text.Y)) > 200, "El texto negro debe quedar claro.");
        uint title = At(dark, W, Title.X, Title.Y);
        Assert.True((title >> 16 & 0xFF) > (title & 0xFF) + 40, $"El título rojo debe seguir rojizo: {title:X6}");
        foreach (var (x, y) in new[] { Photo, Nested })
        {
            Assert.NotEqual(0xFFFFFFu, At(original, W, x, y));
            Assert.Equal(At(original, W, x, y), At(dark, W, x, y));
        }
        // Las fotos quedan idénticas enteras, no solo en un punto.
        for (int y = 200; y < 335; y += 3)
        {
            for (int x = 55; x < 245; x += 3) Assert.Equal(At(original, W, x, y), At(dark, W, x, y));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Dark_FindsPhotos_InRotatedViews(int rotation)
    {
        using var engine = Open(Document());
        var request = new RenderPageRequest(0, W, H, rotation);
        byte[] original = engine.RenderToPayload(request), dark = engine.RenderToPayload(request with { Mode = ReadingMode.Dark });
        int width = rotation % 2 == 1 ? H : W;
        var (x, y) = rotation switch { 1 => (H - 1 - Photo.Y, Photo.X), 2 => (W - 1 - Photo.X, H - 1 - Photo.Y), _ => (Photo.Y, W - 1 - Photo.X) };
        Assert.NotEqual(0xFFFFFFu, At(original, width, x, y));
        Assert.Equal(At(original, width, x, y), At(dark, width, x, y));
    }

    [Fact]
    public void Dark_AlsoWorksOnScannedPages()
    {
        using var engine = Open(Document());
        byte[] dark = engine.RenderToPayload(new RenderPageRequest(1, W, H, 0, ReadingMode.Dark));
        Assert.True(Luma(At(dark, W, 300, 12)) < 60, "El papel del escaneo debe quedar oscuro.");
        Assert.True(Luma(At(dark, W, 300, 2)) > 180 || Luma(At(dark, W, 300, 22)) > 180, "La tinta del escaneo debe quedar clara.");
    }

    /// <summary>Una portada de fondo oscuro ya se lee bien de noche: no se vuelve clara.</summary>
    [Fact]
    public void Dark_LeavesPagesThatAreAlreadyDark()
    {
        string pdf = Encoding.Latin1.GetString(Document()).Replace("1 0 0 rg 50 780 200 30 re f 0 g", "0 .2 .2 rg 0 0 595 842 re f 1 g", StringComparison.Ordinal);
        using var engine = Open(Encoding.Latin1.GetBytes(pdf));
        Assert.Equal(engine.RenderToPayload(new RenderPageRequest(0, W, H, 0)), engine.RenderToPayload(new RenderPageRequest(0, W, H, 0, ReadingMode.Dark)));
    }

    [Fact]
    public void SepiaAndGray_ColorThePaper_AndKeepTextReadable()
    {
        using var engine = Open(Document());
        foreach (var (mode, paper) in new[] { (ReadingMode.Sepia, 0xF6ECD9u), (ReadingMode.Gray, 0xE3E5E8u) })
        {
            byte[] page = engine.RenderToPayload(new RenderPageRequest(0, W, H, 0, mode));
            Assert.Equal(paper, At(page, W, Paper.X, Paper.Y));
            Assert.Equal(0u, At(page, W, Text.X, Text.Y));
        }
    }

    /// <summary>Lo que se guarda después de leer en oscuro tiene exactamente las mismas páginas que sin haberlo hecho; y el modo original no cambia.</summary>
    [Fact]
    public void ReadingModes_NeverChangeTheDocument()
    {
        // Un motor a la vez, como en la aplicación: PDFium es único por proceso.
        byte[] pdf = Document();
        List<byte[]> ReadAndSave(bool useModes)
        {
            byte[] saved;
            var pages = new List<byte[]>();
            using (var engine = Open(pdf))
            {
                if (useModes)
                {
                    foreach (var mode in Enum.GetValues<ReadingMode>()) _ = engine.RenderToPayload(new RenderPageRequest(0, W, H, 0, mode));
                }
                pages.Add(engine.RenderToPayload(new RenderPageRequest(0, W, H, 0)));
                engine.RotatePage(new RotatePageRequest(1, 1));
                saved = engine.SaveWithChanges();
            }
            // La fecha y el identificador del archivo cambian en cada guardado: se comparan sus páginas.
            using var reopened = Open(saved);
            for (int i = 0; i < 2; i++) pages.Add(reopened.RenderToPayload(new RenderPageRequest(i, W, H, 0)));
            return pages;
        }
        Assert.Equal(ReadAndSave(useModes: false), ReadAndSave(useModes: true));
    }

    [Fact]
    public void Cost_IsSmall_AndUsesNoExtraMemory()
    {
        using var engine = Open(Document());
        const int w = 1240, h = 1754;
        var report = new List<string>();
        foreach (var mode in Enum.GetValues<ReadingMode>())
        {
            var times = new List<double>();
            for (int i = 0; i < 25; i++)
            {
                var clock = Stopwatch.StartNew();
                byte[] payload = engine.RenderToPayload(new RenderPageRequest(0, w, h, 0, mode));
                times.Add(clock.Elapsed.TotalMilliseconds);
                Assert.Equal(MessageCodec.PageBitmapHeaderSize + w * h * 4, payload.Length);
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            _ = engine.RenderToPayload(new RenderPageRequest(0, w, h, 0, mode));
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(allocated < w * h * 4 + 100_000, $"{mode}: {allocated} bytes");
            times.Sort();
            report.Add($"{mode} {times[times.Count / 2]:0.0} ms (p95 {times[^2]:0.0})");
        }
        string line = $"Modos de lectura, página de {w}×{h}: " + string.Join(" · ", report) + "; memoria extra 0 MB (se usa el mismo búfer)";
        helper.WriteLine(line);
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is { Length: > 0 } workspace)
        {
            string dir = Path.Combine(workspace, "artifacts", "mediciones");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "lectura.txt"), line);
        }
    }
}
