using System.Diagnostics;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using ThorPdf.Worker;
using Xunit;
using Xunit.Abstractions;

namespace ThorPdf.Engine.Tests;

/// <summary>
/// Medición del motor con un documento de 2.000 páginas leído del disco: memoria privada al abrir, al recorrer todas
/// las páginas y al cerrar (para detectar crecimiento progresivo o fugas). Los números quedan en la salida de la
/// prueba (registro de la compilación) para comparar entre versiones.
/// </summary>
[CollectionDefinition("Memoria", DisableParallelization = true)]
public sealed class MemoryCollection;

/// <summary>Se ejecuta sola (sin otras pruebas en paralelo) para que la memoria medida sea solo la suya.</summary>
[Collection("Memoria")]
public class MemoryTests(ITestOutputHelper helper)
{
    private void Report(string line)
    {
        helper.WriteLine(line);
        Console.WriteLine("[MEMORIA] " + line); // también en el registro de la compilación
        // En la compilación de GitHub queda además en el artefacto «mediciones».
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is { Length: > 0 } workspace)
        {
            string dir = Path.Combine(workspace, "artifacts", "mediciones");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "memoria-motor.txt"), line + Environment.NewLine);
        }
    }

    private static long Private()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var p = Process.GetCurrentProcess();
        return p.PrivateMemorySize64;
    }

    [Fact]
    public void TwoThousandPages_FromDisk_DoesNotGrowWhileBrowsing()
    {
        string path = Path.Combine(Path.GetTempPath(), $"thor-2000-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, TestDocument.Build(2000));
        try
        {
            long start = Private(), opened, half, all, closed;
            var timer = Stopwatch.StartNew();
            using (var engine = new PdfEngine())
            {
                var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                long length = RandomAccess.GetLength(handle);
                long raw = handle.DangerousGetHandle().ToInt64();
                handle.SetHandleAsInvalid();
                Assert.Equal(2000, engine.OpenFile(new OpenFileHandleRequest(raw, length, null)).PageCount);
                long openMs = timer.ElapsedMilliseconds;
                opened = Private();

                var renderTimes = new List<double>();
                for (int i = 0; i < 2000; i++)
                {
                    var t = Stopwatch.StartNew();
                    _ = engine.RenderToPayload(new RenderPageRequest(i, 620, 877, 0));
                    renderTimes.Add(t.Elapsed.TotalMilliseconds);
                    if (i == 999) half = Private();
                }
                half = Private();
                all = Private();
                renderTimes.Sort();
                Report($"2.000 páginas: apertura {openMs} ms; dibujo mediana {renderTimes[1000]:0.0} ms, p95 {renderTimes[1900]:0.0} ms, máx {renderTimes[^1]:0.0} ms");
                Report($"Privada (MB): inicio {start >> 20}, abierto {opened >> 20}, tras 1.000 páginas {half >> 20}, tras 2.000 {all >> 20}");
                // Recorrer la segunda mitad no debe seguir sumando memoria como la primera (crecimiento progresivo).
                Assert.True(all - opened < 300L << 20, $"El motor creció {(all - opened) >> 20} MB al recorrer 2.000 páginas.");
            }
            closed = Private();
            Report($"Privada tras cerrar: {closed >> 20} MB");
            Assert.True(closed - start < 120L << 20, $"Quedaron {(closed - start) >> 20} MB sin liberar al cerrar.");
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>PDF con una imagen JPEG grande por página (como un libro ilustrado), para medir el dibujo de imágenes.</summary>
    private static byte[] IllustratedPdf(int pages, int imageW, int imageH)
    {
        var rng = new Random(7);
        var objects = new List<byte[]>();
        var kids = new System.Text.StringBuilder();
        for (int i = 0; i < pages; i++) kids.Append($"{3 + i * 3} 0 R ");
        objects.Add(System.Text.Encoding.Latin1.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"));
        objects.Add(System.Text.Encoding.Latin1.GetBytes($"<< /Type /Pages /Kids [{kids}] /Count {pages} >>"));
        for (int i = 0; i < pages; i++)
        {
            byte[] pixels = new byte[imageW * imageH * 3];
            for (int y = 0; y < imageH; y++)
            {
                for (int x = 0; x < imageW; x++)
                {
                    int o = (y * imageW + x) * 3;
                    int n = rng.Next(24);
                    pixels[o] = (byte)((x * 255 / imageW + n + i * 17) & 0xFF);
                    pixels[o + 1] = (byte)((y * 255 / imageH + n) & 0xFF);
                    pixels[o + 2] = (byte)(((x + y) * 128 / (imageW + imageH) + n * 2) & 0xFF);
                }
            }
            byte[] jpeg = ThorPdf.Core.Imaging.JpegEncoder.Encode(pixels, imageW, imageH, 3, 85);
            int page = 3 + i * 3;
            string content = "q 595 0 0 842 0 0 cm /Im0 Do Q";
            objects.Add(System.Text.Encoding.Latin1.GetBytes(
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Im0 {page + 2} 0 R >> >> /Contents {page + 1} 0 R >>"));
            objects.Add(System.Text.Encoding.Latin1.GetBytes($"<< /Length {content.Length} >>\nstream\n{content}\nendstream"));
            objects.Add([.. System.Text.Encoding.Latin1.GetBytes($"<< /Type /XObject /Subtype /Image /Width {imageW} /Height {imageH} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n"),
                .. jpeg, .. System.Text.Encoding.Latin1.GetBytes("\nendstream")]);
        }
        using var ms = new MemoryStream();
        void W(string t) { var b = System.Text.Encoding.Latin1.GetBytes(t); ms.Write(b); }
        W("%PDF-1.7\n");
        var offsets = new long[objects.Count];
        for (int i = 0; i < objects.Count; i++)
        {
            offsets[i] = ms.Position;
            W($"{i + 1} 0 obj\n");
            ms.Write(objects[i]);
            W("\nendobj\n");
        }
        long xref = ms.Position;
        W($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (long o in offsets) W($"{o:D10} 00000 n \n");
        W($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    /// <summary>
    /// Evaluación de FPDF_RENDER_LIMITEDIMAGECACHE: mismo documento ilustrado, recorrido dos veces (la segunda, como
    /// al volver a páginas ya vistas), sin y con la opción. Compara memoria, tiempo y que los píxeles sean idénticos.
    /// </summary>
    [Fact]
    public void LimitedImageCache_Evaluation()
    {
        const int pages = 30;
        string path = Path.Combine(Path.GetTempPath(), $"thor-ilustrado-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, IllustratedPdf(pages, 1600, 2260));
        Report($"Documento ilustrado: {pages} páginas, {new FileInfo(path).Length >> 20} MB");
        try
        {
            var hashes = new Dictionary<int, string>[2];
            foreach (int variant in new[] { 0, 1 })
            {
                PdfEngine.ExtraRenderFlags = variant == 1 ? 0x200 : 0; // FPDF_RENDER_LIMITEDIMAGECACHE
                hashes[variant] = [];
                long start = Private(), peak = start;
                var times = new List<double>();
                using (var engine = new PdfEngine())
                {
                    var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    long length = RandomAccess.GetLength(handle);
                    long raw = handle.DangerousGetHandle().ToInt64();
                    handle.SetHandleAsInvalid();
                    engine.OpenFile(new OpenFileHandleRequest(raw, length, null));
                    for (int round = 0; round < 2; round++)
                    {
                        for (int i = 0; i < pages; i++)
                        {
                            var t = Stopwatch.StartNew();
                            byte[] payload = engine.RenderToPayload(new RenderPageRequest(i, 1240, 1754, 0));
                            times.Add(t.Elapsed.TotalMilliseconds);
                            if (round == 0) hashes[variant][i] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));
                            if (i % 5 == 4) peak = Math.Max(peak, Private());
                        }
                    }
                    long after = Private();
                    times.Sort();
                    Report($"{(variant == 1 ? "CON LIMITEDIMAGECACHE" : "Sin la opción        ")}: dibujo mediana {times[times.Count / 2]:0} ms, " +
                           $"p95 {times[(int)(times.Count * 0.95)]:0} ms; privada inicio {start >> 20} MB, pico {peak >> 20} MB, final {after >> 20} MB " +
                           $"(+{(after - start) >> 20} MB)");
                }
            }
            int same = hashes[0].Count(kv => hashes[1][kv.Key] == kv.Value);
            Report($"Páginas idénticas píxel a píxel entre ambas: {same} de {pages}");
            Assert.Equal(pages, same);
        }
        finally
        {
            PdfEngine.ExtraRenderFlags = 0;
            File.Delete(path);
        }
    }
}
