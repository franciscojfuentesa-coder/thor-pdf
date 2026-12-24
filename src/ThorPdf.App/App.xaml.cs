using System.Windows;
using System.Windows.Threading;

namespace ThorPdf.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Prueba de memoria automática (la usa la compilación): ThorPdf.exe --prueba-memoria <pdf|generar-2000> <informe.txt>
        bool memoryTest = e.Args.Length == 3 && e.Args[0] == "--prueba-memoria";

        // Idioma de la interfaz, antes de crear cualquier ventana, comando o aviso.
        Localization.Install();

        // Una sola ventana: si THOR ya está abierto, le entrega los archivos y esta copia termina sin mostrarse.
        _single = SingleInstance.Start(memoryTest ? [] : e.Args);
        if (_single is null)
        {
            Shutdown(0);
            return;
        }

        // Sin informes automáticos: los errores no controlados se muestran al usuario y no salen del equipo.
        DispatcherUnhandledException += OnUnhandled;
        // Todas las ventanas secundarias se ajustan a la pantalla y mantienen los botones visibles.
        ResponsiveWindows.Register();
        // Tema y colores de THOR (los de Windows o los elegidos en Preferencias) antes de crear la ventana.
        ThorTheme.Install(this);
        ViewModels.DocumentViewModel.Reading = Preferences.Reading;

        // Al abrir THOR con un documento, su motor arranca a la vez que la ventana, no después: es lo que más demora de abrir un PDF.
        string[] files = memoryTest ? [] : [.. e.Args.Where(a => a.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))];
        if (files.Length > 0) ThorPdf.App.MainWindow.StartEngineAhead();

        MainWindow window;
        try
        {
            window = new MainWindow();
        }
        catch (Exception ex)
        {
            ErrorDialog.Show(null, L.T("THOR PDF no pudo iniciar la ventana principal."), ex);
            Shutdown(1);
            return;
        }
        MainWindow = window;
        window.Show();
        _single.FilesReceived += paths => Dispatcher.InvokeAsync(() => window.OpenFromOtherInstance(paths));
        if (memoryTest)
        {
            window.Loaded += async (_, _) =>
            {
                int code = await window.RunMemoryTestToFileAsync(e.Args[1], e.Args[2]);
                Shutdown(code);
            };
            return;
        }

        _ = OpenAsync(window, files);
    }

    private static async Task OpenAsync(MainWindow window, string[] files)
    {
        await Task.WhenAll(files.Select(window.OpenFileAsync));
        await ThorPdf.App.MainWindow.DiscardEngineAheadAsync(); // si ninguno se pudo abrir
    }

    /// <summary>Windows se apaga o se reinicia: con cambios sin guardar, se le pide esperar.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        foreach (var window in Windows.OfType<MainWindow>().ToList()) e.Cancel |= !window.AllowSessionEnd();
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
        ErrorDialog.Show(MainWindow, L.T("Se produjo un error inesperado."), e.Exception);
    }
}
