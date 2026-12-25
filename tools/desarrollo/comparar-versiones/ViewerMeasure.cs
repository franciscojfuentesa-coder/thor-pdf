using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Imaging;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// Navegar, cambiar de pestaña y abrir y cerrar muchas veces, con la ventana y los motores de verdad. No es una prueba del programa:
/// `comparar.ps1` la copia en cada versión y la ejecuta en un proceso nuevo por ronda. Solo usa lo que existe en todas.
/// </summary>
public sealed class ViewerMeasure
{
    private static readonly string? Output = Environment.GetEnvironmentVariable("THOR_MEDIR_SALIDA");
    private const double Mb = 1 << 20;
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    // ---------------------------------------------------------------- Documentos ficticios

    /// <summary>«navegar-texto-500», «navegar-escaneo-100», «navegar-mixto-1000»: el número es el de páginas.</summary>
    [Fact]
    public void GeneratePages()
    {
        if (Environment.GetEnvironmentVariable("THOR_GENERAR") is not { Length: > 0 } dir) return;
        string name = Environment.GetEnvironmentVariable("THOR_DOCUMENTO")!;
        string[] parts = name.Split('-');
        Write(Path.Combine(dir, name + ".pdf"), parts[1], int.Parse(parts[2], CultureInfo.InvariantCulture));
    }

    internal static void Write(string path, string kind, int pages)
    {
        var rng = new Random(11);
        int w = kind == "escaneo" ? 1654 : 900, h = kind == "escaneo" ? 2339 : 600, images = kind == "texto" ? 0 : 12;
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        var offsets = new SortedDictionary<int, long>();
        void W(string s) => file.Write(Encoding.Latin1.GetBytes(s));
        void Obj(int n, string s) { offsets[n] = file.Position; W($"{n} 0 obj\n{s}\nendobj\n"); }
        W("%PDF-1.7\n");
        Obj(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        int next = 4 + images;
        for (int v = 0; v < images; v++)
        {
            // Escaneo: papel con renglones oscuros y algo de ruido. Foto: degradado con ruido.
            byte[] px = new byte[w * h * 3];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int value = kind == "escaneo" ? (y % 42 < 20 && x is > 130 and < 1520 && (x * 7 + y / 42 * 31 + v * 13) % 23 < 12 ? 40 : 235) + rng.Next(14)
                        : (x + y + v * 40) % 220 + rng.Next(30);
                    int i = (y * w + x) * 3;
                    px[i] = (byte)value;
                    px[i + 1] = (byte)(kind == "escaneo" ? value : 255 - value);
                    px[i + 2] = (byte)value;
                }
            }
            byte[] jpeg = JpegEncoder.Encode(px, w, h, 3, 80);
            offsets[4 + v] = file.Position;
            W($"{4 + v} 0 obj\n<< /Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n");
            file.Write(jpeg);
            W("\nendstream\nendobj\n");
        }
        var kids = new List<int>();
        for (int p = 0; p < pages; p++)
        {
            int page = next++, content = next++, link = next++;
            kids.Add(page);
            var text = new StringBuilder();
            if (images > 0) text.Append(kind == "escaneo" ? "q 595 0 0 842 0 0 cm /Im0 Do Q " : "q 475 0 0 316 60 60 cm /Im0 Do Q ");
            if (kind != "escaneo")
            {
                text.Append("BT /F1 9 Tf 40 800 Td 10.5 TL ");
                for (int line = 0; line < (kind == "texto" ? 68 : 36); line++)
                {
                    text.Append(CultureInfo.InvariantCulture, $"(Pagina {p + 1}, linea {line + 1}: texto ficticio {rng.Next(100000)} para medir como se recorre un documento extenso, con palabras.) Tj T* ");
                }
                text.Append("ET");
            }
            Obj(content, $"<< /Length {text.Length} >>\nstream\n{text}\nendstream");
            Obj(link, $"<< /Type /Annot /Subtype /Link /Rect [40 790 200 810] /Border [0 0 0] /A << /S /URI /URI (https://example.com/{p}) >> >>");
            string pictures = images > 0 ? $" /XObject << /Im0 {4 + p % images} 0 R >>" : "";
            Obj(page, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >>{pictures} >> /Contents {content} 0 R /Annots [{link} 0 R] >>");
        }
        Obj(1, "<< /Type /Catalog /Pages 2 0 R >>");
        Obj(2, $"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', kids.Select(k => $"{k} 0 R"))}] >>");
        long xref = file.Position;
        W($"xref\n0 {next}\n0000000000 65535 f \n");
        foreach (long offset in offsets.Values) W($"{offset:D10} 00000 n \n");
        W($"trailer\n<< /Size {next} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }

    // ---------------------------------------------------------------- Ayudas

    private readonly List<string> _values = [];

    private void Add(string name, double value) => _values.Add($"{name}={value.ToString("0.##", CultureInfo.InvariantCulture)}");

    private static double Percentile(List<double> values, double p)
    {
        var sorted = values.Order().ToList();
        return sorted.Count == 0 ? 0 : sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1)];
    }

    private static object? Call(object target, string name, params object?[] args) => target.GetType().GetMethod(name, Hidden)!.Invoke(target, args);

    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Hidden)!.GetValue(target)!;

