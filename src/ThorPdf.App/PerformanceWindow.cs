using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using ThorPdf.App.ViewModels;

namespace ThorPdf.App;

/// <summary>
/// Mediciones básicas, solo en este equipo y sin enviarse a ningún lado: inicio de THOR, apertura y dibujo de cada
/// documento abierto, memoria y CPU de THOR y de sus motores aislados, y espacio que ocupa la instalación.
/// </summary>
public sealed class PerformanceWindow : Window
{
    /// <summary>Milisegundos desde que arrancó el proceso hasta que la ventana principal quedó visible.</summary>
    public static long StartupMilliseconds { get; set; } = -1;

    private readonly TextBox _report = new()
    {
        IsReadOnly = true, FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 13,
        TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(8),
    };

    private readonly IReadOnlyList<DocumentViewModel> _documents;
    private readonly Func<string, IProgress<string>, Task<string>>? _memoryTest;

    public PerformanceWindow(IReadOnlyList<DocumentViewModel> documents, Func<string, IProgress<string>, Task<string>>? memoryTest = null)
    {
        _documents = documents;
        _memoryTest = memoryTest;
        Title = L.T("Rendimiento — THOR PDF");
        System.Windows.Automation.AutomationProperties.SetName(_report, L.T("Informe"));
        Width = 760;
        Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var measure = new Button { Content = L.T("Medir de nuevo"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        measure.Click += async (_, _) => await MeasureAsync();
        var copy = new Button { Content = L.T("Copiar informe"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(_report.Text); copy.Content = L.T("Copiado"); }
            catch (System.Runtime.InteropServices.ExternalException) { copy.Content = L.T("No se pudo copiar"); }
        };
        var close = new Button { Content = L.T("Cerrar"), IsCancel = true, MinWidth = 88 };
        var test = new Button
        {
            Content = L.T("Prueba de memoria…"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0),
            ToolTip = L.T("Abre 1, 2, 5 y 10 copias de un PDF, recorre sus páginas y mide memoria y tiempos. Las copias se cierran al terminar."),
        };
        test.Click += async (_, _) => await MemoryTestAsync(test, measure, close);
        test.Visibility = _memoryTest is null ? Visibility.Collapsed : Visibility.Visible;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(test);
        buttons.Children.Add(measure);
        buttons.Children.Add(copy);
        buttons.Children.Add(close);
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(_report);
        Content = root;
        Loaded += async (_, _) => await MeasureAsync();
    }

    /// <summary>Los tiempos de apertura de un documento. Lo que no es espera del usuario se dice aparte y no se suma.</summary>
    internal static IEnumerable<string> OpeningParts(DocumentViewModel d)
    {
        if (d.OpenMilliseconds >= 0)
        {
            var (read, start, parse) = d.OpenDetail;
            long engine = Math.Min(start, d.EngineReply.Start), analysis = Math.Min(parse, d.EngineReply.Parse);
            long window = Math.Max(0, read - d.OpenDiskMilliseconds) + (start - engine) + (parse - analysis);
            yield return L.F($"apertura {d.OpenMilliseconds} ms (archivo {d.OpenDiskMilliseconds}, espera de la ventana {window}, motor {engine}, análisis {analysis})");
            if (d.ParseCpuMilliseconds >= 0) yield return L.F($"análisis lento: el motor usó el procesador {d.ParseCpuMilliseconds} ms desde que empezó; el resto fue esperar al disco, al antivirus o a Windows");
        }
        if (d.PasswordMilliseconds > 0) yield return L.F($"escribir la contraseña tomó {d.PasswordMilliseconds / 1000.0:0.0} s, que no se cuentan");
        if (d.FirstPageMilliseconds >= 0)
        {
            yield return L.F($"primera página visible {d.FirstPageMilliseconds} ms ({d.FirstPagePixels.Width}×{d.FirstPagePixels.Height} px)");
            if (d.UnwatchedMilliseconds >= 1000) yield return L.F($"antes estuvo {d.UnwatchedMilliseconds / 1000.0:0.0} s abierto sin mirarse, que no se cuentan");
        }
        else if (d.IsLoaded && !d.OnScreen) yield return L.T("primera página: todavía no se ha mirado");
    }

    private async Task MeasureAsync()
    {
        _report.Text = L.T("Midiendo (1 segundo para la CPU)…");
        var sb = new StringBuilder();
        sb.AppendLine(L.F($"Rendimiento — {DateTime.Now:yyyy-MM-dd HH:mm:ss}  ·  THOR PDF {SecurityWindow.AppVersion}"));
        sb.AppendLine(L.F($"Windows {Environment.OSVersion.Version}  ·  {Environment.ProcessorCount} núcleos lógicos  ·  " +
                      $"RAM total {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024 * 1024.0):0.0} GB"));
        sb.AppendLine();

        sb.AppendLine(L.T("Tiempos:"));
        sb.AppendLine(StartupMilliseconds >= 0 ? L.F($"  • Inicio de THOR hasta ver la ventana: {StartupMilliseconds} ms") : L.T("  • Inicio de THOR: no medido"));
        if (_documents.Count == 0) sb.AppendLine(L.T("  • No hay documentos abiertos (abra uno y vuelva a medir)."));
        foreach (var d in _documents)
        {
            sb.Append(L.F($"  • «{d.Title}»: {d.PageCount} pág."));
            foreach (string part in OpeningParts(d)) sb.Append(" · ").Append(part);
            if (d.RenderCount > 0) sb.Append(L.F($" · dibujo medio {d.AverageRenderMs:0} ms/página ({d.RenderCount} dibujos)"));
            sb.AppendLine();
        }
        sb.AppendLine();

        // Memoria y CPU. El proceso de cada documento lo dice su propio motor: no se deduce del orden ni de lo que consume.
        var processes = new List<(string Name, Process P)> { (L.T("THOR (interfaz)"), Process.GetCurrentProcess()) };
        var engines = Process.GetProcessesByName("ThorPdf.Worker").ToDictionary(p => p.Id);
        var without = new List<string>();
        foreach (var d in _documents)
        {
            if (d.EngineProcessId is { } id && engines.Remove(id, out var own)) processes.Add((L.F($"«{d.Title}» · motor PID {id} · {StateName(d.EngineState)}"), own));
            else without.Add(L.F($"«{d.Title}» · sin motor · {StateName(d.EngineState == DocumentEngine.Active ? DocumentEngine.Stopped : d.EngineState)}")); // se cayó y todavía nadie le pidió nada
        }
        int documentEngines = processes.Count - 1;
        foreach (var (id, other) in engines.OrderBy(e => e.Key)) processes.Add((L.F($"Otro motor (OCR, traductor u otra ventana de THOR) · PID {id}"), other));
        var before = processes.Select(p => SafeCpu(p.P)).ToArray();
        var clock = Stopwatch.StartNew();
        await Task.Delay(1000);
        double elapsed = clock.Elapsed.TotalMilliseconds;
        sb.AppendLine(L.T("Memoria y CPU (CPU = uso medio durante 1 s, 100 % = un núcleo completo):"));
        long totalWs = 0, totalPrivate = 0;
        for (int i = 0; i < processes.Count; i++)
        {
            var (name, p) = processes[i];
            try
            {
                p.Refresh();
                long ws = p.WorkingSet64, priv = p.PrivateMemorySize64;
                totalWs += ws;
                totalPrivate += priv;
                double cpu = (SafeCpu(p) - before[i]) / elapsed * 100;
                sb.AppendLine(L.F($"  • {name}: {Mb(ws)} en uso, {Mb(priv)} privados, CPU {Math.Max(0, cpu):0} %, " +
                              $"CPU total desde que empezó {SafeCpu(p) / 1000:0.0} s"));
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                sb.AppendLine(L.F($"  • {name}: ya terminó o no se puede consultar."));
            }
        }
        foreach (string line in without) sb.AppendLine($"  • {line}");
        sb.AppendLine(L.F($"  • Total: {Mb(totalWs)} en uso, {Mb(totalPrivate)} privados (motores de documentos: {documentEngines}; otros: {processes.Count - 1 - documentEngines})."));
        sb.AppendLine(L.T("    Cada documento usa su propio motor, y en reposo ninguno; el OCR usa otro mientras trabaja y el traductor uno que"));
        sb.AppendLine(L.T("    se cierra tras 5 minutos sin uso."));
        foreach (var (_, p) in processes.Skip(1)) p.Dispose();
        sb.AppendLine();

        sb.AppendLine(L.T("Almacenamiento (carpeta de THOR):"));
        string dir = AppContext.BaseDirectory;
        long ocr = await Task.Run(() => FolderSize(Path.Combine(dir, "ocr")));
        long translator = await Task.Run(() => FolderSize(Path.Combine(dir, "traductor")));
        long all = await Task.Run(() => FolderSize(dir));
        sb.AppendLine($"  • Total: {Mb(all)}");
        sb.AppendLine(L.F($"  • Programa, .NET y motores PDFium/qpdf: {Mb(all - ocr - translator)}"));
        sb.AppendLine(L.F($"  • OCR (Tesseract + idiomas): {Mb(ocr)}"));
        sb.AppendLine(L.F($"  • Traductor (Bergamot + modelos): {Mb(translator)}"));
        sb.AppendLine();
        sb.AppendLine(L.T("Estas mediciones no salen del equipo. Copie el informe para registrarlo en docs/pruebas/registro-pruebas.md."));
        _report.Text = sb.ToString();
    }

    private async Task MemoryTestAsync(Button test, Button measure, Button close)
    {
        if (_memoryTest is null) return;
        var choice = MessageBox.Show(this,
            L.T("La prueba abre el mismo PDF 1, 2, 5 y 10 veces en pestañas, recorre sus páginas y mide la memoria y los tiempos. " +
            "Al terminar cierra esas pestañas (sus documentos abiertos no se tocan). Puede tardar unos minutos.\n\n" +
            "«Sí»: elegir un PDF (por ejemplo, uno muy grande).\n«No»: usar un PDF de prueba de 2.000 páginas que THOR genera y borra al terminar."),
            L.T("Prueba de memoria"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (choice == MessageBoxResult.Cancel) return;
        string? path = null;
        string? generated = null;
        if (choice == MessageBoxResult.Yes)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = L.T("Documentos PDF|*.pdf"), Title = L.T("PDF para la prueba de memoria") };
            if (dialog.ShowDialog(this) != true) return;
            path = dialog.FileName;
        }
        else
        {
            try
            {
                generated = Path.Combine(Path.GetTempPath(), $"THOR-prueba-2000-paginas-{Guid.NewGuid():N}.pdf");
                byte[] pdf = await Task.Run(() => ThorPdf.Core.Pdf.TestDocument.Build(2000));
                await File.WriteAllBytesAsync(generated, pdf);
                path = generated;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _report.Text = L.T("No se pudo crear el PDF de prueba: ") + ex.Message;
                return;
            }
        }

        test.IsEnabled = measure.IsEnabled = close.IsEnabled = false;
        var progress = new Progress<string>(line => { _report.AppendText(line + Environment.NewLine); _report.ScrollToEnd(); });
        _report.Text = "";
        try
        {
            _report.Text = await _memoryTest(path, progress);
        }
        catch (Exception ex)
        {
            _report.AppendText(Environment.NewLine + L.T("La prueba se detuvo: ") + ex.Message);
        }
        finally
        {
            test.IsEnabled = measure.IsEnabled = close.IsEnabled = true;
            if (generated is not null)
            {
                try { File.Delete(generated); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    internal static string StateName(DocumentEngine state) => state switch
    {
        DocumentEngine.Active => L.T("activo"),
        DocumentEngine.Resting => L.T("en reposo"),
        DocumentEngine.Stopped => L.T("detenido"),
        DocumentEngine.Recovering => L.T("recuperándose"),
        _ => L.T("abriendo"),
    };

    /// <summary>El informe que se está mostrando.</summary>
    internal string Report => _report.Text;

    private static double SafeCpu(Process p)
    {
        try { p.Refresh(); return p.TotalProcessorTime.TotalMilliseconds; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { return 0; }
    }

    private static string Mb(long bytes) => $"{bytes / (1024.0 * 1024.0):0} MB";

    private static long FolderSize(string path)
    {
        if (!Directory.Exists(path)) return 0;
        try
        {
            return new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}
