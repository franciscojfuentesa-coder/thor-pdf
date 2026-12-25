using Android.Content;
using Android.OS;
using Microsoft.Win32.SafeHandles;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Object = Java.Lang.Object;

namespace ThorPdf.Movil;

/// <summary>El motor se detuvo o dejó de responder.</summary>
public sealed class EngineStoppedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>El motor rechazó el pedido.</summary>
public sealed class EngineRefusedException(WorkerErrorCode code, string message) : Exception(message)
{
    public WorkerErrorCode Code { get; } = code;
}

/// <summary>
/// El lado de la ventana: arranca un motor aislado para un documento y le hace los pedidos, de a uno. Todo lo que responde se valida igual que
/// en Windows (<see cref="MessageCodec"/>): el motor lee archivos ajenos y no se le cree.
/// </summary>
internal sealed class EngineLink : IDisposable
{
    private static int s_count;

    private readonly Context _context;
    private readonly Connection _connection;
    private readonly SemaphoreSlim _turn = new(1, 1);
    private FileStream? _toEngine, _fromEngine;
    private IBinder? _engine;
    private bool _disposed;

    private EngineLink(Context context)
    {
        _context = context;
        _connection = new Connection(this);
    }

    public bool Stopped { get; private set; }

    public WorkerHello? Hello { get; private set; }

    public static async Task<EngineLink> StartAsync(Context context)
    {
        var link = new EngineLink(context.ApplicationContext!);
        try
        {
            await link.ConnectAsync().WaitAsync(Limits.RequestTimeout);
            return link;
        }
        catch (Exception ex)
        {
            link.Dispose();
            throw ex as EngineStoppedException ?? new EngineStoppedException(L.T("El motor aislado no pudo iniciarse."), ex);
        }
    }

    private async Task ConnectAsync()
    {
        var intent = new Intent().SetClassName(_context, "thorpdf.motor.EngineService");
        // Cada documento, en su propio proceso. Con las opciones de Android 10: la variante nueva (BindServiceFlags) no existe ahí y en Android 15 lanza «Not implemented».
        if (!_context.BindIsolatedService(intent, (int)(Bind.AutoCreate | Bind.Important), $"documento{Interlocked.Increment(ref s_count)}",
                _context.MainExecutor!, _connection)) throw new EngineStoppedException(L.T("El motor aislado no pudo iniciarse."));
        _engine = await _connection.Connected.Task;

        ParcelFileDescriptor[] requests = ParcelFileDescriptor.CreatePipe()!, replies = ParcelFileDescriptor.CreatePipe()!;
        _toEngine = new FileStream(new SafeFileHandle(requests[1].DetachFd(), ownsHandle: true), FileAccess.Write, bufferSize: 0);
        _fromEngine = new FileStream(new SafeFileHandle(replies[0].DetachFd(), ownsHandle: true), FileAccess.Read, bufferSize: 0);
        Transact(EngineBinder.Start, data =>
        {
            data.WriteFileDescriptor(requests[0].FileDescriptor!);
            data.WriteFileDescriptor(replies[1].FileDescriptor!);
            data.WriteString(_context.DataDir?.AbsolutePath);
            data.WriteString(Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath);
        });
        requests[0].Close(); // solo el motor queda con sus extremos: si se detiene, la lectura termina en vez de esperar para siempre
        replies[1].Close();

        var frame = await FrameIO.ReadAsync(_fromEngine, Limits.MaxResponsePayloadBytes, CancellationToken.None);
        if (frame is not { Type: MessageType.Hello } hello) throw new EngineStoppedException(L.T("El motor aislado no pudo iniciarse."));
        Hello = MessageCodec.DecodeHello(hello.Payload);
        if (Hello.ProtocolVersion != MessageCodec.ProtocolVersion || Hello.FailedMitigations.Length > 0) throw new EngineStoppedException(L.T("El motor aislado no pudo iniciarse."));
    }

    private int Transact(int code, Action<Parcel> fill)
    {
        Parcel data = Parcel.Obtain()!, reply = Parcel.Obtain()!;
        try
        {
            fill(data);
            if (_engine is null || !_engine.Transact(code, data, reply, 0)) throw new EngineStoppedException(Gone);
            return reply.ReadInt();
        }
        catch (RemoteException ex)
        {
            throw new EngineStoppedException(Gone, ex);
        }
        finally
        {
            data.Recycle();
            reply.Recycle();
        }
    }

    private static string Gone => L.T("El motor aislado se detuvo.");

    /// <summary>Abre el documento. El motor recibe un descriptor de ese único archivo: no puede abrir otro.</summary>
    public async Task<DocumentInfo> OpenAsync(ParcelFileDescriptor file, long length, string? password)
    {
        int handle = Transact(EngineBinder.ShareFile, data => data.WriteFileDescriptor(file.FileDescriptor!));
        byte[] request = MessageCodec.Encode(new OpenFileHandleRequest(handle, length, password));
        try
        {
            return MessageCodec.DecodeDocumentInfo(await AskAsync(MessageType.OpenFileHandle, request, MessageType.DocumentInfo, Limits.OpenTimeout));
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(request); // puede llevar la contraseña
        }
    }