    private static IList Documents(MainWindow w) => Field<IList>(w, "_documents");

    private static ScrollViewer Scroller(MainWindow w) => (ScrollViewer)Call(w, "GetScroller")!;

    private static void Until(Func<bool> done, double seconds = 60)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed.TotalSeconds > seconds) throw new TimeoutException();
            WpfThread.Pump();
            Thread.Sleep(1);
        }
    }

    private static void Wait(Task task)
    {
        Until(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private static void Pause(int ms)
    {
        var clock = Stopwatch.StartNew();
        Until(() => clock.ElapsedMilliseconds >= ms);
    }

    /// <summary>Páginas a la vista, y si cada una ya tiene su imagen (y, si se pide, con el zoom actual).</summary>
    private static (int Visible, int Ready) Look(MainWindow w, ScrollViewer scroller, DocumentViewModel doc, bool sharp)
    {
        int visible = 0, ready = 0;
        foreach (var (page, element) in Field<Dictionary<PageViewModel, FrameworkElement>>(w, "_pageElements"))
        {
            if (page.Owner != doc || !element.IsVisible) continue;
            double top;
            try { top = element.TransformToAncestor(scroller).Transform(default).Y; }
            catch (InvalidOperationException) { continue; }
            if (top + element.ActualHeight <= 4 || top >= scroller.ViewportHeight - 4) continue;
            visible++;
            if (page.Image is not null && (!sharp || Math.Abs(page.RenderedZoom - doc.Zoom) < 0.001)) ready++;
        }
        return (visible, ready);
    }

    private static bool AllReady(MainWindow w, DocumentViewModel doc)
    {
        var (visible, ready) = Look(w, Scroller(w), doc, sharp: true);
        return visible > 0 && visible == ready;
    }

    private DocumentViewModel Open(MainWindow w, string path)
    {
        int before = Documents(w).Count;
        Wait(w.OpenFileAsync(path));
        var doc = (DocumentViewModel)Documents(w)[before]!;
        Until(() => doc.IsLoaded);
        WpfThread.Pump();
        Until(() => AllReady(w, doc));
        return doc;
    }

    private static (long Private, double Cpu) Use(int? pid)
    {
        if (pid is not { } id) return default;
        try
        {
            using var p = Process.GetProcessById(id);
            return (p.PrivateMemorySize64, p.TotalProcessorTime.TotalMilliseconds);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return default;
        }
    }

    private void WithWindow(Action<MainWindow, string> action, double minutes = 10)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"thor-medir-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        Preferences.FilePath = Path.Combine(dir, "preferencias.json");
        RecentFiles.FilePath = Path.Combine(dir, "recientes.json");
        Preferences.Reset();
        RecentFiles.Reset();
        WpfThread.Run(() =>
        {
            Localization.Install();
            var w = new MainWindow { ShowActivated = false, Width = 1280, Height = 960 };
            w.Show();
            WpfThread.Pump();
            action(w, dir);
            foreach (DocumentViewModel doc in Documents(w).Cast<DocumentViewModel>().ToList())
            {
                Documents(w).Remove(doc); // sin preguntar por los cambios
                Wait(doc.DisposeAsync().AsTask());
            }
            w.Close();
        }, minutes);
        File.WriteAllText(Output!, string.Join(';', _values));
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    // ---------------------------------------------------------------- T09 y T70: navegar

    [Fact]
    public void Navigate()
    {
        if (Environment.GetEnvironmentVariable("THOR_NAVEGAR") is not { Length: > 0 } input) return;
        WithWindow((w, _) =>
        {
            var clock = Stopwatch.StartNew();
            var doc = Open(w, input);
            Add("abrir_y_ver_ms", clock.Elapsed.TotalMilliseconds);
            int pid = doc.EngineProcessId!.Value;
            var scroller = Scroller(w);
            Pause(300);
            var frames = new List<double>();
            long peak = 0;

            // Rueda rápida: 150 pasos de casi media pantalla, uno cada 16 ms.
            var (_, engineCpu) = Use(pid);
            double uiCpu = Use(Environment.ProcessId).Cpu;
            int blank = 0;
            double blankRun = 0, longestBlank = 0;
            int images = 0, moves = 0;
            var withImage = new List<double>();
            var without = new List<double>();
            doc.PropertyChanged += (_, e) => { if (e.PropertyName == "CurrentPage") moves++; };
            foreach (var p in doc.Pages) p.PropertyChanged += (_, e) => { if (e.PropertyName == "Image") images++; };
            void Scroll(int steps, double delta)
            {
                for (int i = 0; i < steps; i++)
                {
                    int had = images;
                    clock.Restart();
                    scroller.ScrollToVerticalOffset(scroller.VerticalOffset + delta);
                    WpfThread.Pump();
                    double work = clock.Elapsed.TotalMilliseconds;
                    frames.Add(work);
                    (images > had ? withImage : without).Add(work);
                    while (clock.Elapsed.TotalMilliseconds < 16) Thread.Sleep(1);
                    var (visible, ready) = Look(w, scroller, doc, sharp: false);
                    double frame = clock.Elapsed.TotalMilliseconds;
                    if (ready == 0) { blank++; blankRun += frame; longestBlank = Math.Max(longestBlank, blankRun); }
                    else blankRun = 0;
                }
                peak = Math.Max(peak, Use(pid).Private + Use(Environment.ProcessId).Private);
            }
            Scroll(150, scroller.ViewportHeight * 0.45);
            clock.Restart();
            Until(() => AllReady(w, doc));
            Add("tras_rueda_ms", clock.Elapsed.TotalMilliseconds);
            // Arrastrar la barra: 60 pasos de varias páginas.
            Add("pausa_solo_rueda_p95_ms", Percentile(frames, 0.95));
            Add("pausa_solo_rueda_max_ms", frames.Max());
            int wheel = frames.Count;
            withImage.Clear();
            without.Clear();
            (images, moves) = (0, 0);
            Scroll(60, Math.Max(scroller.ViewportHeight, (scroller.ScrollableHeight - scroller.VerticalOffset) / 80));
            clock.Restart();
            Until(() => AllReady(w, doc));
            Add("tras_barra_ms", clock.Elapsed.TotalMilliseconds);
            Add("cuadros_en_blanco_pct", blank * 100.0 / 210);
            Add("blanco_mas_largo_ms", longestBlank);
            Until(() => doc.Client!.IsIdle);
            Pause(200);
            Add("rueda_cpu_motor_ms", Use(pid).Cpu - engineCpu);
            Add("rueda_cpu_ventana_ms", Use(Environment.ProcessId).Cpu - uiCpu);

            var jumps = new List<double>();
            var jumpFrames = new List<double>();
            var zoomFrames = new List<double>();
            Add("pausa_rueda_p95_ms", Percentile(frames, 0.95));
            Add("pausa_rueda_max_ms", frames.Max());
            Add("barra_imagenes", images);
            Add("barra_cambios_de_pagina", moves);
            Add("barra_con_imagen_n", withImage.Count);
            Add("barra_con_imagen_p50_ms", Percentile(withImage, 0.5));
            Add("barra_con_imagen_p95_ms", Percentile(withImage, 0.95));
            Add("barra_sin_imagen_p50_ms", Percentile(without, 0.5));
            Add("barra_sin_imagen_p95_ms", Percentile(without, 0.95));
            Add("pausa_barra_p50_ms", Percentile([.. frames.Skip(wheel)], 0.5));
            Add("pausa_barra_p95_ms", Percentile([.. frames.Skip(wheel)], 0.95));
            for (int i = 1; i <= 24; i++)
            {
                int page = (int)((long)(doc.PageCount - 1) * (i * 11 % 25) / 24);
                clock.Restart();
                w.GoToPage(page + 1);
                WpfThread.Pump();
                frames.Add(clock.Elapsed.TotalMilliseconds);
                jumpFrames.Add(clock.Elapsed.TotalMilliseconds);
                Until(() => doc.Pages[page].IsRealized && AllReady(w, doc));
                jumps.Add(clock.Elapsed.TotalMilliseconds);
            }
            Add("salto_p50_ms", Percentile(jumps, 0.5));
            Add("salto_p95_ms", Percentile(jumps, 0.95));
            Add("salto_max_ms", jumps.Max());

            // Zoom repetido, un paso cada 40 ms, y cuánto tarda en verse nítido.
            var zooms = new List<double>();
            engineCpu = Use(pid).Cpu;
            for (int round = 0; round < 6; round++)
            {
                for (int step = 0; step < 3; step++)
                {
                    clock.Restart();
                    doc.SetZoom(doc.NextZoomStep(round % 2 == 0));
                    WpfThread.Pump();
                    frames.Add(clock.Elapsed.TotalMilliseconds);
                    zoomFrames.Add(clock.Elapsed.TotalMilliseconds);
                    if (step < 2) Pause(40);
                }
                Until(() => AllReady(w, doc));
                zooms.Add(clock.Elapsed.TotalMilliseconds);
                Pause(400);
            }
            Add("zoom_nitido_p50_ms", Percentile(zooms, 0.5));
            Add("zoom_nitido_max_ms", zooms.Max());
            Add("zoom_cpu_motor_ms", Use(pid).Cpu - engineCpu);
            peak = Math.Max(peak, Use(pid).Private + Use(Environment.ProcessId).Private);

            Add("pausa_salto_p50_ms", Percentile(jumpFrames, 0.5));
            Add("pausa_salto_max_ms", jumpFrames.Max());
            Add("pausa_zoom_p50_ms", Percentile(zoomFrames, 0.5));
            Add("pausa_zoom_max_ms", zoomFrames.Max());
            Add("pausa_p50_ms", Percentile(frames, 0.5));
            Add("pausa_p95_ms", Percentile(frames, 0.95));
            Add("pausa_p99_ms", Percentile(frames, 0.99));
            Add("pausa_max_ms", frames.Max());
            Add("memoria_max_mb", peak / Mb);
            Pause(1500);
            Add("memoria_ventana_mb", Use(Environment.ProcessId).Private / Mb);
            Add("memoria_motor_mb", Use(pid).Private / Mb);
        });
    }

    // ---------------------------------------------------------------- T68: varias pestañas

    [Fact]
    public void ManyTabs()
    {
        if (Environment.GetEnvironmentVariable("THOR_PESTANAS") is not { Length: > 0 } input) return;
        WithWindow((w, dir) =>
        {
            foreach (int count in new[] { 1, 3, 5, 10 })
            {
                var docs = new List<DocumentViewModel>();
                for (int i = 0; i < count; i++)
                {
                    string copy = Path.Combine(dir, $"{count}-{i}.pdf");
                    File.Copy(input, copy);
                    var doc = Open(w, copy);
                    docs.Add(doc);
                    doc.SetZoom(i % 2 == 0 ? 1.25 : 0.75);
                    WpfThread.Pump();
                    foreach (int page in new[] { 5, 30, 60, 11 + i }) { w.GoToPage(page); Until(() => AllReady(w, doc)); }
                    if (i < 2) Wait(doc.AddNoteAsync(doc.Pages[10 + i], 0.5, 0.5, $"Nota sin guardar {i}", 0xFFE600));
                    if (i < 2 && doc.FormKind != ThorPdf.Core.Ipc.FormKind.None) Wait(doc.LoadFormFieldsAsync());
                }
                long Total() => docs.Sum(d => Use(d.EngineProcessId).Private) + Use(Environment.ProcessId).Private;
                Add($"p{count}_abiertas_mb", Total() / Mb);
                var before = docs.Select(d => (d.CurrentPage, d.Zoom)).ToList();

                // Como si hubiera pasado el tiempo sin mirarlas.
                foreach (var d in docs) d.InactiveSince = DateTime.UtcNow - TimeSpan.FromMinutes(10);
                Wait((Task)Call(w, "RestIdleTabsAsync")!);
                Pause(1000);
                Add($"p{count}_reposo_mb", Total() / Mb);
                Add($"p{count}_en_reposo", docs.Count(d => d.IsHibernated));
                if (count == 1) goto close;

                var tabs = (TabControl)w.FindName("Tabs");
                var awake = new List<double>();
                var asleep = new List<double>();
                var clock = new Stopwatch();
                foreach (var d in docs)
                {
                    bool slept = d.IsHibernated;
                    clock.Restart();
                    tabs.SelectedItem = d;
                    WpfThread.Pump();
                    Until(() => AllReady(w, d));
                    (slept ? asleep : awake).Add(clock.Elapsed.TotalMilliseconds);
                    if (slept) Until(() => !d.IsHibernated);
                }
                Add($"p{count}_cambio_despierta_max_ms", awake.Count > 0 ? awake.Max() : 0);
                if (asleep.Count > 0)
                {
                    Add($"p{count}_cambio_dormida_p50_ms", Percentile(asleep, 0.5));
                    Add($"p{count}_cambio_dormida_max_ms", asleep.Max());
                }
                // Página, zoom y cambios siguen donde estaban.
                int lost = docs.Where((d, i) => d.CurrentPage != before[i].CurrentPage || Math.Abs(d.Zoom - before[i].Zoom) > 0.001).Count();
                Add($"p{count}_posicion_perdida", lost);
                Add($"p{count}_cambios_perdidos", docs.Take(2).Count(d => !d.HasUnsavedChanges || d.IsHibernated));
            close:
                foreach (var d in docs)
                {
                    Documents(w).Remove(d);
                    Wait(d.DisposeAsync().AsTask());
                }
                Call(w, "ScheduleCollect", true);
                Pause(2000);
                Add($"p{count}_cerradas_mb", Use(Environment.ProcessId).Private / Mb);
            }
        });
    }

    // ---------------------------------------------------------------- T71: ciclos repetidos

    [DllImport("user32.dll")]
    private static extern int GetGuiResources(IntPtr process, int kind);

    [Fact]
    public void Cycles()
    {
        if (Environment.GetEnvironmentVariable("THOR_CICLOS") is not { Length: > 0 } input) return;
        int cycles = int.Parse(Environment.GetEnvironmentVariable("THOR_CICLOS_N") ?? "20", CultureInfo.InvariantCulture);
        WithWindow((w, dir) =>
        {
            var closed = new List<WeakReference>();
            int temps = Directory.GetFiles(Path.GetTempPath()).Length;
            for (int cycle = 0; cycle <= cycles; cycle++)
            {
                if (cycle > 0) closed.Add(Once(w, dir, input));
                Pause(cycle == 0 ? 500 : 2500);
                using var self = Process.GetCurrentProcess();
                var gc = GC.GetGCMemoryInfo();
                Add($"c{cycle:00}_privada_mb", self.PrivateMemorySize64 / Mb);
                Add($"c{cycle:00}_net_mb", GC.GetTotalMemory(false) / Mb);
                Add($"c{cycle:00}_identificadores", self.HandleCount);
                Add($"c{cycle:00}_hilos", self.Threads.Count);
                Add($"c{cycle:00}_gdi", GetGuiResources(self.Handle, 0));
                Add($"c{cycle:00}_user", GetGuiResources(self.Handle, 1));
                Add($"c{cycle:00}_motores", Process.GetProcessesByName("ThorPdf.Worker").Length);
            }
            Pause(20_000); // reposo
            Add("reposo_privada_mb", Use(Environment.ProcessId).Private / Mb);
            for (int i = 0; i < 3; i++)
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                WpfThread.Pump();
            }
            Add("documentos_retenidos", closed.Count(r => r.IsAlive)); // el último puede seguir referido por la ventana
            Add("temporales_nuevos", Directory.GetFiles(Path.GetTempPath()).Length - temps);
            Add("restos_junto_al_archivo", Directory.GetFiles(dir, "*.thor-*").Length + Directory.GetFiles(dir, ".*thor*").Length);
        }, minutes: 25);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private WeakReference Once(MainWindow w, string dir, string input)
    {
        var doc = Open(w, input);
        foreach (int part in new[] { 1, 4, 2, 7, 5 }) { w.GoToPage(1 + (doc.PageCount - 1) * part / 8); Until(() => AllReady(w, doc)); }
        var scroller = Scroller(w);
        for (int i = 0; i < 20; i++) { scroller.ScrollToVerticalOffset(scroller.VerticalOffset + scroller.ViewportHeight / 2); WpfThread.Pump(); }
        Until(() => AllReady(w, doc));
        Wait(doc.AddNoteAsync(doc.Pages[doc.PageCount / 2], 0.5, 0.5, "Nota del ciclo", 0xFFE600));
        string target = Path.Combine(dir, "guardado.pdf");
        w.ChooseTarget = _ => target;
        var save = (Task<bool>)Call(w, "SaveAnnotatedAsync", doc)!;
        Wait(save);
        Assert.True(save.Result);
        Wait((Task)Call(w, "CloseDocumentAsync", doc)!);
        File.Delete(target);
        return new WeakReference(doc);
    }
}
