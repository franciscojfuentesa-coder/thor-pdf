using System.Windows;
using System.Windows.Threading;

namespace ThorPdf.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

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

        foreach (string arg in e.Args)
        {
            if (arg.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                _ = window.OpenFileAsync(arg);
            }
        }
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        ErrorDialog.Show(MainWindow, "Se produjo un error inesperado.", e.Exception);
    }
}
