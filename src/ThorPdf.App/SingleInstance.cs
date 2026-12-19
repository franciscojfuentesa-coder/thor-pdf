using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace ThorPdf.App;

/// <summary>
/// Una sola ventana de THOR por usuario: si ya hay una abierta, los PDF que se abren con doble clic (o «Abrir con»)
/// se le entregan como pestañas nuevas y esta segunda copia se cierra sin mostrar nada.
/// </summary>
/// <remarks>
/// El aviso viaja por una tubería con nombre local (nunca por red) creada con <see cref="PipeOptions.CurrentUserOnly"/>:
/// solo el mismo usuario de Windows puede conectarse, y el cliente comprueba que el servidor también sea suyo. El
/// nombre incluye el SID del usuario y la carpeta del programa, para que la versión de la Store y una portable de
/// prueba no se mezclen. Lo recibido son solo rutas: se validan (absolutas, .pdf, existentes, como máximo
/// <see cref="MaxPaths"/>) y se abren por el camino normal, con todas sus comprobaciones.
/// </remarks>
internal sealed class SingleInstance : IDisposable
{
    private const int MaxPaths = 64;
    private const int MaxMessageBytes = 64 * 1024;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(3);

    private readonly Mutex _mutex;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Se llama en el hilo del servidor con las rutas ya validadas.</summary>
    public event Action<IReadOnlyList<string>>? FilesReceived;

    private SingleInstance(Mutex mutex, string pipeName)
    {
        _mutex = mutex;
        _pipeName = pipeName;
    }

    /// <summary>
    /// Devuelve la instancia principal (y empieza a escuchar) o <c>null</c> si otra ventana de THOR recibió los
    /// archivos y esta copia debe cerrarse.
    /// </summary>
    public static SingleInstance? Start(IEnumerable<string> args)
    {
        string id = Identity();
        var mutex = new Mutex(initiallyOwned: true, $@"Local\ThorPdf-{id}", out bool createdNew);
        string pipeName = $"ThorPdf-{id}";
        if (!createdNew)
        {
            if (TryForward(pipeName, args))
            {
                mutex.Dispose();
                return null;
            }
            // La otra ventana no respondió (se está cerrando o quedó colgada): esta sigue como una ventana normal,
            // sin servidor propio, para no quedar sin THOR.
            return new SingleInstance(mutex, pipeName) { _listening = false };
        }
        var instance = new SingleInstance(mutex, pipeName);
        instance._listening = true;
        _ = Task.Run(instance.ListenAsync);
        return instance;
    }

    private bool _listening;

    private static string Identity()
    {
        string sid = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        string folder = AppContext.BaseDirectory.TrimEnd('\\', '/').ToUpperInvariant();
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(sid + "|" + folder));
        return Convert.ToHexString(hash, 0, 12);
    }

    private static bool TryForward(string pipeName, IEnumerable<string> args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(ConnectTimeout);
            // Permite que la ventana que ya está abierta pase al frente (Windows lo impide si no se autoriza).
            AllowSetForegroundWindow(AsfwAny);
            var paths = args.Where(a => !string.IsNullOrWhiteSpace(a)).Take(MaxPaths)
                .Select(a => { try { return Path.GetFullPath(a); } catch (Exception) { return null; } })
                .Where(p => p is not null);
            byte[] message = Encoding.UTF8.GetBytes(string.Join('\n', paths));
            if (message.Length > MaxMessageBytes) message = message[..MaxMessageBytes];
            client.Write(message);
            client.Flush();
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(_pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                byte[] buffer = new byte[MaxMessageBytes];
                int total = 0;
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(5));
                    while (total < buffer.Length)
                    {
                        int read = await server.ReadAsync(buffer.AsMemory(total), timeout.Token).ConfigureAwait(false);
                        if (read == 0) break;
                        total += read;
                    }
                }
                FilesReceived?.Invoke(Validate(Encoding.UTF8.GetString(buffer, 0, total)));
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                // Una conexión rota o lenta no detiene el servidor: se espera la siguiente.
                await Task.Delay(200).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Solo rutas absolutas de archivos .pdf que existen, sin repetir y como máximo <see cref="MaxPaths"/>.</summary>
    internal static IReadOnlyList<string> Validate(string message)
    {
        var result = new List<string>();
        foreach (string line in message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (result.Count >= MaxPaths) break;
            if (line.Length > 32_767 || line.IndexOfAny(Path.GetInvalidPathChars()) >= 0) continue;
            if (!Path.IsPathFullyQualified(line)) continue;
            if (!line.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) continue;
            if (!File.Exists(line)) continue;
            if (result.Contains(line, StringComparer.OrdinalIgnoreCase)) continue;
            result.Add(line);
        }
        return result;
    }

    public void Dispose()
    {
        _stop.Cancel();
        if (_listening)
        {
            try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
        }
        _mutex.Dispose();
        _stop.Dispose();
    }

    private const int AsfwAny = -1;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);
}