    /// <summary>La página dibujada. Los píxeles son de un búfer que hay que devolver con <see cref="PayloadPool.Return"/>.</summary>
    public async Task<PageBitmap> RenderAsync(RenderPageRequest request) =>
        MessageCodec.DecodePageBitmap(await AskAsync(MessageType.RenderPage, MessageCodec.Encode(request), MessageType.PageBitmap, Limits.RequestTimeout), request);

    public async Task<SearchHits> SearchAsync(SearchPageRequest request) =>
        MessageCodec.DecodeSearchHits(await AskAsync(MessageType.SearchPage, MessageCodec.Encode(request), MessageType.SearchHits, Limits.RequestTimeout));

    public async Task<DocumentOutline> OutlineAsync(int pages) => MessageCodec.DecodeOutline(await AskAsync(MessageType.GetOutline, [], MessageType.Outline, Limits.RequestTimeout), pages);

    public async Task<PageLinks> LinksAsync(int page, int pages) =>
        MessageCodec.DecodePageLinks(await AskAsync(MessageType.GetLinks, MessageCodec.EncodeIndex(page), MessageType.PageLinks, Limits.RequestTimeout), pages);

    public async Task<TextSelection> SelectAsync(SelectTextRequest request) =>
        MessageCodec.DecodeTextSelection(await AskAsync(MessageType.SelectText, MessageCodec.Encode(request), MessageType.TextSelection, Limits.RequestTimeout));

    public async Task<PageLayout> LayoutAsync(int page) =>
        MessageCodec.DecodePageLayout(await AskAsync(MessageType.GetPageLayout, MessageCodec.Encode(new ExtractTextRequest(page)), MessageType.PageLayout, Limits.RequestTimeout));

    public async Task<SelfTestResult> SelfTestAsync() => MessageCodec.DecodeSelfTest(await AskAsync(MessageType.SelfTest, [], MessageType.SelfTestResult, Limits.RequestTimeout));

    private async Task<byte[]> AskAsync(MessageType type, byte[] payload, MessageType expected, TimeSpan timeout)
    {
        await _turn.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Stopped || _disposed || _toEngine is null || _fromEngine is null) throw new EngineStoppedException(Gone);
            (MessageType Type, byte[] Payload)? reply;
            try
            {
                var (to, from) = (_toEngine, _fromEngine);
                reply = await Task.Run(async () =>
                {
                    await FrameIO.WriteAsync(to, type, payload, CancellationToken.None).ConfigureAwait(false);
                    return await FrameIO.ReadAsync(from, Limits.MaxResponsePayloadBytes, CancellationToken.None).ConfigureAwait(false);
                }).WaitAsync(timeout).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or ProtocolException or ObjectDisposedException)
            {
                Stop();
                throw new EngineStoppedException(Gone, ex);
            }
            if (reply is not { } answer)
            {
                Stop();
                throw new EngineStoppedException(Gone);
            }
            if (answer.Type == MessageType.Error)
            {
                var error = MessageCodec.DecodeError(answer.Payload);
                throw new EngineRefusedException(error.Code, L.M(error.Message));
            }
            if (answer.Type != expected)
            {
                Stop();
                throw new EngineStoppedException(Gone);
            }
            return answer.Payload;
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Termina el proceso del motor, aunque esté pegado. Sin esperar respuesta. Las pruebas lo usan para simular una caída.</summary>
    internal void Quit()
    {
        var data = Parcel.Obtain()!;
        try
        {
            _engine?.Transact(EngineBinder.Quit, data, null, TransactionFlags.Oneway);
        }
        catch (RemoteException)
        {
            // Ya no estaba.
        }
        finally
        {
            data.Recycle();
        }
    }

    /// <summary>Un motor que falló no se vuelve a usar: se suelta, y Android termina su proceso.</summary>
    private void Stop()
    {
        if (Stopped) return;
        Stopped = true;
        Release();
    }

    private void Release()
    {
        try
        {
            _context.UnbindService(_connection);
        }
        catch (Java.Lang.IllegalArgumentException)
        {
            // Ya se había soltado.
        }
        Quit();
        // Al cerrar su entrada, el motor sale solo; la lectura de aquí termina cuando él ya no está.
        _toEngine?.Dispose();
        _fromEngine?.Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!Stopped) Release();
        Stopped = true;
    }

    private sealed class Connection(EngineLink link) : Object, IServiceConnection
    {
        public TaskCompletionSource<IBinder> Connected { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void OnServiceConnected(ComponentName? name, IBinder? service)
        {
            // Android arranca otro proceso cuando el anterior cae, pero vacío: el documento se vuelve a abrir en un motor nuevo.
            if (service is not null) Connected.TrySetResult(service);
        }

        public void OnServiceDisconnected(ComponentName? name) => link.Stop();

        public void OnBindingDied(ComponentName? name) => link.Stop();

        public void OnNullBinding(ComponentName? name) => Connected.TrySetException(new EngineStoppedException(Gone));
    }
}
