using System.Globalization;
using System.Reflection;
using System.Text;
using ThorPdf.Sandbox;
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

    private readonly Button _run = new() { Content = L.T("Ejecutar autoprueba del aislamiento"), Padding = new Thickness(12, 4, 12, 4) };
    private readonly Button _diagnose = new() { Content = L.T("Diagnóstico"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _copy = new() { Content = L.T("Copiar informe"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };

    internal static string AppVersion =>
        typeof(SecurityWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(SecurityWindow).Assembly.GetName().Version?.ToString() ?? "?";

    public SecurityWindow()
    {
        Title = L.T("Seguridad — THOR PDF");
        System.Windows.Automation.AutomationProperties.SetName(_report, L.T("Informe"));
        Width = 720;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var close = new Button { Content = L.T("Cerrar"), IsCancel = true, MinWidth = 88, Margin = new Thickness(8, 0, 0, 0) };
        _run.Click += async (_, _) => await RunAsync();
        _diagnose.Click += async (_, _) => await DiagnoseAsync();
        _copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(_report.Text); _copy.Content = L.T("Copiado"); }
            catch (System.Runtime.InteropServices.ExternalException) { _copy.Content = L.T("No se pudo copiar"); }
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(_copy);
        buttons.Children.Add(_diagnose);
        buttons.Children.Add(_run);
        buttons.Children.Add(close);

        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(_report);
        Content = root;

        _report.Text =
            L.T("THOR PDF procesa cada documento en un proceso separado (motor de render) con:\n" +
            "  • AppContainer sin capacidades: sin red y sin acceso a sus archivos.\n" +
            "  • Job Object: un solo proceso, memoria limitada, sin escritorio ni portapapeles.\n" +
            "  • Mitigaciones de explotación y carga de DLL restringida.\n" +
            "  • JavaScript, acciones automáticas y formularios activos deshabilitados (PDFium sin V8).\n\n" +
            "La autoprueba inicia un motor y le pide intentar leer su carpeta Documentos, escribir en la carpeta pública,\n" +
            "conectarse a Internet y crear un proceso. Cada intento debe fallar (PASA).\n" +
            "No se envía ningún dato fuera del equipo.");
    }

    private static void AppendHeader(StringBuilder sb, string title)
    {
        var inv = CultureInfo.InvariantCulture;
        sb.AppendLine(inv, $"{title} — {DateTime.Now:yyyy-MM-dd HH:mm:ss}  ·  THOR PDF {AppVersion}");
        sb.AppendLine(L.F($"Windows {Environment.OSVersion.Version}  ·  {(Environment.Is64BitProcess ? "x64" : "x86")}  ·  usuario {Environment.UserName}"));
    }

    /// <summary>
    /// Arranca el motor con distintas capas de aislamiento, de menos a más, para identificar cuál impide
    /// que inicie. Las configuraciones reducidas solo se usan aquí, sin abrir ningún documento.
    /// </summary>
    private async Task DiagnoseAsync()
    {
        _run.IsEnabled = _diagnose.IsEnabled = false;
        var sb = new StringBuilder();
        AppendHeader(sb, L.T("Diagnóstico del motor"));
        sb.AppendLine(L.T("Se inicia el motor sin documento con distintas capas de aislamiento:"));
        sb.AppendLine();
        _report.Text = sb.ToString();

        var steps = new (string Name, bool AppContainer, bool Creation, bool Self, bool Job, bool NoChildren)[]
        {
            (L.T("0. Proceso simple: sin ninguna restricción"), false, false, false, false, false),
            (L.T("1. Solo Job Object y sin procesos hijo"), false, false, false, true, true),
            (L.T("2. + mitigaciones de creación"), false, true, false, true, true),
            (L.T("3. + automitigaciones del motor"), false, true, true, true, true),
            (L.T("4. AppContainer, sin mitigaciones"), true, false, false, true, true),
            (L.T("5. Configuración completa (la normal)"), true, true, true, true, true),
        };

        foreach (var step in steps)
        {
            var options = new SandboxOptions
            {
                UseAppContainer = step.AppContainer,
                CreationMitigations = step.Creation,
                UseJob = step.Job,
                RestrictChildProcesses = step.NoChildren,
                MemoryLimitBytes = ThorPdf.Core.Limits.WorkerMemoryLimitBytes,
            };
            RenderClient? client = null;
            try
            {
                client = await RenderClient.StartAsync(null, options, step.Self, CancellationToken.None);
                sb.AppendLine("  OK    " + step.Name);
            }
            catch (Exception ex)
            {
                sb.AppendLine(L.T("  FALLA ") + step.Name);
                sb.AppendLine("        " + ex.GetType().Name + ": " + L.M(ex.Message));
                if (ex.InnerException is { } inner) sb.AppendLine(L.T("        causa: ") + inner.GetType().Name + ": " + L.M(inner.Message));
            }
            finally
            {
                if (client is not null) await client.DisposeAsync();
            }
            _report.Text = sb.ToString();
        }

        sb.AppendLine();
        sb.AppendLine(L.T("Pulse «Copiar informe» y péguelo en la conversación de desarrollo."));
        _report.Text = sb.ToString();
        _run.IsEnabled = _diagnose.IsEnabled = true;
    }

    private async Task RunAsync()
    {
        _run.IsEnabled = false;
        var sb = new StringBuilder();
        AppendHeader(sb, L.T("Autoprueba"));
        sb.AppendLine();
        _report.Text = sb + L.T("Iniciando motor…");

        RenderClient? client = null;
        try
        {
            string probe = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            client = await RenderClient.StartAsync(probe, CancellationToken.None);

            sb.AppendLine(L.T("Aislamiento del proceso:"));
            foreach (var n in client.IsolationNotes) sb.AppendLine("  • " + L.M(n));
            sb.AppendLine(L.T("Mitigaciones aplicadas por el motor:"));
            foreach (var m in client.Hello.AppliedMitigations) sb.AppendLine("  • " + L.M(m));
            foreach (var m in client.Hello.FailedMitigations) sb.AppendLine(L.T("  ✗ No aplicada: ") + L.M(m));
            sb.AppendLine();
            sb.AppendLine(L.T("Pruebas desde dentro del motor:"));
            var checks = await client.RunSelfTestAsync(CancellationToken.None);
            foreach (var c in checks) sb.AppendLine("  " + L.M(c));

            int failures = checks.Count(c => c.StartsWith("FALLA", StringComparison.Ordinal));
            int total = checks.Count(c => c.StartsWith("FALLA", StringComparison.Ordinal) || c.StartsWith("PASA", StringComparison.Ordinal));
            sb.AppendLine();
            sb.AppendLine(failures == 0
                ? L.F($"RESULTADO: {total} de {total} pruebas superadas.")
                : L.F($"RESULTADO: {failures} prueba(s) FALLARON. El aislamiento no es efectivo en este equipo."));
            sb.AppendLine(L.T("Copie este informe en docs/pruebas/registro-pruebas.md para dejar constancia."));
        }
        catch (Exception ex)
        {
            sb.AppendLine(L.T("ERROR: no se pudo completar la autoprueba."));
            sb.AppendLine(ex.GetType().Name + ": " + L.M(ex.Message));
            if (ex.InnerException is { } inner) sb.AppendLine(L.T("  causa: ") + inner.GetType().Name + ": " + L.M(inner.Message));
        }
        finally
        {
            if (client is not null) await client.DisposeAsync();
            _report.Text = sb.ToString();
            _run.IsEnabled = true;
        }
    }
}
