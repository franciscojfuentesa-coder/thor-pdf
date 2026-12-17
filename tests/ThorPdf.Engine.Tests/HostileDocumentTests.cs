using System.Text;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>
/// Documentos dañados y maliciosos: el motor debe abrirlos o rechazarlos con un error propio, sin colgarse ni caer.
/// En la app, además, cada uno corre en el motor aislado con límite de memoria y tiempos.
/// </summary>
public class HostileDocumentTests
{
    private static byte[] B(string s) => Encoding.Latin1.GetBytes(s);

    public static TheoryData<string, byte[]> Hostile()
    {
        var data = new TheoryData<string, byte[]>();
        byte[] valid = MiniPdf.SecretDocument();
        var random = new byte[64 * 1024];
        new Random(1234).NextBytes(random);

        data.Add("vacío", []);
        data.Add("bytes al azar", random);
        data.Add("cabecera PDF y basura", [.. B("%PDF-1.7\n"), .. random]);
        data.Add("truncado a la mitad", valid[..(valid.Length / 2)]);
        string text = Encoding.Latin1.GetString(valid);
        int sx = text.LastIndexOf("startxref", StringComparison.Ordinal);
        data.Add("xref fuera del archivo", B(text[..sx] + "startxref\n999999999\n%%EOF\n"));

        data.Add("árbol de páginas cíclico", MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [2 0 R 3 0 R] /Count 2 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>"),
        ]));

        data.Add("longitud de flujo circular", MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R >>"),
            B("<< /Length 5 0 R >>\nstream\nBT ET\nendstream"),
            B("5 0 R"),
        ]));

        data.Add("anidamiento profundo", MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R >>"),
            MiniPdf.Stream("", new string('[', 200_000) + new string(']', 200_000)),
        ]));

        data.Add("imagen de 60000 × 60000 con 16 bytes", MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Im1 5 0 R >> >> /Contents 4 0 R >>"),
            MiniPdf.Stream("", "q 500 0 0 700 40 60 cm /Im1 Do Q"),
            MiniPdf.Stream("/Type /XObject /Subtype /Image /Width 60000 /Height 60000 /ColorSpace /DeviceRGB /BitsPerComponent 8", new byte[16]),
        ]));

        // Bomba de compresión: 48 MB de imagen que ocupan unos pocos KB.
        byte[] bomb = MiniPdf.Flate(new byte[4096 * 4096 * 3]);
        data.Add("bomba de compresión", MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Im1 5 0 R >> >> /Contents 4 0 R >>"),
            MiniPdf.Stream("", "q 500 0 0 700 40 60 cm /Im1 Do Q"),
            MiniPdf.Stream("/Type /XObject /Subtype /Image /Width 4096 /Height 4096 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode", bomb),
        ]));

        data.Add("página de mil millones de puntos", MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 1000000000 1000000000] >>"),
        ]));

        data.Add("números inválidos", MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count -5 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 -1e999 NaN] /Rotate 45 >>"),
        ]));

        data.Add("acción Launch y JavaScript al abrir", MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R /OpenAction << /S /Launch /F (C:\\\\Windows\\\\System32\\\\calc.exe) >> " +
                        "/Names << /JavaScript << /Names [(a) << /S /JavaScript /JS (app.launchURL\\(\"https://example.com\"\\)) >>] >> >> >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /AA << /O << /S /Launch /F (cmd.exe) >> >> >>"),
        ]));

        data.Add("formulario XFA", MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [] /XFA 4 0 R >> /NeedsRendering true >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>"),
            MiniPdf.Stream("", "<xdp:xdp xmlns:xdp='http://ns.adobe.com/xdp/'><script>app.alert(1)</script></xdp:xdp>"),
        ]));
        return data;
    }

    [Theory]
    [MemberData(nameof(Hostile))]
    public void HostileDocument_OpensOrFailsCleanly_WithinTimeLimit(string name, byte[] pdf)
    {
        var job = Task.Run(() =>
        {
            using var engine = new PdfEngine();
            try
            {
                var info = engine.Open(new OpenDocumentRequest(pdf, null));
                for (int i = 0; i < Math.Min(info.PageCount, 3); i++)
                {
                    engine.RenderToPayload(new RenderPageRequest(i, 300, 420, 0));
                    engine.ExtractText(new ExtractTextRequest(i));
                }
                engine.InspectHidden();
            }
            catch (EngineException)
            {
                // Rechazo limpio: es lo esperado para muchos de estos archivos.
            }
        });
        Assert.True(job.Wait(TimeSpan.FromSeconds(60)), $"«{name}»: el motor no terminó en 60 segundos.");
        if (job.IsFaulted) throw new Xunit.Sdk.XunitException($"«{name}»: error no controlado: {job.Exception!.InnerException}");
    }
}
