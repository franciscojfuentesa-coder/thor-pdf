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

        var window = new MainWindow();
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
        MessageBox.Show(MainWindow,
            "Se produjo un error inesperado. El documento original no se ha modificado.\n\n" + e.Exception.Message,
            "THOR PDF", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
