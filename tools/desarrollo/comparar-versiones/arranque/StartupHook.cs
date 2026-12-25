using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;

/// <summary>
/// Mide el arranque de cualquier versión de THOR sin modificarla: .NET carga este código antes que el programa (DOTNET_STARTUP_HOOKS) y desde otro hilo
/// se anota cuándo se ve la ventana, cuándo atiende y cuándo se ve la página. No forma parte del programa.
/// </summary>
internal static class StartupHook
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    public static void Initialize()
    {
        string? output = Environment.GetEnvironmentVariable("THOR_ARRANQUE"), second = Environment.GetEnvironmentVariable("THOR_ARRANQUE_SEGUNDO");
        bool opens = Environment.GetCommandLineArgs().Length > 1;
        // Los motores que inicie THOR no deben cargarlo.
        foreach (string name in new[] { "DOTNET_STARTUP_HOOKS", "THOR_ARRANQUE", "THOR_ARRANQUE_SEGUNDO" }) Environment.SetEnvironmentVariable(name, null);
        if (output is null) return;
        DateTime start;
        using (var self = Process.GetCurrentProcess()) start = self.StartTime;
        double Now() => (DateTime.Now - start).TotalMilliseconds;
        double managed = Now();
        new Thread(() =>
        {
            var values = new List<string>();
            void Add(string name, double value) => values.Add($"{name}={value.ToString("0.#", CultureInfo.InvariantCulture)}");
            try
            {
                Add("codigo_ms", managed);
                while (!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "PresentationFramework")) Thread.Sleep(5);
                Watch(Now, Add, opens, second);
            }
            catch (Exception ex)
            {
                File.WriteAllText(output + ".error", ex.ToString());
            }
            File.WriteAllText(output, string.Join(';', values));
            Environment.Exit(0);
        }) { IsBackground = true }.Start();
    }

    private static void Watch(Func<double> now, Action<string, double> add, bool opens, string? second)
    {
        var limit = Stopwatch.StartNew();
        void Until(Func<bool> done)
        {
            while (!done())
            {
                if (limit.Elapsed > TimeSpan.FromSeconds(60)) throw new TimeoutException();
                Thread.Sleep(4);
            }
        }
        Until(() => Application.Current is not null);
        var app = Application.Current;
        var measured = app.GetType().Assembly.GetType("ThorPdf.App.PerformanceWindow")!.GetProperty("StartupMilliseconds")!;
        Until(() => (long)measured.GetValue(null)! >= 0);
        add("ventana_ms", (long)measured.GetValue(null)!);
        T Ask<T>(Func<T> question, DispatcherPriority priority = DispatcherPriority.Send) => app.Dispatcher.Invoke(question, priority);
        Ask(() => 0, DispatcherPriority.Input);
        add("atiende_ms", now());
        var window = Ask(() => app.MainWindow);
        var documents = (IList)window.GetType().GetField("_documents", All)!.GetValue(window)!;
        bool Shown(int index) => Ask(() =>
        {
            if (documents.Count <= index) return false;
            object doc = documents[index]!;
            var pages = (IList)doc.GetType().GetProperty("Pages")!.GetValue(doc)!;
            return pages.Count > 0 && pages[0]!.GetType().GetProperty("Image")!.GetValue(pages[0]) is not null;
        });
        (long Read, long Engine, long Parse) Detail(int index) => Ask(() => ((long, long, long))documents[index]!.GetType().GetProperty("OpenDetail")!.GetValue(documents[index])!);
        if (opens)
        {
            Until(() => Shown(0));
            Ask(() => 0, DispatcherPriority.Loaded); // ya dibujada
            add("pagina_ms", now());
            var (read, engine, parse) = Detail(0);
            add("lectura_ms", read);
            add("motor_ms", engine);
            add("analisis_ms", parse);
        }
        if (second is not null)
        {
            Thread.Sleep(1000);
            var clock = Stopwatch.StartNew();
            int index = Ask(() => documents.Count);
            _ = Ask(() => window.GetType().GetMethod("OpenFileAsync", [typeof(string)])!.Invoke(window, [second]));
            Until(() => Shown(index));
            Ask(() => 0, DispatcherPriority.Loaded);
            add("otro_ms", clock.Elapsed.TotalMilliseconds);
            var (read, engine, parse) = Detail(index);
            add("otro_lectura_ms", read);
            add("otro_motor_ms", engine);
            add("otro_analisis_ms", parse);
        }
        using var self = Process.GetCurrentProcess();
        add("cpu_ms", self.TotalProcessorTime.TotalMilliseconds);
        add("privada_mb", self.PrivateMemorySize64 / 1048576.0);
    }
}
