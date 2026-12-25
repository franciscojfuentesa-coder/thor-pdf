using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Imaging;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// Una ronda de medición con un documento: abrir, recorrer, comentar, guardar y cerrar con la ventana y el motor aislado de verdad.
/// No es una prueba del programa: `comparar.ps1` la copia en dos versiones de THOR y la ejecuta alternando, un proceso nuevo por ronda.
/// Solo usa lo que existe en las dos.
/// </summary>
public sealed class LargeDocumentMeasure
{
    private static readonly string? Input = Environment.GetEnvironmentVariable("THOR_MEDIR"), Output = Environment.GetEnvironmentVariable("THOR_MEDIR_SALIDA");

    [Fact]
    public void Generate()
    {
        if (Environment.GetEnvironmentVariable("THOR_GENERAR") is not { Length: > 0 } dir) return;
        // «imagenes-300», «texto-100», «limite-511»…: el número es el peso en MB.
        string name = Environment.GetEnvironmentVariable("THOR_DOCUMENTO")!;
        Write(Path.Combine(dir, name + ".pdf"), long.Parse(name.Split('-')[1], CultureInfo.InvariantCulture) << 20, images: !name.StartsWith("texto", StringComparison.Ordinal));
    }

    /// <summary>
    /// Documento ficticio de ese peso. Con imágenes: una foto de ~1 MB por página, texto, una nota por página y un campo cada diez.
    /// De texto: miles de páginas con mucho texto sin comprimir, cinco notas y dos campos en cada una.
    /// </summary>
    private static void Write(string path, long size, bool images)
    {
        const int w = 1600, h = 2260;
        var rng = new Random(7);
        var photos = new byte[4][];
        for (int v = 0; images && v < photos.Length; v++)
        {
            byte[] px = new byte[w * h * 3];
            for (int i = 0; i < px.Length; i++) px[i] = (byte)((i / 3 % w + i / 3 / w + v * 700) % 230 + rng.Next(24));
            photos[v] = JpegEncoder.Encode(px, w, h, 3, 85);
        }
        using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        var offsets = new SortedDictionary<int, long>();
        void W(string s) => file.Write(Encoding.Latin1.GetBytes(s));
        void Obj(int n, string s) { offsets[n] = file.Position; W($"{n} 0 obj\n{s}\nendobj\n"); }
        W("%PDF-1.7\n");
        Obj(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        int next = 4;
        var pages = new List<int>();
        var fields = new List<int>();
        while (file.Position < size - (images ? photos[0].Length + 4096 : 24_000))
        {
            int page = next++, content = next++, p = pages.Count;
            pages.Add(page);
            var annots = new List<int>();
            for (int i = 0; i < (images ? 1 : 5); i++)
            {
                annots.Add(next);
                Obj(next++, $"<< /Type /Annot /Subtype /Text /Rect [{500 - i * 40} 780 {520 - i * 40} 800] /Contents (Comentario {i + 1} de la pagina {p + 1}) /NM (n{p}-{i}) /C [1 0.9 0] /F 4 /P {page} 0 R >>");
            }
            for (int i = 0; i < (images ? (p % 10 == 0 ? 1 : 0) : 2); i++)
            {
                annots.Add(next);
                fields.Add(next);
                Obj(next++, $"<< /Type /Annot /Subtype /Widget /FT /Tx /T (campo{p}-{i}) /V (valor) /Rect [{60 + i * 200} 40 {200 + i * 200} 60] /DA (/Helv 10 Tf 0 g) /F 4 /P {page} 0 R >>");
            }
            var text = new StringBuilder("BT /F1 9 Tf 40 800 Td 10 TL ");
            for (int line = 0, lines = images ? 12 : 70; line < lines; line++)
            {
                text.Append(CultureInfo.InvariantCulture, $"(Pagina {p + 1}, linea {line + 1}: texto ficticio de relleno {rng.Next(100000)} para medir como se abre y se guarda un documento grande.) Tj T* ");
            }
            text.Append("ET");
            // Lo que falta para el peso buscado: un comentario del propio contenido, que se lee y no se dibuja.
            if (!images) text.Append("\n%").Append('x', 9000);
            string resources = "/Font << /F1 3 0 R >>";
            if (images)
            {
                int photo = next++;
                offsets[photo] = file.Position;
                byte[] jpeg = photos[p % photos.Length];
                W($"{photo} 0 obj\n<< /Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n");
                file.Write(jpeg);
                W("\nendstream\nendobj\n");
                resources += $" /XObject << /Im0 {photo} 0 R >>";
                text.Append(" q 475 0 0 600 60 70 cm /Im0 Do Q");
            }
            Obj(content, $"<< /Length {text.Length} >>\nstream\n{text}\nendstream");
            Obj(page, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << {resources} >> /Contents {content} 0 R /Annots [{string.Join(' ', annots.Select(a => $"{a} 0 R"))}] >>");
        }
        Obj(1, $"<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [{string.Join(' ', fields.Select(f => $"{f} 0 R"))}] /DA (/Helv 0 Tf 0 g) /DR << /Font << /Helv 3 0 R >> >> >> >>");
        Obj(2, $"<< /Type /Pages /Count {pages.Count} /Kids [{string.Join(' ', pages.Select(p => $"{p} 0 R"))}] >>");
        long xref = file.Position;
        W($"xref\n0 {next}\n0000000000 65535 f \n");
        foreach (long offset in offsets.Values) W($"{offset:D10} 00000 n \n");
        W($"trailer\n<< /Size {next} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }

    /// <summary>Consumo privado de la ventana y del motor, mirado cada pocos milisegundos.</summary>
    private sealed class Sampler : IDisposable
    {
        private readonly Thread _thread;
        private readonly Process _app = Process.GetCurrentProcess(), _engine;
        private volatile bool _stop;
        public long App, Engine, Both;

        public Sampler(int engine)
        {
            _engine = Process.GetProcessById(engine);
            _thread = new Thread(() =>
            {
                while (!_stop)
                {
                    Look();
                    Thread.Sleep(5);
                }
            }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }

        private void Look()
        {
            try
            {
                _app.Refresh();
                _engine.Refresh();
                long app = _app.PrivateMemorySize64, engine = _engine.PrivateMemorySize64;
                App = Math.Max(App, app);
                Engine = Math.Max(Engine, engine);
                Both = Math.Max(Both, app + engine);
            }
            catch (InvalidOperationException)
            {
            }
        }

        public void Dispose()
        {
            _stop = true;
            _thread.Join();
            _app.Dispose();
            _engine.Dispose();
        }
    }

    private static object? Call(object target, string name, params object?[] args) =>
        target.GetType().GetMethods(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(target, args);

    private static void WaitLong(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed > TimeSpan.FromMinutes(2)) throw new TimeoutException();
            WpfThread.Pump();
            Thread.Sleep(1);
        }
    }

    private static long Private(int? process = null)
    {
        using var p = process is { } id ? Process.GetProcessById(id) : Process.GetCurrentProcess();
        return p.PrivateMemorySize64;
    }

    [Fact]
    public void Measure()
    {
        if (Input is not { Length: > 0 } || Output is not { Length: > 0 }) return;
        var values = new List<string>();
        void Add(string name, double value) => values.Add($"{name}={value.ToString("0.##", CultureInfo.InvariantCulture)}");
        const double Mb = 1 << 20;
        string dir = Path.Combine(Path.GetTempPath(), $"thor-medir-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        Preferences.FilePath = Path.Combine(dir, "preferencias.json");
        RecentFiles.FilePath = Path.Combine(dir, "recientes.json");
        Preferences.Reset();
        RecentFiles.Reset();
        WpfThread.Run(() =>
        {
            Localization.Install();
            var w = new MainWindow { ShowActivated = false };
            w.Show();
            WpfThread.Pump();
            var documents = (IList)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
            Add("ventana_vacia_mb", Private() / Mb);

            var clock = Stopwatch.StartNew();
            var open = (Task)Call(w, "OpenFileAsync", Input)!;
            WaitLong(() => documents.Count > 0 && ((DocumentViewModel)documents[0]!).IsLoaded);
            var doc = (DocumentViewModel)documents[0]!;
            Add("abrir_ms", clock.Elapsed.TotalMilliseconds);
            WaitLong(() => doc.Pages[0].Image is not null);
            Add("primera_pagina_ms", clock.Elapsed.TotalMilliseconds);
            WaitLong(() => open.IsCompleted);
            int engine = doc.EngineProcessId!.Value;
            Add("abierto_ventana_mb", Private() / Mb);
            Add("abierto_motor_mb", Private(engine) / Mb);

            var jumps = new List<double>();
            using (var sampler = new Sampler(engine))
            {
                for (int i = 1; i <= 12; i++)
                {
                    int page = (int)((long)(doc.PageCount - 1) * (i * 5 % 13) / 12);
                    clock.Restart();
                    w.GoToPage(page + 1);
                    WaitLong(() => doc.Pages[page].Image is not null);
                    jumps.Add(clock.Elapsed.TotalMilliseconds);
                }
                WpfThread.Pump();
                Add("navegar_max_mb", sampler.Both / Mb);
            }
            jumps.Sort();
            Add("salto_mediana_ms", (jumps[5] + jumps[6]) / 2);
            Add("salto_max_ms", jumps[^1]);

            var note = doc.AddNoteAsync(doc.Pages[doc.PageCount / 2], 0.5, 0.5, "Nota de la medición", 0xFFE600);
            WaitLong(() => note.IsCompleted);
            note.GetAwaiter().GetResult();
            // Cuánto de guardar es comprobar el archivo, en las versiones que lo comprueban.
            double written = 0, check = 0;
            if (typeof(MainWindow).Assembly.GetType("ThorPdf.App.SafeFile")?.GetProperty("Reached", BindingFlags.NonPublic | BindingFlags.Static) is { } reached)
            {
                reached.SetValue(null, (Action<string, string>)((step, _) =>
                {
                    if (step == "escrito") written = clock.Elapsed.TotalMilliseconds;
                    if (step == "reemplazar") check = clock.Elapsed.TotalMilliseconds - written;
                }));
            }
            string target = Path.Combine(Path.GetDirectoryName(Input)!, $"guardado-{Guid.NewGuid():N}.pdf");
            w.ChooseTarget = _ => target;
            long before = Private() + Private(engine);
            using (var sampler = new Sampler(engine))
            {
                clock.Restart();
                var save = (Task<bool>)Call(w, "SaveAnnotatedAsync", doc)!;
                WaitLong(() => save.IsCompleted);
                Add("guardar_ms", clock.Elapsed.TotalMilliseconds);
                Assert.True(save.Result);
                Add("guardar_max_ventana_mb", sampler.App / Mb);
                Add("guardar_max_motor_mb", sampler.Engine / Mb);
                Add("guardar_max_total_mb", sampler.Both / Mb);
                Add("guardar_extra_mb", (sampler.Both - before) / Mb);
            }
            Add("comprobar_ms", check);
            Add("guardado_mb", new FileInfo(target).Length / Mb);
            Assert.False(doc.HasUnsavedChanges);

            // Lo que queda después de cerrar la pestaña.
            var close = doc.DisposeAsync().AsTask();
            documents.Remove(doc);
            WaitLong(() => close.IsCompleted);
            File.Delete(target);
            clock.Restart();
            WaitLong(() => clock.Elapsed > TimeSpan.FromSeconds(2));
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            Add("cerrado_ventana_mb", Private() / Mb);
            Add("cerrado_net_mb", GC.GetTotalMemory(false) / Mb);
            for (int i = 0; i < 3; i++) { GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true); GC.WaitForPendingFinalizers(); WpfThread.Pump(); }
            WaitLong(() => clock.Elapsed > TimeSpan.FromSeconds(6));
            Add("cerrado_despues_mb", Private() / Mb);
            Assert.True(HasExited(engine));
            w.Close();
        }, minutes: 10);
        File.WriteAllText(Output, string.Join(';', values));
    }

    private static bool HasExited(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.WaitForExit(5000);
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    /// <summary>Cerca del límite de 512 MB: un cambio que lo pasaría no se guarda, y el documento sigue abierto con ese cambio.</summary>
    [Fact]
    public void OverTheLimit()
    {
        if (Environment.GetEnvironmentVariable("THOR_LIMITE") is not { Length: > 0 } path || Output is not { Length: > 0 }) return;
        // El paso se anota antes de empezarlo: si algo no termina, se sabe cuál fue.
        void Step(string text) => File.WriteAllText(Output, "No terminó: " + text);
        string result = "", notice = "";
        WpfThread.Run(() =>
        {
            Localization.Install();
            var w = new MainWindow { ShowActivated = false };
            w.Show();
            var closer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            closer.Tick += (_, _) =>
            {
                if (Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x != w && x.IsVisible) is not { } other) return;
                notice += $" Aviso «{other.Title}»: {string.Join(" | ", LogicalTexts(other)).ReplaceLineEndings(" ")}";
                other.Close();
            };
            closer.Start();
            Step("abrir");
            var documents = (IList)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
            _ = w.OpenFileAsync(path);
            WaitLong(() => documents.Count > 0 && ((DocumentViewModel)documents[0]!).IsLoaded);
            var doc = (DocumentViewModel)documents[0]!;
            Step("agregar la imagen." + notice);
            byte[] pixels = new byte[1200 * 1200 * 3];
            new Random(1).NextBytes(pixels);
            var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(1200, 1200, 96, 96, System.Windows.Media.PixelFormats.Rgb24, null, pixels, 3600);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(bitmap) } };
            using var png = new MemoryStream();
            encoder.Save(png);
            var add = doc.AddImageAsync(doc.Pages[1], 0.1f, 0.1f, 0.3f, png.ToArray(), false);
            WaitLong(() => add.IsCompleted);
            add.GetAwaiter().GetResult();
            Step("guardar." + notice);
            var save = doc.SaveWithChangesAsync();
            WaitLong(() => save.IsCompleted);
            string outcome = save.Exception is { } ex ? ex.InnerException!.GetType().Name + ": " + ex.InnerException.Message : $"se guardó con {save.Result.Length >> 20} MB";
            result = $"Documento de {new FileInfo(path).Length / 1048576.0:0.0} MB más una imagen de {png.Length / 1048576.0:0.0} MB: {outcome}. Motor detenido: {doc.EngineStopped}. Cambios pendientes: {doc.HasUnsavedChanges}.{notice}";
            closer.Stop();
            File.WriteAllText(Output, result);
            documents.Remove(doc); // si no, al cerrar la ventana preguntaría por sus cambios
            var close = doc.DisposeAsync().AsTask();
            WaitLong(() => close.IsCompleted);
            w.Close();
        }, minutes: 10);
        File.WriteAllText(Output, result);
    }

    private static IEnumerable<string> LogicalTexts(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is System.Windows.Controls.TextBlock { Text.Length: > 0 } block) yield return block.Text;
            if (child is System.Windows.Controls.TextBox { Text.Length: > 0 } box) yield return box.Text;
            foreach (string text in LogicalTexts(child)) yield return text;
        }
    }
}
