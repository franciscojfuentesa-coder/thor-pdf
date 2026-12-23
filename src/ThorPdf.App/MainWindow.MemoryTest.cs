using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using ThorPdf.App.ViewModels;

namespace ThorPdf.App;

/// <summary>
/// Prueba de memoria reproducible, en este equipo y sin enviar nada: abre el mismo PDF 1, 2, 5 y 10 veces, recorre
/// páginas de cada pestaña (saltos repartidos por todo el documento y algunas seguidas), cambia de pestaña, y mide la
/// memoria privada y residente de la ventana y de los motores, el pico durante la prueba y los tiempos de respuesta.
/// Al final cierra las pestañas de la prueba y mide lo que queda (para ver si algo no se libera).
/// </summary>
public partial class MainWindow
{
    private sealed record MemorySample(long UiPrivate, long UiResident, long EnginesPrivate, long EnginesResident, int Engines)
    {
        public long TotalPrivate => UiPrivate + EnginesPrivate;
        public long TotalResident => UiResident + EnginesResident;
    }

    private static MemorySample SampleMemory()
    {
        using var self = Process.GetCurrentProcess();
        long enginesPrivate = 0, enginesResident = 0;
        int count = 0;
        foreach (var w in Process.GetProcessesByName("ThorPdf.Worker"))
        {
            using (w)
            {
                try
                {
                    enginesPrivate += w.PrivateMemorySize64;
                    enginesResident += w.WorkingSet64;
                    count++;
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // terminó mientras se medía
                }
            }
        }
        return new MemorySample(self.PrivateMemorySize64, self.WorkingSet64, enginesPrivate, enginesResident, count);
    }

    /// <summary>Prueba automática: escribe el informe en un archivo (para la compilación). Devuelve el código de salida.</summary>
    internal async Task<int> RunMemoryTestToFileAsync(string pdf, string reportPath)
    {
        string? generated = null;
        var log = new System.Text.StringBuilder();
        try
        {
            if (pdf == "generar-2000")
            {
                generated = Path.Combine(Path.GetTempPath(), $"THOR-prueba-2000-paginas-{Guid.NewGuid():N}.pdf");
                await File.WriteAllBytesAsync(generated, await Task.Run(() => ThorPdf.Core.Pdf.TestDocument.Build(2000)));
                pdf = generated;
            }
            // El avance se va escribiendo en el informe, por si la prueba no termina.
            string report = await RunMemoryTestAsync(pdf, new Progress<string>(line =>
            {
                log.AppendLine(line);
                // Solo en la prueba automática y en el archivo que se indicó al iniciarla (no es un registro de uso).
                try { File.WriteAllText(reportPath + ".avance", log.ToString()); } catch (IOException) { }
            }));
            await File.WriteAllTextAsync(reportPath, report + Environment.NewLine + L.T("Detalle:") + Environment.NewLine + log);
            return 0;
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(reportPath, L.T("La prueba falló: ") + ex + Environment.NewLine + log);
            return 1;
        }
        finally
        {
            if (generated is not null) File.Delete(generated);
        }
    }

    /// <summary>Qué ocupa la memoria de la ventana en este momento (para encontrar lo que no se libera).</summary>
    private string MemoryDetail()
    {
        var gc = GC.GetGCMemoryInfo();
        int withImage = _documents.Sum(d => d.Pages.Count(p => p.Image is not null));
        int withThumb = _documents.Sum(d => d.Pages.Count(p => p.Thumb is not null));
        int realized = _documents.Sum(d => d.Pages.Count(p => p.IsRealized));
        long imageBytes = _documents.Sum(d => d.Pages.Sum(p => p.Image is System.Windows.Media.Imaging.BitmapSource b ? (long)b.PixelWidth * b.PixelHeight * 4 : 0));
        return L.F($"      .NET: montón {gc.HeapSizeBytes >> 20} MB, comprometido {gc.TotalCommittedBytes >> 20} MB, fragmentado {gc.FragmentedBytes >> 20} MB, " +
               $"recolecciones gen2 {GC.CollectionCount(2)} · páginas con imagen {withImage} ({imageBytes >> 20} MB), realizadas {realized}, " +
               $"miniaturas {withThumb} · caché {RenderCache.PageBytes >> 20}+{RenderCache.ThumbBytes >> 20} MB · búferes {ThorPdf.Core.Ipc.PayloadPool.PooledBytes >> 20} MB · " +
               $"elementos {_pageElements.Count}");
    }

