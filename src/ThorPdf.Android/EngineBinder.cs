using System.Runtime.InteropServices;
using Android.OS;
using Android.Runtime;
using Microsoft.Win32.SafeHandles;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;

namespace ThorPdf.Movil;

/// <summary>
/// La puerta del proceso aislado: solo recibe los dos extremos de las tuberías y, cada vez que se abre un documento, un descriptor de solo
/// lectura de ese archivo. Todo lo demás va por el mismo protocolo que en Windows.
/// </summary>
[Register("thorpdf.motor.EngineBinder")]
public sealed class EngineBinder : Binder
{
    internal const int Start = 1, ShareFile = 2, Quit = 3;

    private bool _started;

    public EngineBinder()
    {
    }

    protected override bool OnTransact(int code, Parcel data, Parcel? reply, int flags)
    {
        switch (code)
        {
            case Start when !_started:
                _started = true;
                int input = data.ReadFileDescriptor()!.DetachFd(), output = data.ReadFileDescriptor()!.DetachFd();
                string appFolder = data.ReadString() ?? "", documents = data.ReadString() ?? "";
                new Thread(() => Run(input, output, appFolder, documents), 8 << 20) { Name = "Motor" }.Start();
                reply?.WriteInt(1);
                return true;
            case ShareFile:
                reply?.WriteInt(data.ReadFileDescriptor()!.DetachFd());
                return true;
            case Quit:
                // Llega por otro hilo: también termina un motor que se quedó pegado en un documento. La ventana no puede matarlo, porque tiene otra identidad.
                Process.KillProcess(Process.MyPid());
                return true;
            default:
                return base.OnTransact(code, data, reply, flags);
        }
    }

    private static void Run(int inputFd, int outputFd, string appFolder, string documents)
    {
        try
        {
            // El código compartido pide «pdfium.dll», como en Windows.
            NativeLibrary.SetDllImportResolver(typeof(EngineBinder).Assembly, (name, _, _) => name == "pdfium.dll" ? NativeLibrary.Load("libpdfium.so") : IntPtr.Zero);
            using var input = new FileStream(new SafeFileHandle(inputFd, ownsHandle: true), FileAccess.Read, bufferSize: 0);
            using var output = new FileStream(new SafeFileHandle(outputFd, ownsHandle: true), FileAccess.Write, bufferSize: 0);
            bool isolated = Process.IsIsolated;
            var hello = new WorkerHello(MessageCodec.ProtocolVersion, isolated ? ["Proceso aislado de Android"] : [], isolated ? [] : ["Proceso aislado de Android"]);
            EngineLoop.RunAsync(input, output, hello, () => IsolationSelfTest.Run(isolated, appFolder, documents)).GetAwaiter().GetResult();
        }
        finally
        {
            Process.KillProcess(Process.MyPid()); // un proceso por documento: al terminar no queda nada de él en memoria
        }
    }
}
