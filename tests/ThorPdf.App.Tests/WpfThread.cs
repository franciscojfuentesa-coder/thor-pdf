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
        var operation = Ui.Value.BeginInvoke(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        if (operation.Wait(TimeSpan.FromMinutes(minutes)) != DispatcherOperationStatus.Completed) throw new TimeoutException("La ventana no terminó.");
        if (failure is not null) throw new InvalidOperationException(failure.ToString());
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

    public static void Wait(Task task)
    {
        PumpUntil(() => task.IsCompleted, "Una operación no terminó.");
        task.GetAwaiter().GetResult();
    }
}
