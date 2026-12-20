using System.Windows;
using System.Windows.Threading;

namespace ThorPdf.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Una sola ventana: si THOR ya está abierto, le entrega los archivos y esta copia termina sin mostrarse.
        _single = SingleInstance.Start(e.Args);
        if (_single is null)
        {
            Shutdown(0);
            return;
        }

        // Sin informes automáticos: los errores no controlados se muestran al usuario y no salen del equipo.
        DispatcherUnhandledException += OnUnhandled;
        // Todas las ventanas secundarias se ajustan a la pantalla y mantienen los botones visibles.
        ResponsiveWindows.Register();
        // Colores de THOR (claro u oscuro según Windows) antes de crear la ventana.
        ThorTheme.Install(this);

        MainWindow window;
        try
        {
            window = new MainWindow();
        }
        catch (Exception ex)
        {
            ErrorDialog.Show(null, "THOR PDF no pudo iniciar la ventana principal.", ex);
            Shutdown(1);
            return;
        }
        MainWindow = window;
        window.Show();
        _single.FilesReceived += paths => Dispatcher.InvokeAsync(() => window.OpenFromOtherInstance(paths));

        foreach (string arg in e.Args)
        {
            if (arg.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                _ = window.OpenFileAsync(arg);
            }
        }
    }

    private SingleInstance? _single;

    protected override void OnExit(ExitEventArgs e)
    {
        _single?.Dispose();
        base.OnExit(e);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        ErrorDialog.Show(MainWindow, "Se produjo un error inesperado.", e.Exception);
    }
}
