using System.Text;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>
/// Guardar no infla el archivo: PDFium volvía a escribir todas las imágenes del documento al editar el texto de una página.
/// </summary>
public class SaveSizeTests
{
    private const int Pages = 12, Image = 700 * 700 * 3;

    private static byte[] Illustrated(bool signed = false)
    {
        var random = new Random(5);
        int form = 3 + Pages * 3;
        var objects = new List<byte[]>
        {
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R" + (signed ? $" /AcroForm << /SigFlags 3 /Fields [{form} 0 R] >>" : "") + " >>"),
            MiniPdf.Obj($"<< /Type /Pages /Count {Pages} /Kids [{string.Join(' ', Enumerable.Range(0, Pages).Select(i => $"{3 + i * 3} 0 R"))}] >>"),
        };
        for (int i = 0; i < Pages; i++)
        {
            int n = 3 + i * 3;
            objects.Add(MiniPdf.Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Im1 {n + 2} 0 R >> /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> >> /Contents {n + 1} 0 R >>"));
            objects.Add(MiniPdf.Stream("", $"BT /F1 14 Tf 72 780 Td (Parrafo original de la pagina {i + 1}) Tj ET q 400 0 0 400 72 200 cm /Im1 Do Q"));
            byte[] pixels = new byte[Image];
            random.NextBytes(pixels);
            objects.Add(MiniPdf.Stream("/Type /XObject /Subtype /Image /Width 700 /Height 700 /ColorSpace /DeviceRGB /BitsPerComponent 8", pixels));
        }
        if (signed) objects.Add(MiniPdf.Obj("<< /FT /Sig /T (firma) /V << /Type /Sig /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached /ByteRange [0 10 20 10] /Contents <00> >> >>"));
        return MiniPdf.Build([.. objects]);
    }

    private static byte[] Picture(PdfEngine engine, int page) =>
        engine.RenderToPayload(new RenderPageRequest(page, 300, 420, 0)).AsSpan(0, MessageCodec.PageBitmapHeaderSize + 300 * 420 * 4).ToArray();

    private static (byte[] Saved, byte[] Native) Edit(byte[] pdf)
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, null));
        var block = engine.GetTextBlocks(3).Single(b => b.Text.Contains("original", StringComparison.Ordinal));
        engine.ReplaceTextBlock(new ReplaceTextRequest(3, block.Id, block.Text, "Parrafo corregido"));
        byte[] saved = engine.SaveWithChanges();
        using var native = engine.SaveNativeWithChanges();
        return (saved, native.Memory.ToArray());
    }

    [Fact]
    public void EditingOnePage_DoesNotWriteEveryImageAgain()
    {
        byte[] pdf = Illustrated();
        var (saved, native) = Edit(pdf);
        // Un motor a la vez: al cerrarse descarga PDFium (en THOR cada uno tiene su propio proceso).
        int[] others = [0, 7, Pages - 1];
        byte[][] pictures;
        using (var before = new PdfEngine())
        {
            before.Open(new OpenDocumentRequest(pdf, null));
            pictures = [.. others.Select(page => Picture(before, page))];
        }
        foreach (byte[] result in new[] { saved, native })
        {
            Assert.True(result.Length < pdf.Length * 1.05, $"De {pdf.Length / 1024} KB pasó a {result.Length / 1024} KB.");
            using var again = new PdfEngine();
            Assert.Equal(Pages, again.Open(new OpenDocumentRequest(result, null)).PageCount);
            Assert.Contains(again.GetTextBlocks(3), b => b.Text.Contains("corregido", StringComparison.Ordinal));
            Assert.Contains(again.GetTextBlocks(7), b => b.Text.Contains("original de la pagina 8", StringComparison.Ordinal));
            // Las demás páginas se ven igual que antes.
            for (int i = 0; i < others.Length; i++)
            {
                Assert.True(pictures[i].AsSpan().SequenceEqual(Picture(again, others[i])), $"Cambió la página {others[i] + 1}.");
            }
        }
    }

    /// <summary>Con firma digital se conserva el archivo original al principio, aunque ocupe más.</summary>
    [Fact]
    public void WithASignature_TheOriginalStaysIntact()
    {
        byte[] pdf = Illustrated(signed: true);
        using (var engine = new PdfEngine()) Assert.True(engine.Open(new OpenDocumentRequest(pdf, null)).IsSigned);
        var (saved, native) = Edit(pdf);
        Assert.True(saved.AsSpan().StartsWith(pdf));
        Assert.True(native.AsSpan().StartsWith(pdf));
    }
}