    private async Task<string> RunMemoryTestAsync(string path, IProgress<string> shown)
    {
        // La prueba abre y cambia pestañas: con un párrafo a medio escribir no empieza.
        if (ParagraphPending) return L.T("Termine primero de editar el párrafo: Ctrl+Enter para aplicar o Esc para cancelar.");
        _memoryTestRunning = true; // las pestañas descansan aunque la ventana de Rendimiento esté abierta
        try
        {
            return await RunMemoryTestCoreAsync(path, shown);
        }
        finally
        {
            _memoryTestRunning = false;
        }
    }

    /// <summary>Mide cuánto tarda la ventana en atender: cada 50 ms pide un turno y anota la espera.</summary>
    private sealed class PauseMeter : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        public double Longest { get; private set; }
        public int Over100 { get; private set; }
        public int Over250 { get; private set; }

        public PauseMeter(Dispatcher dispatcher) => _ = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                var clock = Stopwatch.StartNew();
                await dispatcher.InvokeAsync(() =>
                {
                    double ms = clock.Elapsed.TotalMilliseconds;
                    Longest = Math.Max(Longest, ms);
                    if (ms > 100) Over100++;
                    if (ms > 250) Over250++;
                }, DispatcherPriority.Send);
                await Task.Delay(50);
            }
        });

        public void Dispose() => _stop.Cancel();
    }

    private async Task<string> RunMemoryTestCoreAsync(string path, IProgress<string> shown)
    {
        // Todo lo que se va mostrando queda también al final del informe («Detalle»), para encontrar lo que no se libera.
        var detail = new StringBuilder();
        IProgress<string> progress = new Progress<string>(line =>
        {
            detail.AppendLine(line);
            shown.Report(line);
        });
        var report = new StringBuilder();
        var fileInfo = new FileInfo(path);
        report.AppendLine(L.F($"Prueba de memoria — {DateTime.Now:yyyy-MM-dd HH:mm}  ·  THOR PDF {SecurityWindow.AppVersion}"));
        report.AppendLine($"Windows {Environment.OSVersion.Version}  ·  RAM total {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024 * 1024.0):0.0} GB");
        report.AppendLine(L.F($"Archivo: «{fileInfo.Name}» ({fileInfo.Length / (1024.0 * 1024.0):0} MB)"));
        report.AppendLine();

        int wakesBefore = DocumentViewModel.WakeTimes.Count;
        using var pauses = new PauseMeter(Dispatcher);
        var userDocs = _documents.ToList();
        var testDocs = new List<DocumentViewModel>();
        var baseline = SampleMemory();
        long peakPrivate = baseline.TotalPrivate, peakResident = baseline.TotalResident;
        var sampler = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        sampler.Tick += (_, _) =>
        {
            var s = SampleMemory();
            peakPrivate = Math.Max(peakPrivate, s.TotalPrivate);
            peakResident = Math.Max(peakResident, s.TotalResident);
        };
        sampler.Start();

        var rows = new List<string>();
        static string Mb(long b) => $"{b / (1024.0 * 1024.0),6:0}";
        rows.Add(L.T("PDF  | Interfaz priv/resid | Motores priv/resid | Total priv/resid | Pico priv/resid | Apertura | Página: mediana/p95/máx | Cambio pestaña"));
        rows.Add(L.T("(MB y ms)"));
        progress.Report(L.T("Prueba de memoria en curso (no use THOR mientras tanto)…"));
        progress.Report(L.F($"Antes: interfaz {Mb(baseline.UiPrivate).Trim()} MB privados, motores {Mb(baseline.EnginesPrivate).Trim()} MB ({baseline.Engines})."));

        try
        {
            foreach (int target in new[] { 1, 2, 5, 10 })
            {
                peakPrivate = peakResident = 0;
                var openTimes = new List<double>();
                var pageTimes = new List<double>();
                while (testDocs.Count < target)
                {
                    var timer = Stopwatch.StartNew();
                    _memoryTestOpen = true;
                    try
                    {
                        await OpenFileCoreAsync(path);
                    }
                    finally
                    {
                        _memoryTestOpen = false;
                    }
                    if (Current is not { IsLoaded: true } doc || userDocs.Contains(doc) || testDocs.Contains(doc))
                    {
                        throw new InvalidOperationException(L.T("No se pudo abrir el PDF de la prueba."));
                    }
                    testDocs.Add(doc);
                    await WaitForCurrentPageAsync(doc);
                    openTimes.Add(timer.Elapsed.TotalMilliseconds);
                    pageTimes.AddRange(await BrowseAsync(doc));
                    progress.Report(L.F($"  {testDocs.Count} de 10 abiertos…"));
                    progress.Report(MemoryDetail());
                }

                // Volver a cada pestaña: lo que tarda en verse la página donde quedó.
                var switchTimes = new List<double>();
                foreach (var doc in testDocs)
                {
                    var timer = Stopwatch.StartNew();
                    Tabs.SelectedItem = doc;
                    await WaitForCurrentPageAsync(doc);
                    switchTimes.Add(timer.Elapsed.TotalMilliseconds);
                }

                await Task.Delay(1500); // que se asiente
                var s = SampleMemory();
                progress.Report(MemoryDetail());

                // Medición en reposo: se espera el tiempo real que THOR deja pasar antes de dormir las pestañas que no
                // se miran (3 min con hasta 4 pestañas, 20 s con más), más un turno de su revisión (15 s).
                MemorySample? rest = null;
                double restSeconds = 0;
                if (testDocs.Count > 1)
                {
                    var wait = IdleBeforeRest + _memoryTimer.Interval + TimeSpan.FromSeconds(2);
                    progress.Report(L.F($"  esperando {wait.TotalSeconds:0} s para medir con las pestañas en reposo…"));
                    var restTimer = Stopwatch.StartNew();
                    await Task.Delay(wait);
                    restSeconds = restTimer.Elapsed.TotalSeconds;
                    rest = SampleMemory();
                    int sleeping = testDocs.Count(d => d.IsHibernated);
                    progress.Report(L.F($"  en reposo: {sleeping} de {testDocs.Count - 1} pestañas inactivas."));
                    progress.Report(MemoryDetail());
                }
                peakPrivate = Math.Max(peakPrivate, s.TotalPrivate);
                peakResident = Math.Max(peakResident, s.TotalResident);
                pageTimes.Sort();
                rows.Add($"{target,4} | {Mb(s.UiPrivate)} / {Mb(s.UiResident)}   | {Mb(s.EnginesPrivate)} / {Mb(s.EnginesResident)}  | " +
                         $"{Mb(s.TotalPrivate)} / {Mb(s.TotalResident)} | {Mb(peakPrivate)} / {Mb(peakResident)} | {openTimes.Average(),6:0}   | " +
                         $"{Percentile(pageTimes, 0.5),5:0} / {Percentile(pageTimes, 0.95),5:0} / {pageTimes[^1],5:0}  | {switchTimes.Average(),5:0}");
                progress.Report(rows[^1]);
                if (rest is not null)
                {
                    // Reactivar: lo que tarda en verse una pestaña cuyo motor se había cerrado.
                    var wakeTimes = new List<double>();
                    int engineBefore = DocumentViewModel.WakeTimes.Count;
                    foreach (var doc in testDocs.Where(d => d.IsHibernated).Take(3).ToList())
                    {
                        var timer = Stopwatch.StartNew();
                        Tabs.SelectedItem = doc;
                        await WaitForCurrentPageAsync(doc);
                        wakeTimes.Add(timer.Elapsed.TotalMilliseconds);
                    }
                    rows.Add(L.F($"  en reposo ({restSeconds:0} s): {Mb(rest.UiPrivate)} / {Mb(rest.UiResident)}   | {Mb(rest.EnginesPrivate)} / {Mb(rest.EnginesResident)}  | " +
                             $"{Mb(rest.TotalPrivate)} / {Mb(rest.TotalResident)} | motores abiertos {rest.Engines}"));
                    progress.Report(rows[^1]);
                    if (wakeTimes.Count > 0)
                    {
                        var engine = DocumentViewModel.WakeTimes.Skip(engineBefore).Order().ToList();
                        rows.Add(L.F($"  reactivar una pestaña en reposo: {wakeTimes.Average():0} ms hasta ver su página ({wakeTimes.Count} medidas); motor nuevo listo en {Percentile(engine, 0.5):0} ms (mediana)"));
                        progress.Report(rows[^1]);
                    }
                }
            }
        }
        finally
        {
            sampler.Stop();
            foreach (var doc in testDocs)
            {
                if (_documents.Contains(doc)) await CloseDocumentAsync(doc); // el mismo camino que cerrar una pestaña
            }
            if (userDocs.Count > 0 && _documents.Contains(userDocs[0])) Tabs.SelectedItem = userDocs[0];
        }

        await Task.Delay(3000);
        var after = SampleMemory();
        progress.Report(L.T("Después de cerrar:"));
        progress.Report(MemoryDetail());

        // Ciclos repetidos: abrir 10 pestañas, recorrer un poco y cerrarlas, 3 veces. Tras el último cierre se mide a los
        // 3, 15 y 30 s: .NET y Windows devuelven la memoria por partes, así que lo que se ve a los 3 s no basta para
        // hablar de una fuga.
        var cycles = new List<string>();
        var settled = new List<(int Seconds, MemorySample Sample)>();
        for (int cycle = 1; cycle <= 3; cycle++)
        {
            var opened = new List<DocumentViewModel>();
            try
            {
                for (int i = 0; i < 10; i++)
                {
                    _memoryTestOpen = true;
                    try
                    {
                        await OpenFileCoreAsync(path);
                    }
                    finally
                    {
                        _memoryTestOpen = false;
                    }
                    if (Current is not { IsLoaded: true } doc || userDocs.Contains(doc) || opened.Contains(doc)) break;
                    opened.Add(doc);
                    await WaitForCurrentPageAsync(doc);
                    int pages = doc.PageCount;
                    foreach (int target in new[] { Math.Max(1, pages / 3), Math.Max(1, pages / 2), pages, 1 })
                    {
                        GoToPage(target);
                        await WaitForCurrentPageAsync(doc);
                    }
                }
            }
            finally
            {
                foreach (var doc in opened)
                {
                    if (_documents.Contains(doc)) await CloseDocumentAsync(doc);
                }
                if (userDocs.Count > 0 && _documents.Contains(userDocs[0])) Tabs.SelectedItem = userDocs[0];
            }
            await Task.Delay(3000);
            var c = SampleMemory();
            cycles.Add(L.F($"  ciclo {cycle}: {opened.Count} pestañas abiertas y cerradas → total {Mb(c.TotalPrivate).Trim()} MB privados " +
                       $"(interfaz {Mb(c.UiPrivate).Trim()}, {c.Engines} motor(es) {Mb(c.EnginesPrivate).Trim()})"));
            progress.Report(cycles[^1]);
            progress.Report(MemoryDetail());
            if (cycle < 3) continue;

            // El tercer ciclo es el cierre final: la muestra de los 3 s es la que se acaba de tomar.
            settled.Add((3, c));
            var sinceClose = Stopwatch.StartNew();
            foreach (int second in new[] { 15, 30 })
            {
                var left = TimeSpan.FromSeconds(second - 3) - sinceClose.Elapsed;
                if (left > TimeSpan.Zero) await Task.Delay(left);
                settled.Add((second, SampleMemory()));
                progress.Report(L.F($"  {second} s después del cierre final: total {Mb(settled[^1].Sample.TotalPrivate).Trim()} MB privados"));
                progress.Report(MemoryDetail());
            }
        }
        report.AppendLine(L.F($"Antes de la prueba: total {Mb(baseline.TotalPrivate).Trim()} MB privados / {Mb(baseline.TotalResident).Trim()} MB residentes " +
                          $"(interfaz {Mb(baseline.UiPrivate).Trim()}, {baseline.Engines} motor(es) {Mb(baseline.EnginesPrivate).Trim()})."));
        report.AppendLine();
        foreach (var r in rows) report.AppendLine(r);
        report.AppendLine();
        report.AppendLine(L.F($"3 s después de cerrar las pestañas de la prueba: total {Mb(after.TotalPrivate).Trim()} MB privados / " +
                          $"{Mb(after.TotalResident).Trim()} MB residentes (interfaz {Mb(after.UiPrivate).Trim()}, {after.Engines} motor(es) " +
                          $"{Mb(after.EnginesPrivate).Trim()})."));
        report.AppendLine(L.T("Ciclos repetidos (10 pestañas abiertas, recorridas y cerradas; medido 3 s después de cerrar):"));
        foreach (var c in cycles) report.AppendLine(c);
        report.AppendLine(L.T("Después del cierre final:"));
        foreach (var (seconds, c) in settled)
        {
            report.AppendLine(L.F($"  a los {seconds,2} s: total {Mb(c.TotalPrivate).Trim()} MB privados / {Mb(c.TotalResident).Trim()} MB residentes " +
                              $"(interfaz {Mb(c.UiPrivate).Trim()}, {c.Engines} motor(es) {Mb(c.EnginesPrivate).Trim()})"));
        }
        report.AppendLine(L.T("Un aumento a los 3 s no indica por sí solo una fuga: .NET y Windows devuelven la memoria de a poco y puede seguir " +
                          "bajando después de los 30 s. Para sospechar de una fuga, el valor ya estabilizado tendría que crecer al repetir la prueba."));
        report.AppendLine();
        var restarts = DocumentViewModel.WakeTimes.Skip(wakesBefore).Order().ToList();
        report.AppendLine(L.F($"Motores reiniciados durante la prueba: {restarts.Count}. Tiempo en tener el motor nuevo: mediana {Percentile(restarts, 0.5):0} ms, máximo {(restarts.Count > 0 ? restarts[^1] : 0):0} ms."));
        report.AppendLine(L.F($"Pausas de la ventana: la más larga {pauses.Longest:0} ms; {pauses.Over100} de más de 100 ms, {pauses.Over250} de más de 250 ms."));
        report.AppendLine(L.F($"Presupuesto de memoria para los motores: {EngineMemoryPolicy.Budget(RenderCache.TotalRam, RenderCache.MemoryLoadPercent()) >> 20} MB en total; reinicio de un motor desde {EngineMemoryPolicy.EngineLimit(RenderCache.TotalRam) >> 20} MB."));
        report.AppendLine(L.T("Privada = memoria propia de cada proceso; residente = la que ocupa en la RAM física en ese momento."));
        report.AppendLine(L.T("Página = tiempo desde que se pide una página hasta que se ve dibujada (30 saltos por pestaña)."));
        report.AppendLine(L.T("Estas mediciones no salen del equipo. Copie el informe para compararlo entre versiones."));
        await Task.Delay(100); // que lleguen los últimos avisos de avance
        report.AppendLine();
        report.AppendLine(L.T("Detalle:"));
        report.Append(detail);
        return report.ToString();
    }

    /// <summary>20 saltos repartidos por todo el documento y 10 páginas seguidas; devuelve lo que tardó cada una en verse.</summary>
    private async Task<List<double>> BrowseAsync(DocumentViewModel doc)
    {
        var times = new List<double>();
        int count = doc.PageCount;
        var targets = Enumerable.Range(0, 20).Select(i => 1 + (int)((long)(count - 1) * i / 19))
            .Concat(Enumerable.Range(2, Math.Min(10, count - 1)));
        foreach (int page in targets)
        {
            var timer = Stopwatch.StartNew();
            GoToPage(page);
            await WaitForCurrentPageAsync(doc);
            times.Add(timer.Elapsed.TotalMilliseconds);
        }
        return times;
    }

    /// <summary>Espera a que la página actual se vea dibujada (o tenga un error), como mucho 15 s.</summary>
    private static async Task WaitForCurrentPageAsync(DocumentViewModel doc)
    {
        var limit = Stopwatch.StartNew();
        await Task.Delay(16);
        while (limit.ElapsedMilliseconds < 15000)
        {
            var page = doc.Pages.ElementAtOrDefault(doc.CurrentPage - 1);
            if (page is not null && page.IsRealized && (page.HasError || (page.Image is not null && !page.IsRendering))) return;
            await Task.Delay(10);
        }
    }

    private static double Percentile(List<double> sorted, double p) =>
        sorted.Count == 0 ? 0 : sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1)];
}
