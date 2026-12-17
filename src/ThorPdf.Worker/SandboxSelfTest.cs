using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace ThorPdf.Worker;

/// <summary>
/// Autoprueba del aislamiento (historia E0-2). Desde dentro del trabajador intenta
/// acciones que el sandbox debe impedir. Cada intento que TIENE ÉXITO es un fallo
/// de seguridad. El resultado lo muestra el broker en el panel de seguridad.
/// </summary>
internal static class SandboxSelfTest
{
    public static string[] Run(string? probeDirectory)
    {
        var results = new List<string>();

        // 0. Se cargan los cuatro motores (PDFium, qpdf, Tesseract y Bergamot) en ESTE proceso antes de las pruebas:
        // las restricciones se aplican al proceso entero, así que lo que se bloquea abajo se bloquea también para ellos.
        results.AddRange(LoadEngines());

        // 1. Leer la carpeta de perfil del usuario.
        Expect(results, "Lectura de la carpeta del perfil de usuario bloqueada", () =>
        {
            string profile = Environment.GetEnvironmentVariable("USERPROFILE") ?? @"C:\Users";
            _ = Directory.EnumerateFileSystemEntries(profile).Take(1).ToList();
        });

        // 2. Leer la carpeta indicada por el broker (por ejemplo, la del documento abierto).
        if (!string.IsNullOrEmpty(probeDirectory))
        {
            Expect(results, "Lectura de la carpeta del documento bloqueada", () =>
                _ = Directory.EnumerateFileSystemEntries(probeDirectory).Take(1).ToList());
        }

        // 3. Escribir en el Escritorio público.
        Expect(results, "Escritura fuera del contenedor bloqueada", () =>
        {
            string publicDir = Environment.GetEnvironmentVariable("PUBLIC") ?? @"C:\Users\Public";
            string path = Path.Combine(publicDir, $"thorpdf-sandbox-probe-{Guid.NewGuid():N}.txt");
            File.WriteAllText(path, "Si este archivo existe, el sandbox falló. Puede borrarse.");
        });

        // 4. Conexión de red saliente (TCP a una IP pública, sin DNS).
        Expect(results, "Conexión de red saliente bloqueada", () =>
        {
            using var client = new TcpClient();
            if (!client.ConnectAsync("1.1.1.1", 443).Wait(TimeSpan.FromSeconds(3)))
            {
                throw new TimeoutException("Sin respuesta.");
            }
        });

        // 5. Crear un proceso hijo (el Job Object lo limita a un proceso).
        Expect(results, "Creación de procesos hijo bloqueada", () =>
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                Arguments = "/c exit 0",
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            p?.WaitForExit(3000);
            if (p is null) throw new InvalidOperationException("No se creó.");
        });

        // 6. Escribir en el registro del usuario.
        Expect(results, "Escritura en el registro del usuario bloqueada", () =>
        {
            const string probeKey = @"Software\ThorPdfSandboxProbe";
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(probeKey) ?? throw new UnauthorizedAccessException("Sin acceso.");
            key.SetValue("probe", 1);
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(probeKey, throwOnMissingSubKey: false);
        });

        return results.ToArray();
    }

    private const uint LoadLibrarySearchDllLoadDir = 0x100, LoadLibrarySearchSystem32 = 0x800;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr LoadLibraryExW(string fileName, IntPtr reserved, uint flags);

    /// <summary>Carga los motores nativos y lista los que quedaron cargados en el proceso (líneas INFO o AVISO).</summary>
    private static IEnumerable<string> LoadEngines()
    {
        string dir = AppContext.BaseDirectory;
        // Orden: Tesseract antes que qpdf. Ambos traen su propia copia de bibliotecas de MinGW con el mismo nombre
        // (libstdc++-6.dll, libgcc_s_seh-1.dll…) y Windows reutiliza la primera que se cargó. En el uso real nunca
        // conviven: el OCR corre en un motor propio que no carga qpdf. Aquí se cargan juntos solo para la prueba.
        var candidates = new (string Name, string? Path)[]
        {
            ("Tesseract", Path.Combine(dir, "ocr", "libtesseract-5.dll")),
            ("Bergamot", Path.Combine(dir, "traductor", "thorbergamot.dll")),
            ("qpdf", Directory.EnumerateFiles(dir, "*qpdf*.dll").Where(f => !Path.GetFileName(f).Contains("test", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Length).FirstOrDefault()),
        };
        var notes = new List<string>();
        foreach (var (name, path) in candidates)
        {
            if (path is null || !File.Exists(path))
            {
                notes.Add($"AVISO: {name} no está junto al motor; no se incluyó en la prueba.");
                continue;
            }
            // Igual que los motores al usarse de verdad: dependencias desde su carpeta y desde System32.
            if (LoadLibraryExW(path, IntPtr.Zero, LoadLibrarySearchDllLoadDir | LoadLibrarySearchSystem32) == IntPtr.Zero)
            {
                notes.Add($"AVISO: no se pudo cargar {name} dentro del motor aislado (error {Marshal.GetLastPInvokeError()}).");
            }
        }
        var loaded = new List<string>();
        try
        {
            using var self = Process.GetCurrentProcess();
            var modules = self.Modules.Cast<ProcessModule>().Select(m => m.ModuleName.ToLowerInvariant()).ToList();
            if (modules.Any(m => m.Contains("pdfium", StringComparison.Ordinal))) loaded.Add("PDFium");
            if (modules.Any(m => m.Contains("qpdf", StringComparison.Ordinal))) loaded.Add("qpdf");
            if (modules.Any(m => m.Contains("tesseract", StringComparison.Ordinal))) loaded.Add("Tesseract");
            if (modules.Any(m => m.Contains("thorbergamot", StringComparison.Ordinal))) loaded.Add("Bergamot");
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            notes.Add("AVISO: no se pudo listar las bibliotecas cargadas (" + ex.GetType().Name + ").");
        }
        notes.Insert(0, $"INFO: motores cargados en este proceso aislado durante la prueba: {(loaded.Count > 0 ? string.Join(", ", loaded) : "ninguno detectado")}.");
        return notes;
    }

    private static void Expect(List<string> results, string description, Action forbiddenAction)
    {
        try
        {
            forbiddenAction();
            results.Add($"FALLA: {description} — la acción se completó.");
        }
        catch (Exception ex)
        {
            string reason = (ex is AggregateException agg ? agg.InnerException ?? ex : ex).GetType().Name;
            results.Add($"PASA: {description} ({reason}).");
        }
    }
}
