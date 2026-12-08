using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ThorPdf.App.Engine;

namespace ThorPdf.App;

/// <summary>
/// Panel de seguridad: muestra cómo está aislado el motor y ejecuta la autoprueba E0-2,
/// que intenta desde dentro del motor acciones que el sandbox debe bloquear.
/// </summary>
public sealed class SecurityWindow : Window
{
    private readonly TextBox _report = new()
    {
        IsReadOnly = true,
        TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        FontFamily = new FontFamily("Consolas, Cascadia Mono, Courier New"),
        MinHeight = 320,
    };

    private readonly Button _run = new() { Content = "Ejecutar autoprueba del aislamiento", Padding = new Thickness(12, 4, 12, 4) };

    public SecurityWindow()
    {
        Title = "Seguridad — THOR PDF";
        Width = 720;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var close = new Button { Content = "Cerrar", IsCancel = true, MinWidth = 88, Margin = new Thickness(8, 0, 0, 0) };
        _run.Click += async (_, _) => await RunAsync();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(_run);
        buttons.Children.Add(close);

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(_report);
        Content = root;

        _report.Text =
            "THOR PDF procesa cada documento en un proceso separado (motor de render) con:\n" +
            "  • AppContainer sin capacidades: sin red y sin acceso a sus archivos.\n" +
            "  • Job Object: un solo proceso, memoria limitada, sin escritorio ni portapapeles.\n" +
            "  • Mitigaciones de explotación y carga de DLL restringida.\n" +
            "  • JavaScript, acciones automáticas y formularios activos deshabilitados (PDFium sin V8).\n\n" +
            "La autoprueba inicia un motor y le pide intentar leer su carpeta Documentos, escribir en la carpeta pública,\n" +
            "conectarse a Internet y crear un proceso. Cada intento debe fallar (PASA).\n" +
            "No se envía ningún dato fuera del equipo.";
    }

    private async Task RunAsync()
    {
        _run.IsEnabled = false;
        var sb = new StringBuilder();
        sb.AppendLine($"Autoprueba — {DateTime.Now:yyyy-MM-dd HH:mm:ss}  ·  THOR PDF {typeof(SecurityWindow).Assembly.GetName().Version}");
        sb.AppendLine($"Windows {Environment.OSVersion.Version}  ·  {(Environment.Is64BitProcess ? "x64" : "x86")}");
        sb.AppendLine();
        _report.Text = sb + "Iniciando motor…";

        RenderClient? client = null;
        try
        {
            string probe = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            client = await RenderClient.StartAsync(probe, CancellationToken.None);

            sb.AppendLine("Aislamiento del proceso:");
            foreach (var n in client.IsolationNotes) sb.AppendLine("  • " + n);
            sb.AppendLine("Mitigaciones aplicadas por el motor:");
            foreach (var m in client.Hello.AppliedMitigations) sb.AppendLine("  • " + m);
            foreach (var m in client.Hello.FailedMitigations) sb.AppendLine("  ✗ No aplicada: " + m);
            sb.AppendLine();
            sb.AppendLine("Pruebas desde dentro del motor:");
            var checks = await client.RunSelfTestAsync(CancellationToken.None);
            foreach (var c in checks) sb.AppendLine("  " + c);

            int failures = checks.Count(c => c.StartsWith("FALLA", StringComparison.Ordinal));
            sb.AppendLine();
            sb.AppendLine(failures == 0
                ? $"RESULTADO: {checks.Length} de {checks.Length} pruebas superadas."
                : $"RESULTADO: {failures} prueba(s) FALLARON. El aislamiento no es efectivo en este equipo.");
            sb.AppendLine("Copie este informe en docs/pruebas/registro-alfa2.md para dejar constancia.");
        }
        catch (Exception ex)
        {
            sb.AppendLine("ERROR: no se pudo completar la autoprueba.");
            sb.AppendLine(ex.GetType().Name + ": " + ex.Message);
            if (ex.InnerException is { } inner) sb.AppendLine("  causa: " + inner.GetType().Name + ": " + inner.Message);
        }
        finally
        {
            if (client is not null) await client.DisposeAsync();
            _report.Text = sb.ToString();
            _run.IsEnabled = true;
        }
    }
}
