using Android.Content;
using Android.Graphics;
using Android.OS;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Movil;

/// <summary>
/// Un documento abierto con su motor. Si el motor cae, se arranca otro y se vuelve a abrir el mismo archivo: quien lee apenas lo nota. Un
/// documento que lo hace caer una y otra vez se abandona.
/// </summary>
internal sealed class OpenedPdf : IDisposable
{
    private const int MaxRestarts = 3;

    private readonly Context _context;
    private readonly ParcelFileDescriptor _file;
    private readonly long _length;
    private readonly string? _password;
    private readonly SemaphoreSlim _starting = new(1, 1);
    private EngineLink? _engine;
    private int _restarts;
    private bool _resting;
    private bool _disposed;

    private OpenedPdf(Context context, ParcelFileDescriptor file, long length, string? password, EngineLink engine, DocumentInfo info, string title)
    {
        (_context, _file, _length, _password, _engine, Info, Title) = (context, file, length, password, engine, info, title);
    }

    public DocumentInfo Info { get; }
    public string Title { get; }
    internal EngineLink? Engine => _engine;
    internal int Restarts => _restarts;

    /// <summary>Está a la vista y no se cerró: se le puede pedir otra página.</summary>
    public bool Available => !_disposed && !_resting;

    /// <summary>Por qué se detuvo el motor la última vez, y con qué pedido. Solo para las pruebas: no se guarda ni se muestra.</summary>
    internal string LastStop { get; private set; } = "";

    /// <param name="file">Pasa a ser de este objeto solo si se abre: si falla, sigue siendo de quien llama (para pedir la contraseña y reintentar).</param>
    public static async Task<OpenedPdf> OpenAsync(Context context, ParcelFileDescriptor file, string title, string? password)
    {
        long length = file.StatSize;
        if (length <= 0) throw new InvalidDataException(L.T("El archivo está vacío o no se puede leer por partes."));
        if (length > Limits.MaxDocumentBytes) throw new InvalidDataException(L.F($"El archivo supera el máximo de {Limits.MaxDocumentBytes >> 20} MB."));
        var engine = await EngineLink.StartAsync(context);
        try
        {
            var info = await engine.OpenAsync(file, length, password);
            if (info.PageCount < 1) throw new InvalidDataException(L.T("El documento no tiene páginas."));
            return new OpenedPdf(context, file, length, password, engine, info, title);
        }
        catch
        {
            engine.Dispose();
            throw;
        }
    }

    /// <summary>Una página dibujada, o null si se cerró el documento mientras tanto.</summary>
    public Task<Bitmap?> RenderAsync(int page, int width, int height, ReadingMode mode) =>
        AskAsync(async engine =>
        {
            var drawn = await engine.RenderAsync(new RenderPageRequest(page, width, height, 0, mode));
            return await Task.Run(() => ToBitmap(drawn));
        }, $"página {page + 1} a {width} × {height}");

    public Task<SearchHits?> SearchAsync(SearchPageRequest request) => AskAsync(e => e.SearchAsync(request), "buscar");

    public Task<DocumentOutline?> OutlineAsync() => AskAsync(e => e.OutlineAsync(Info.PageCount), "índice");

    public Task<PageLinks?> LinksAsync(int page) => AskAsync(e => e.LinksAsync(page, Info.PageCount), "enlaces");

    public Task<TextSelection?> SelectAsync(SelectTextRequest request) => AskAsync(e => e.SelectAsync(request), "seleccionar");

    public Task<PageLayout?> LayoutAsync(int page) => AskAsync(e => e.LayoutAsync(page), "palabras");

    /// <summary>Hace un pedido; si el motor cae, arranca otro y lo repite. Null si el documento se cerró o quedó en reposo.</summary>
    private async Task<T?> AskAsync<T>(Func<EngineLink, Task<T>> ask, string what) where T : class
    {
        while (await ReadyAsync() is { } engine)
        {
            try
            {
                return await ask(engine);
            }
            catch (EngineStoppedException ex)
            {
                if (_engine != engine) continue; // ya se reemplazó, o se lo dejó en reposo
                _engine = null;
                engine.Dispose();
                if (_disposed) return null;
                if (++_restarts > MaxRestarts) throw;
                LastStop = $"{what}: {ex.InnerException?.GetType().Name ?? "el proceso terminó"} {ex.InnerException?.Message}";
            }
        }
        return null;
    }

    private async Task<EngineLink?> ReadyAsync()
    {
        await _starting.WaitAsync();
        try
        {
            if (_disposed || _resting) return null;
            if (_engine is not null) return _engine;
            var engine = await EngineLink.StartAsync(_context);
            try
            {
                var again = await engine.OpenAsync(_file, _length, _password);
                if (again.PageCount != Info.PageCount) throw new InvalidDataException(L.T("El archivo cambió mientras estaba abierto. Ábralo de nuevo."));
            }
            catch
            {
                engine.Dispose();
                throw;
            }
            if (_disposed || _resting)
            {
                engine.Dispose();
                return null;
            }
            return _engine = engine;
        }
        finally
        {
            _starting.Release();
        }
    }

    /// <summary>Otro documento está a la vista: el motor de este se cierra y devuelve su memoria. No hay cambios que perder, y al volver se abre de nuevo.</summary>
    public void Rest()
    {
        _resting = true;
        var engine = _engine;
        _engine = null;
        engine?.Dispose();
    }

    public void Wake() => _resting = false;

    /// <summary>El archivo, para copiarlo tal cual (al imprimir). Quien lo pide lo cierra.</summary>
    public ParcelFileDescriptor Duplicate() => ParcelFileDescriptor.Dup(_file.FileDescriptor)!;

    public long Length => _length;

    private static unsafe Bitmap ToBitmap(PageBitmap drawn)
    {
        try
        {
            var bitmap = Bitmap.CreateBitmap(drawn.Width, drawn.Height, Bitmap.Config.Argb8888!)!;
            bitmap.HasAlpha = false; // nada que mezclar: se pinta más rápido
            IntPtr to = bitmap.LockPixels();
            try
            {
                int row = drawn.Width * 4, stride = bitmap.RowBytes;
                for (int y = 0; y < drawn.Height; y++)
                {
                    Pixels.ToAndroid(drawn.Pixels.AsSpan(drawn.Offset + y * row, row), new Span<byte>((byte*)to + (long)y * stride, row));
                }
            }
            finally
            {
                bitmap.UnlockPixels();
            }
            bitmap.PrepareToDraw();
            return bitmap;
        }
        finally
        {
            PayloadPool.Return(drawn.Pixels);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _engine?.Dispose();
        _engine = null;
        _file.Close();
    }
}
