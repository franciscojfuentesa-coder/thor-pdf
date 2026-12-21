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

    private static long AfterCollect(GCCollectionMode mode)
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, mode, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        using var p = Process.GetCurrentProcess();
        return p.PrivateMemorySize64;
    }

    /// <summary>La reserva de búferes de página vuelve a Windows al soltarla (como al cerrar el último documento).</summary>
    [Fact]
    public void PayloadPool_Clear_ReturnsMemory()
    {
        ThorPdf.Core.Ipc.PayloadPool.Clear();
        long before = Private();
        // Páginas de distintos tamaños (zoom distintos), como tras leer varios documentos.
        foreach (int mb in new[] { 9, 12, 15, 18, 21, 24 })
        {
            var a = ThorPdf.Core.Ipc.PayloadPool.Rent(mb << 20);
            var b = ThorPdf.Core.Ipc.PayloadPool.Rent(mb << 20);
            Array.Fill(a, (byte)1);
            Array.Fill(b, (byte)1);
            ThorPdf.Core.Ipc.PayloadPool.Return(a);
            ThorPdf.Core.Ipc.PayloadPool.Return(b);
        }
        long pooled = ThorPdf.Core.Ipc.PayloadPool.PooledBytes;
        long full = AfterCollect(GCCollectionMode.Aggressive);
        ThorPdf.Core.Ipc.PayloadPool.Clear();
        long optimized = AfterCollect(GCCollectionMode.Optimized);
        long cleared = AfterCollect(GCCollectionMode.Aggressive);
        Report($"Reserva de búferes: {pooled >> 20} MB guardados → privada antes {before >> 20} / con reserva {full >> 20} / " +
               $"soltada, recolección normal {optimized >> 20} / soltada, recolección agresiva {cleared >> 20} MB");
        Assert.True(full - cleared > pooled / 2, "La memoria de la reserva no volvió a Windows.");
    }
}
