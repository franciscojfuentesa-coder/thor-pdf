using System.Windows;
using System.Windows.Threading;
using ThorPdf.App;

namespace ThorPdf.App.Tests;

/// <summary>
/// El hilo de interfaz de las pruebas: WPF admite una sola aplicación por proceso, así que todas la comparten. Una excepción
/// sin controlar en cualquier operación del Dispatcher hace fallar la prueba (en la aplicación mostraría el aviso de error).
/// </summary>
internal static class WpfThread
{
    private static readonly Lazy<Dispatcher> Ui = new(Start);

    public static void Run(Action action, double minutes = 3)
    {
        Exception? failure = null;
        // Un error puede quedar tapado si lo que se hace después para cerrar no termina: se anotan los últimos (solo su texto, para no retener ventanas).
        var errors = new Queue<string>();
        void Note(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e)
        {
            if (Thread.CurrentThread != Ui.Value.Thread) return;
            errors.Enqueue($"{e.Exception.GetType().Name}: {e.Exception.Message}");
            if (errors.Count > 6) errors.Dequeue();
        }
        AppDomain.CurrentDomain.FirstChanceException += Note;
        try { Run(action, minutes, ref failure, errors); }
        finally { AppDomain.CurrentDomain.FirstChanceException -= Note; }
        if (failure is not null) throw new InvalidOperationException(failure.ToString());
    }

    private static void Run(Action action, double minutes, ref Exception? failed, Queue<string> errors)
    {
        Exception? failure = null;
        var operation = Ui.Value.BeginInvoke(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        if (operation.Wait(TimeSpan.FromMinutes(minutes)) != DispatcherOperationStatus.Completed)
        {
            string activity = Activity(errors);
            // Casi siempre es una ventana que espera una respuesta: se dice cuál, y se cierra para que no estorbe a las pruebas que siguen.
            string open = Ui.Value.Invoke(() => string.Join("\n---\n", Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).ToList().Select(Describe)));
            throw new TimeoutException($"La ventana no terminó. Abiertas:\n{open}\n{activity}");
        }
        failed = failure;
    }

    /// <summary>
    /// Qué hace el hilo de la ventana durante dos segundos: si espera a alguien, si hay una ventana modal (aunque no se vea) o si algo se repite sin parar y no deja terminar a
    /// <see cref="Pump"/>, que espera a que no quede nada pendiente.
    /// </summary>
    private static string Activity(Queue<string> errors)
    {
        var ran = new Dictionary<string, int>();
        var name = typeof(DispatcherOperation).GetProperty("Name", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        DispatcherHookEventHandler count = (_, e) =>
        {
            string what = $"{e.Operation.Priority} {(TimerOf(e.Operation) is { } timer ? Owner(timer) : name?.GetValue(e.Operation))}";
            ran[what] = ran.GetValueOrDefault(what) + 1;
        };
        string state = Ui.Value.Invoke(() =>
        {
            Ui.Value.Hooks.OperationStarted += count;
            var windows = Application.Current.Windows.OfType<Window>().Select(w => $"{w.GetType().Name}{(w.IsVisible ? "" : " (no se ve)")}{(w.IsLoaded ? "" : " (sin cargar)")}").GroupBy(w => w).Select(g => $"{g.Count()} × {g.Key}");
            // Esto se atiende dentro de lo que esté esperando: debajo de esta llamada queda dónde se detuvo.
            var stack = Environment.StackTrace.Split('\n').Where(l => l.Contains("ThorPdf", StringComparison.Ordinal) || l.Contains("MessageBox", StringComparison.Ordinal) || l.Contains("ShowDialog", StringComparison.Ordinal));
            return $"Ventana modal: {(System.Windows.Interop.ComponentDispatcher.IsThreadModal ? "sí" : "no")}. Todas: {string.Join(", ", windows)}.\nÚltimos errores: {string.Join(" | ", errors)}\nDónde está:\n{string.Join('\n', stack)}\n";
        });
        Thread.Sleep(2000);
        Ui.Value.Invoke(() => Ui.Value.Hooks.OperationStarted -= count);
        state += Ui.Value.Invoke(() => $" Entrada pendiente: {GetQueueStatus(0x1CFF):X8}.");
        return $"{state} En dos segundos: {(ran.Count == 0 ? "nada" : string.Join("; ", ran.OrderByDescending(r => r.Value).Take(10).Select(r => $"{r.Value} × {r.Key}")))}.";
    }

    /// <summary>Todos los temporizadores de WPF pasan por la misma operación: sin esto no se sabe de quién es el que se repite.</summary>
    private static DispatcherTimer? TimerOf(DispatcherOperation operation) =>
        typeof(DispatcherOperation).GetField("_args", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(operation) as DispatcherTimer;

    private static string Owner(DispatcherTimer timer)
    {
        var ticks = typeof(DispatcherTimer).GetField("Tick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(timer) as Delegate;
        return $"temporizador de {timer.Interval.TotalMilliseconds:0} ms: {string.Join(" + ", ticks?.GetInvocationList().Select(t => $"{t.Method.DeclaringType}.{t.Method.Name}") ?? ["nadie"])}";
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetQueueStatus(uint flags);

    private static string Describe(Window window)
    {
        var text = new List<string> { window.Title };
        if (window is MainWindow) return window.Title;
        Collect(window);
        window.Close();
        return string.Join("\n", text);

        void Collect(DependencyObject at)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(at, i);
                if (child is System.Windows.Controls.TextBlock { Text.Length: > 0 } line) text.Add(line.Text);
                else if (child is System.Windows.Controls.TextBox { Text.Length: > 0 } box) text.Add(box.Text);
                else Collect(child);
            }
        }
    }

    private static Dispatcher Start()
    {
        using var ready = new ManualResetEventSlim();
        Dispatcher dispatcher = null!;
        var thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            // Que la excepción llegue a la prueba, en vez de que alguien la atienda por el camino.
            dispatcher.UnhandledExceptionFilter += (_, e) => e.RequestCatch = false;
            // Al crearse, la aplicación deja pedido su inicio normal (ventana principal, instancia única): aquí se retira,
            // porque cada prueba crea lo que necesita.
            DispatcherHookEventHandler skipStartup = (_, e) => e.Operation.Abort();
            dispatcher.Hooks.OperationPosted += skipStartup;
            var app = new App();
            dispatcher.Hooks.OperationPosted -= skipStartup;
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown; // después: App.xaml pone el suyo, que termina al cerrar la primera ventana
            ResponsiveWindows.Register();
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher;
    }

    /// <summary>Procesa todo lo pendiente del Dispatcher, hasta lo de menor prioridad.</summary>
    public static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.SystemIdle);

    public static void PumpUntil(Func<bool> done, string what = "La ventana no terminó de dibujar.")
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(20)) throw new TimeoutException(what);
            Pump();
            Thread.Sleep(10);
        }
        Pump();
    }

    public static T Wait<T>(Task<T> task)
    {
        Wait((Task)task);
        return task.Result;
    }

    public static void Wait(Task task)
    {
        PumpUntil(() => task.IsCompleted, "Una operación no terminó.");
        task.GetAwaiter().GetResult();
    }
}
