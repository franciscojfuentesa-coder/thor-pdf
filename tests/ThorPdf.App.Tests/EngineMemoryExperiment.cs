using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Media.Imaging;
using ThorPdf.App;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using Xunit;
using Xunit.Abstractions;

namespace ThorPdf.App.Tests;

/// <summary>
/// Comparación de las reglas de memoria con motores reales (aislados, como en la aplicación) y un reloj simulado: la
/// memoria, los dibujos y los reinicios son de verdad; solo las esperas de quien lee son ficticias. Tarda varios minutos y
/// escribe cientos de MB: corre solo con THOR_EXPERIMENTOS=1.
/// </summary>
[Collection("Preferencias")]
public sealed class EngineMemoryExperiment(ITestOutputHelper helper)
{
    private delegate List<object> Policy(IReadOnlyList<EngineState> engines, int documents);

    private void Report(string line)
    {
        helper.WriteLine(line);
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is { Length: > 0 } workspace)
        {
            string dir = Path.Combine(workspace, "artifacts", "mediciones");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "experimentos.txt"), line + Environment.NewLine);
        }
    }

    /// <summary>La beta 7: 300 MB por motor (también el activo, en cada revisión) y reposo por tiempo; sin presupuesto global.</summary>
    private static List<object> Beta7(IReadOnlyList<EngineState> engines, int documents)
    {
        var idle = documents > 4 ? TimeSpan.FromSeconds(20) : TimeSpan.FromMinutes(3);
        return engines.Where(e => e.CanRest && (e.PrivateBytes > 300L << 20 || (!e.IsActive && e.Unused >= idle))).Select(e => e.Document).ToList();
    }

    private static Policy Beta8(int ramGb, long? limitMb = null) => (engines, documents) =>
        EngineMemoryPolicy.Plan(engines, (long)ramGb << 30, 50, documents, limitMb << 20);

    /// <summary>PDF ilustrado: una foto JPEG distinta de ~1 MB por página, como un libro escaneado o un catálogo.</summary>
    internal static void WriteIllustrated(string path, int pages, bool withText = false)
    {
        const int w = 1600, h = 2260;
        var rng = new Random(7);
        var photos = new byte[4][];
        for (int v = 0; v < photos.Length; v++)
        {
            byte[] px = new byte[w * h * 3];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int o = (y * w + x) * 3, n = rng.Next(24);
                    px[o] = (byte)(x * 230 / w + n);
                    px[o + 1] = (byte)(y * 230 / h + n);
                    px[o + 2] = (byte)((x + y + v * 700) % 230 + n);
                }
            }
            photos[v] = JpegEncoder.Encode(px, w, h, 3, 85);
        }
        using var file = File.Create(path);
        var offsets = new List<long>();
        void W(string s) => file.Write(Encoding.Latin1.GetBytes(s));
        void Obj(string s) { offsets.Add(file.Position); W($"{offsets.Count} 0 obj\n{s}\nendobj\n"); }
        W("%PDF-1.7\n");
        Obj("<< /Type /Catalog /Pages 2 0 R >>");
        Obj($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(i => $"{3 + i * 3} 0 R"))}] >>");
        for (int i = 0; i < pages; i++)
        {
            int n = 3 + i * 3;
            Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Im0 {n + 2} 0 R >> /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> >> /Contents {n + 1} 0 R >>");
            // Con texto: título, dos párrafos de relleno y la foto en la parte de abajo.
            string content = !withText ? "q 595 0 0 842 0 0 cm /Im0 Do Q" :
                $"BT 0.8 0.1 0.1 rg /F1 26 Tf 60 770 Td (Catalogo de ejemplo {i + 1}) Tj ET BT 0 g /F1 12 Tf 60 735 Td 16 TL " +
                string.Concat(Enumerable.Repeat("(Texto de relleno para ver como se lee una pagina en cada modo de lectura.) Tj T* ", 12)) +
                "ET q 475 0 0 300 60 200 cm /Im0 Do Q";
            Obj($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
            offsets.Add(file.Position);
            byte[] jpeg = photos[i % photos.Length];
            W($"{offsets.Count} 0 obj\n<< /Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n");
            file.Write(jpeg);
            W("\nendstream\nendobj\n");
        }
        long xref = file.Position;
        W($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (long o in offsets) W($"{o:D10} 00000 n \n");
        W($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }

    private sealed class Tab(DocumentViewModel doc)
    {
        public DocumentViewModel Doc { get; } = doc;
        public double UnusedSince, LastRender, LastWake = double.NegativeInfinity;
        public int Page;
    }

    private static async Task<Tab> OpenAsync(string path)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.None);
        var client = await RenderClient.StartAsync(probeDirectory: null, CancellationToken.None);
        var info = await client.OpenFileAsync(file.SafeFileHandle, file.Length, null, CancellationToken.None);
        var doc = new DocumentViewModel(path, file.Length);
        doc.Load(client, info);
        doc.KeepSource(file);
        return new Tab(doc);
    }

    private static (long Private, long Resident) Memory(DocumentViewModel doc)
    {
        if (doc.EngineProcessId is not { } pid) return (0, 0);
        using var p = Process.GetProcessById(pid);
        return (p.PrivateMemorySize64, p.WorkingSet64);
    }

    /// <summary>Lee: abre las pestañas, pasa páginas y va cambiando de una a otra, con una revisión cada 15 s simulados.</summary>
    private async Task ReadAsync(string label, string path, int tabs, int pagesPerVisit, int visits, double secondsPerPage, Policy policy)
    {
        var open = new List<Tab>();
        var times = new List<double>();
        var openTimes = new List<double>();
        var wakes = new List<double>();
        long peak = 0, peakResident = 0, atRest = 0;
        int restarts = 0, activeRestarts = 0;
        double now = 0, nextCheck = 15;
        Tab active = null!;

        async Task CheckAsync()
        {
            var states = open.Where(t => !t.Doc.IsHibernated).Select(t => new EngineState(t, Memory(t.Doc).Private, t == active, t.Doc.CanHibernate,
                TimeSpan.FromSeconds(t == active ? 0 : now - t.UnusedSince), TimeSpan.FromSeconds(now - t.LastRender),
                double.IsNegativeInfinity(t.LastWake) ? TimeSpan.MaxValue : TimeSpan.FromSeconds(now - t.LastWake))).ToList();
            foreach (Tab tab in policy(states, open.Count))
            {
                if (!await tab.Doc.HibernateAsync()) continue;
                if (tab != active) continue;
                activeRestarts++;
                await WakeAsync(tab);
            }
        }

        async Task WakeAsync(Tab tab)
        {
            var clock = Stopwatch.StartNew();
            Assert.True(await tab.Doc.WakeAsync(), tab.Doc.Error);
            wakes.Add(clock.Elapsed.TotalMilliseconds);
            tab.LastWake = now;
            restarts++;
        }

        try
        {
            for (int visit = 0; visit < visits; visit++)
            {
                for (int t = 0; t < tabs; t++)
                {
                    if (active is not null) active.UnusedSince = now;
                    if (open.Count <= t)
                    {
                        var clock = Stopwatch.StartNew();
                        open.Add(await OpenAsync(path));
                        openTimes.Add(clock.Elapsed.TotalMilliseconds);
                    }
                    active = open[t];
                    if (active.Doc.IsHibernated) await WakeAsync(active);
                    for (int i = 0; i < pagesPerVisit; i++)
                    {
                        var clock = Stopwatch.StartNew();
                        var bitmap = await active.Doc.Client!.RenderAsync(new RenderPageRequest(active.Page++ % active.Doc.PageCount, 1240, 1754, 0), CancellationToken.None);
                        times.Add(clock.Elapsed.TotalMilliseconds);
                        PayloadPool.Return(bitmap.Pixels);
                        active.LastRender = now;
                        now += secondsPerPage;
                        if (i % 5 == 4 || tabs > 1)
                        {
                            var m = open.Select(o => Memory(o.Doc)).ToList();
                            peak = Math.Max(peak, m.Sum(x => x.Private));
                            peakResident = Math.Max(peakResident, m.Sum(x => x.Resident));
                        }
                        while (now >= nextCheck)
                        {
                            nextCheck += 15;
                            await CheckAsync();
                        }
                    }
                }
            }
            for (int i = 0; i < 16; i++) // cuatro minutos sin tocar nada
            {
                now += 15;
                await CheckAsync();
            }
            atRest = open.Sum(o => Memory(o.Doc).Private);
        }
        finally
        {
            foreach (var t in open) await t.Doc.DisposeAsync();
        }
        times.Sort();
        wakes.Sort();
        openTimes.Sort();
        Report($"{label,-34} | pico {peak >> 20,5} / {peakResident >> 20,5} MB | reposo {atRest >> 20,4} MB | reinicios {restarts,3} (activa {activeRestarts,2}) | " +
               $"página {times[times.Count / 2],3:0} / {times[(int)(times.Count * 0.95)],3:0} ms | apertura {openTimes[openTimes.Count / 2],3:0} ms | " +
               $"reactivar {(wakes.Count == 0 ? 0 : wakes[wakes.Count / 2]),3:0} (máx {(wakes.Count == 0 ? 0 : wakes[^1]),3:0}) ms");
    }

    [Fact]
    public async Task Compare()
    {
        if (Environment.GetEnvironmentVariable("THOR_EXPERIMENTOS") != "1") return;
        string heavy = Path.Combine(Path.GetTempPath(), $"thor-ilustrado-{Guid.NewGuid():N}.pdf");
        string text = Path.Combine(Path.GetTempPath(), $"thor-2000-{Guid.NewGuid():N}.pdf");
        try
        {
            WriteIllustrated(heavy, 500);
            File.WriteAllBytes(text, TestDocument.Build(2000));
            Report($"Documentos: ilustrado {new FileInfo(heavy).Length >> 20} MB y 500 páginas; texto de 2.000 páginas. Pico = privada / residente de los motores; página = mediana / p95.");
            await ReadAsync("(calentamiento)", heavy, 1, 20, 1, 3, Beta7);

            Report("— Búfer del motor (500 páginas seguidas, sin reiniciar) —");
            foreach (string[] args in new string[][] { ["--sin-reuso"], [], ["--sin-reuso"], [] })
            {
                RenderClient.ExperimentArgs = args;
                await ReadAsync(args.Length > 0 ? "Sin reutilizar (beta 7)" : "Reutilizando", heavy, 1, 500, 1, 3, (_, _) => []);
            }
            foreach (string[] args in new string[][] { ["--sin-reuso"], [] })
            {
                RenderClient.ExperimentArgs = args;
                await ReadAsync(args.Length > 0 ? "Texto, sin reutilizar" : "Texto, reutilizando", text, 1, 600, 1, 3, (_, _) => []);
            }

            RenderClient.ExperimentArgs = ["--sin-reuso"];
            Report("— Umbral por motor (un documento ilustrado, 500 páginas) —");
            await ReadAsync("Beta 7 (300, cada revisión)", heavy, 1, 500, 1, 3, Beta7);
            foreach (long limit in new long[] { 150, 200, 250, 300 }) await ReadAsync($"Umbral {limit} MB", heavy, 1, 500, 1, 6, Beta8(32, limit));
            Report("— Umbral por motor (cinco documentos, alternando) —");
            foreach (long limit in new long[] { 150, 200, 250, 300 }) await ReadAsync($"5 PDF, umbral {limit} MB", heavy, 5, 20, 3, 2, Beta8(32, limit));

            Report("— Presupuesto global (documentos ilustrados, 3 vueltas de 20 páginas por pestaña) —");
            foreach (int tabs in new[] { 1, 2, 5, 10 })
            {
                await ReadAsync($"{tabs} PDF, beta 7", heavy, tabs, 20, 3, 2, Beta7);
                foreach (int ram in new[] { 4, 8, 16, 32 }) await ReadAsync($"{tabs} PDF, presupuesto {ram} GB", heavy, tabs, 20, 3, 2, Beta8(ram, 300));
            }
            Report("— Alternar rápido entre pestañas (3 páginas cada vez) —");
            foreach (int tabs in new[] { 2, 5 })
            {
                await ReadAsync($"{tabs} PDF alternando, beta 7", heavy, tabs, 3, 12, 2, Beta7);
                await ReadAsync($"{tabs} PDF alternando, 8 GB", heavy, tabs, 3, 12, 2, Beta8(8, 300));
            }
            Report("— Documentos de texto de 2.000 páginas —");
            await ReadAsync("10 PDF de texto, beta 7", text, 10, 20, 2, 2, Beta7);
            await ReadAsync("10 PDF de texto, 8 GB", text, 10, 20, 2, 2, Beta8(8, 300));
        }
        finally
        {
            RenderClient.ExperimentArgs = [];
            File.Delete(heavy);
            File.Delete(text);
        }
    }

    /// <summary>Cerrar 10 pestañas seguidas: una recolección por pestaña (beta 7) contra una sola al final (beta 8).</summary>
    [Fact]
    public void CompareCollections()
    {
        if (Environment.GetEnvironmentVariable("THOR_EXPERIMENTOS") != "1") return;
        Report("— Cerrar 10 pestañas seguidas (8 páginas de 1240×1754 cada una) —");
        foreach (bool grouped in new[] { false, true, false, true })
        {
            var tabs = Enumerable.Range(0, 10).Select(_ => Enumerable.Range(0, 8).Select(_ => Page()).ToList()).ToList();
            var garbage = Enumerable.Range(0, 200_000).Select(i => i.ToString()).ToList(); // montón normal de una ventana con uso
            GC.Collect();
            GC.WaitForPendingFinalizers();
            var pauses = new List<double>();
            for (int i = 0; i < 10; i++)
            {
                tabs[i] = [];
                if (!grouped || i == 9) pauses.Add(Collect(i == 9));
            }
            GC.WaitForPendingFinalizers();
            using var p = Process.GetCurrentProcess();
            Report($"{(grouped ? "Agrupadas" : "Una por pestaña (beta 7)"),-26}: {pauses.Count,2} recolecciones, {pauses.Sum(),4:0} ms detenida en total, la más larga {pauses.Max(),3:0} ms; privada final {p.PrivateMemorySize64 >> 20} MB");
            GC.KeepAlive(garbage);
        }
        Report("— Abrir un PDF grande leído del disco: recolección que hacía la beta 7 en cada apertura —");
        {
            var alive = Enumerable.Range(0, 12).Select(_ => Page()).ToList();
            var garbage = Enumerable.Range(0, 200_000).Select(i => i.ToString()).ToList();
            var ms = Enumerable.Range(0, 5).Select(_ => Collect(true)).Order().ToList();
            Report($"Ventana detenida {ms[2]:0} ms por apertura (mediana de 5); en la beta 8, 0 ms.");
            GC.KeepAlive(alive);
            GC.KeepAlive(garbage);
        }
    }

    private static BitmapSource Page() => BitmapFactory.Create(new PageBitmap(1240, 1754, PayloadPool.Rent(1240 * 1754 * 4)), 96, 96);

    private static double Collect(bool aggressive)
    {
        var clock = Stopwatch.StartNew();
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, aggressive ? GCCollectionMode.Aggressive : GCCollectionMode.Optimized, blocking: true, compacting: true);
        return clock.Elapsed.TotalMilliseconds;
    }
}
