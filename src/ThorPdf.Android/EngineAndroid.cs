using System.Runtime.InteropServices;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Worker;

/// <summary>Lo que el motor compartido pide al sistema y en Android se resuelve de otra forma, o todavía no se puede.</summary>
internal sealed partial class PdfEngine
{
    private sealed record DecodedFrame(int Width, int Height, byte[] Bgrx, double DpiX, double DpiY);

    public static byte[] CreatePdfFromImages(ImagesToPdfRequest request) => throw NotYet();

    private static List<DecodedFrame> DecodeFrames(byte[] data, int number) => throw NotYet();

    private static EngineException NotYet() => new(WorkerErrorCode.InvalidRequest, "Esta función todavía no está disponible en Android.");
}

/// <summary>Autoprueba del aislamiento en Android: cada intento que tiene éxito es un fallo de seguridad.</summary>
internal static partial class IsolationSelfTest
{
    public static SelfTestResult Run(bool isolated, string appFolder, string documentFolder) => new(
    [
        $"{(isolated ? "PASA" : "FALLA")}: Proceso con identidad aislada",
        Blocked("Lectura de los archivos de THOR bloqueada", () => Directory.GetFileSystemEntries(appFolder)),
        Blocked("Lectura del almacenamiento compartido bloqueada", () => Directory.GetFileSystemEntries(documentFolder)),
        Blocked("Escritura en la carpeta de THOR bloqueada", () => File.WriteAllBytes(Path.Combine(appFolder, "prueba"), [1])),
        Blocked("Conexión de red bloqueada", OpenSocket),
    ]);

    private static string Blocked(string what, Action attempt)
    {
        try
        {
            attempt();
            return $"FALLA: {what}";
        }
        catch (Exception ex)
        {
            return $"PASA: {what} ({ex.GetType().Name})";
        }
    }

    private static void OpenSocket()
    {
        const int Internet = 2, Stream = 1;
        int socket = SocketOf(Internet, Stream, 0);
        if (socket < 0) throw new UnauthorizedAccessException();
        _ = Close(socket);
    }

    [LibraryImport("libc", EntryPoint = "socket", SetLastError = true)]
    private static partial int SocketOf(int domain, int type, int protocol);

    [LibraryImport("libc", EntryPoint = "close")]
    private static partial int Close(int fd);
}
