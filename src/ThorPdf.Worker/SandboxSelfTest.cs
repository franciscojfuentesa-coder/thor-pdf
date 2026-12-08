using System.Diagnostics;
using System.Net.Sockets;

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

        return results.ToArray();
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
