using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using ThorPdf.App.Engine;
using ThorPdf.Core.Ipc;
using Xunit;
using Xunit.Abstractions;

namespace ThorPdf.App.Tests;

/// <summary>
/// Compara cómo se informa al recolector la memoria de las imágenes de página (que vive fuera del montón de .NET):
/// por imagen (actual), sin informar, o por presupuesto. Simula una lectura: 600 páginas de 1600×2260 que se crean
/// y se descartan, conservando vivas las últimas 12 (como la caché). Mide recolecciones completas, pausas, memoria
/// privada máxima y final.
/// </summary>
[Collection("Memoria")]
public sealed class GcPressureTests(ITestOutputHelper helper)
{
    private void Report(string line)
    {
        helper.WriteLine(line);
        Console.WriteLine("[MEMORIA] " + line);
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is { Length: > 0 } workspace)
        {
            string dir = Path.Combine(workspace, "artifacts", "mediciones");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "recolecciones.txt"), line + Environment.NewLine);
        }
    }

    private static long PrivateNow()
    {
        using var p = Process.GetCurrentProcess();
        return p.PrivateMemorySize64;
    }

    private static (int gen2, double pauseMs, long peak, long end, double ms) Run(BitmapFactory.PressureMode mode, long budget, int pages)
    {
        const int w = 1600, h = 2260, keep = 12;
        BitmapFactory.Pressure = mode;
        BitmapFactory.BudgetBytes = budget;
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        int gen2 = GC.CollectionCount(2);
        var pause = GC.GetTotalPauseDuration();
        long peak = PrivateNow();
        var alive = new Queue<BitmapSource>();
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < pages; i++)
        {
            byte[] pixels = PayloadPool.Rent(w * h * 4);
            pixels[i % pixels.Length] = (byte)i;
            alive.Enqueue(BitmapFactory.Create(new PageBitmap(w, h, pixels), 96, 96));
            if (alive.Count > keep) alive.Dequeue();
            // un poco de trabajo administrado normal de la ventana entre páginas
            var garbage = new List<string>(200);
            for (int k = 0; k < 200; k++) garbage.Add(k.ToString());
            if (i % 10 == 9) peak = Math.Max(peak, PrivateNow());
        }
        double ms = timer.Elapsed.TotalMilliseconds;
        int collections = GC.CollectionCount(2) - gen2;
        double pauseMs = (GC.GetTotalPauseDuration() - pause).TotalMilliseconds;
        alive.Clear();
        PayloadPool.Clear();
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        return (collections, pauseMs, peak, PrivateNow(), ms);
    }

    [Fact]
    public void PressureModes_Comparison()
    {
        try
        {
            Run(BitmapFactory.PressureMode.PerImage, 0, 40); // calentamiento
            foreach (var (mode, budget) in new[]
            {
                (BitmapFactory.PressureMode.PerImage, 0L),
                (BitmapFactory.PressureMode.None, 0L),
                (BitmapFactory.PressureMode.Budgeted, 128L << 20),
                (BitmapFactory.PressureMode.Budgeted, 256L << 20),
                (BitmapFactory.PressureMode.PerImage, 0L), // repetida: para ver el ruido
            })
            {
                var r = Run(mode, budget, 600);
                string name = mode == BitmapFactory.PressureMode.Budgeted ? $"Presupuesto {budget >> 20} MB" : mode.ToString();
                Report($"Imágenes {name,-18}: gen2 {r.gen2,4}, pausas {r.pauseMs,6:0} ms, tiempo {r.ms,6:0} ms, " +
                       $"privada máx {r.peak >> 20} MB, final {r.end >> 20} MB");
            }
        }
        finally
        {
            BitmapFactory.Pressure = BitmapFactory.PressureMode.PerImage;
        }
    }
}

[CollectionDefinition("Memoria", DisableParallelization = true)]
public sealed class MemoryCollection;
