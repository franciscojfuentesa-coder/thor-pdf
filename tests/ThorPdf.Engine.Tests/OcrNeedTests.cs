using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>Qué páginas necesitan OCR y cuáles no, y que reconocer nunca deje el texto dos veces.</summary>
public class OcrNeedTests
{
    private static byte[] Scan()
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(ScanPdf.Document(null, ScanPdf.Text(ScanPdf.Lines)), null));
        var request = new RenderPageRequest(0, ScanPdf.Width, ScanPdf.Height, 0);
        return ScanPdf.Scan(MessageCodec.DecodePageBitmap(engine.RenderToPayload(request), request));
    }

    private static readonly byte[] Picture;

    // Aquí y no en la declaración: así se dibuja antes de que una prueba abra su motor, porque PDFium no admite dos a la vez en un proceso.
    static OcrNeedTests() => Picture = Scan();

    private const string Header = "BT /F1 9 Tf 72 815 Td (Municipalidad imaginaria - Expediente 2026/00431 - Copia fiel del original ficticio) Tj ET\n";

    private static PdfEngine.OcrNeed Need(string content)
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(ScanPdf.Document(Picture, content), null));
        return engine.CheckOcr(0).Need;
    }

    [Fact]
    public void DigitalPages_AreLeftAlone()
    {
        Assert.Equal(PdfEngine.OcrNeed.HasText, Need(ScanPdf.Text(ScanPdf.Lines)));
        Assert.Equal(PdfEngine.OcrNeed.HasText, Need("q 300 0 0 200 100 100 cm /Im1 Do Q\n" + ScanPdf.Text(ScanPdf.Lines))); // con una foto
        Assert.Equal(PdfEngine.OcrNeed.HasText, Need(ScanPdf.Picture + ScanPdf.Text([.. ScanPdf.Lines, .. ScanPdf.Lines]))); // con un fondo de hoja entera
        Assert.Equal(PdfEngine.OcrNeed.Nothing, Need(" "));
    }

    /// <summary>Un encabezado, un pie o un número de página digitales no hacen que un escaneo deje de serlo.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("BT /F1 10 Tf 290 20 Td (17) Tj ET")]
    [InlineData(Header)]
    [InlineData(Header + "BT /F1 9 Tf 72 20 Td (Documento de ejemplo, sin valor. Pagina 17 de 46) Tj ET")]
    public void AScan_IsStillAScan(string added) => Assert.Equal(PdfEngine.OcrNeed.Needed, Need(ScanPdf.Picture + added));

    /// <summary>La hoja escaneada en franjas, como hacen algunos equipos.</summary>
    [Fact]
    public void AScanInStrips_IsAScanToo() =>
        Assert.Equal(PdfEngine.OcrNeed.Needed, Need(string.Concat(Enumerable.Range(0, 8).Select(i => $"q 595 0 0 105.5 0 {105.25 * i:0.##} cm /Im1 Do Q\n".Replace(',', '.'))) + Header));

    [Fact]
    public void ARecognizedScan_IsNotReadAgain()
    {
        Assert.Equal(PdfEngine.OcrNeed.AlreadyRead, Need(ScanPdf.Picture + ScanPdf.Layer(ScanPdf.Lines)));
        Assert.Equal(PdfEngine.OcrNeed.AlreadyRead, Need(ScanPdf.Picture + ScanPdf.Layer("Portada") + Header)); // poco texto, pero ya reconocido
        Assert.Equal(PdfEngine.OcrNeed.HasText, Need(ScanPdf.Text([.. ScanPdf.Lines, .. ScanPdf.Lines]) + ScanPdf.Picture)); // el texto detrás de la imagen, otra forma de lo mismo
    }

    // ---------------------------------------------------------------- Con Tesseract, si está

    private static int Times(string text, string word) => text.Split(word).Length - 1;

    [Fact]
    public void Reading_NeverDuplicates()
    {
        using var engine = new PdfEngine();
        byte[] original = ScanPdf.Document(Picture, ScanPdf.Picture + Header, ScanPdf.Text(ScanPdf.Lines), ScanPdf.Picture + ScanPdf.Layer("capa anterior mala"), " ");
        engine.Open(new OpenDocumentRequest(original, null));
        if (!TesseractNative.IsAvailable) return; // en el CI lo prueba OcrWindowTests, con el motor aislado
        OcrPageResult Ocr(int page, bool skip) => engine.OcrPage(new OcrPageRequest(page, "spa+eng", skip));
        string Text(int page) => engine.ExtractText(new ExtractTextRequest(page)).Text;

        var first = Ocr(0, true);
        Assert.Equal(OcrOutcome.Read, first.Outcome);
        Assert.True(first.Words > 25 && first.Confidence > 70, first.ToString());
        Assert.Equal((1, 1), (Times(Text(0), "arrendataria"), Times(Text(0), "Expediente"))); // lo digital no se reconoció otra vez
        Assert.Equal(OcrOutcome.AlreadyRead, Ocr(0, true).Outcome);
        Assert.Equal(OcrOutcome.Read, Ocr(0, false).Outcome); // pedido a propósito: reemplaza lo anterior
        Assert.Equal((1, 1), (Times(Text(0), "arrendataria"), Times(Text(0), "Expediente")));

        Assert.Equal(OcrOutcome.HasText, Ocr(1, true).Outcome);
        Assert.Equal(OcrOutcome.HasText, Ocr(1, false).Outcome); // no hay ninguna imagen: nada que agregar
        Assert.Equal(1, Times(Text(1), "arrendataria"));

        Assert.Equal(OcrOutcome.AlreadyRead, Ocr(2, true).Outcome);
        Assert.Contains("anterior mala", Text(2), StringComparison.Ordinal);
        Assert.Equal(OcrOutcome.Read, Ocr(2, false).Outcome);
        Assert.DoesNotContain("anterior mala", Text(2), StringComparison.Ordinal);
        Assert.Equal(1, Times(Text(2), "arrendataria"));
        Assert.Equal(OcrOutcome.Nothing, Ocr(3, false).Outcome);

        byte[] saved = engine.SaveWithChanges();
        Assert.True(saved.Length < original.Length + 60_000, $"{original.Length} → {saved.Length}"); // la imagen no se guarda otra vez
    }
}
