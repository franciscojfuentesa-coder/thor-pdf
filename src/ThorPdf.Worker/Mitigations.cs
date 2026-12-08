using System.Runtime.InteropServices;

namespace ThorPdf.Worker;

/// <summary>
/// Mitigaciones que el trabajador se aplica a sí mismo al iniciar, antes de leer
/// cualquier dato del documento. Cada política se informa al broker.
///
/// No se aplica ACG (código dinámico prohibido) porque el JIT de .NET lo necesita;
/// queda previsto para cuando el trabajador se compile con NativeAOT (ADR-0003).
/// </summary>
internal static class Mitigations
{
    private enum Policy
    {
        StrictHandleCheck = 3,
        ExtensionPointDisable = 6,
        FontDisable = 9,
        ImageLoad = 10,
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool SetProcessMitigationPolicy(Policy policy, ref uint buffer, nuint length);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern uint SetErrorMode(uint mode);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool SetDefaultDllDirectories(uint flags);

    private const uint LOAD_LIBRARY_SEARCH_APPLICATION_DIR = 0x00000200;
    private const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x00000800;
    private const uint SEM_FAILCRITICALERRORS = 0x0001;
    private const uint SEM_NOGPFAULTERRORBOX = 0x0002;

    public static (string[] Applied, string[] Failed) Apply()
    {
        var applied = new List<string>();
        var failed = new List<string>();

        void Try(string name, Func<bool> action)
        {
            bool ok;
            try { ok = action(); } catch { ok = false; }
            (ok ? applied : failed).Add(ok ? name : $"{name} (error {Marshal.GetLastPInvokeError()})");
        }

        // Sin cuadros de diálogo del sistema ante fallos: el broker detecta la caída.
        SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);

        // Las DLL solo se cargan desde la carpeta de la aplicación y System32.
        Try("Búsqueda de DLL restringida", () =>
            SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_APPLICATION_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32));

        // Puntos de extensión heredados (AppInit_DLLs, hooks globales, IME heredados).
        Try("Puntos de extensión desactivados", () => Set(Policy.ExtensionPointDisable, 0b1));

        // Usar un handle inválido termina el proceso en vez de continuar.
        Try("Comprobación estricta de handles", () => Set(Policy.StrictHandleCheck, 0b11));

        // Sin imágenes remotas ni de etiqueta de integridad baja; preferir System32.
        Try("Carga de imágenes restringida", () => Set(Policy.ImageLoad, 0b111));

        // GDI no carga fuentes fuera de la carpeta de fuentes del sistema.
        Try("Fuentes no del sistema bloqueadas", () => Set(Policy.FontDisable, 0b1));

        return (applied.ToArray(), failed.ToArray());
    }

    private static bool Set(Policy policy, uint flags) =>
        SetProcessMitigationPolicy(policy, ref flags, sizeof(uint));
}
