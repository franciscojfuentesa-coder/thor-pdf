using ThorPdf.Core.Ipc;

namespace ThorPdf.App.Engine;

/// <summary>
/// Un cambio que el motor ya aplicó: el mismo pedido, para repetirlo en otro motor. <paramref name="Shared"/> son los datos
/// grandes que conserva (una imagen, una fuente); varios pasos pueden usar los mismos y se cuentan una vez.
/// </summary>
public sealed record ChangeStep(MessageType Type, Func<ReadOnlyMemory<byte>> Encode, long Bytes, byte[]? Shared = null);

/// <summary>
/// Los cambios sin guardar de una pestaña, en orden y solo en memoria. Viven en el proceso del motor; si este se detiene, un
/// motor nuevo abre el mismo archivo y los repite. No se escribe nada en el disco. Ocupan lo que pesan los pedidos (texto,
/// posiciones, imágenes agregadas). Hay un límite por documento y otro para todos juntos: si se pasa, se dejan de guardar los de
/// un documento (el que más ocupa) y su pestaña lo avisa.
/// </summary>
public sealed class ChangeLog
{
    /// <summary>Lo que puede ocupar un documento.</summary>
    internal static long MaxBytes { get; set; } = 64L << 20;

    /// <summary>Lo que pueden ocupar todos los documentos abiertos juntos.</summary>
    internal static long MaxTotalBytes { get; set; } = 256L << 20;

    // Los motores avisan desde otros hilos y el límite común mira a todos: un solo cerrojo.
    private static readonly Lock Gate = new();
    private static readonly HashSet<ChangeLog> InUse = [];

    private readonly List<ChangeStep> _steps = [];
    private readonly HashSet<byte[]> _shared = new(ReferenceEqualityComparer.Instance);
    private byte[]? _content;
    private FileDelta? _delta;
    private long _bytes;
    private bool _incomplete;

    /// <summary>Lo que ocupan ahora los de todos los documentos.</summary>
    public static long TotalBytes { get { lock (Gate) return InUse.Sum(l => l._bytes); } }

    /// <summary>
    /// El documento sobre el que se aplican los pasos, si ya no es el archivo del disco (OCR, campos creados): entero, o solo la
    /// diferencia con el archivo cuando se parecen (<see cref="Delta"/>).
    /// </summary>
    public byte[]? Content { get { lock (Gate) return _content; } }

    internal FileDelta? Delta { get { lock (Gate) return _delta; } }

    /// <summary>Los pasos se aplican sobre una versión procesada, no sobre el archivo del disco.</summary>
    public bool IsRebased { get { lock (Gate) return _content is not null || _delta is not null; } }

    public ChangeStep[] Steps { get { lock (Gate) return [.. _steps]; } }

    public long Bytes { get { lock (Gate) return _bytes; } }

    /// <summary>Ocupaban demasiado: si el motor se detiene, los cambios sin guardar no se pueden recuperar.</summary>
    public bool IsIncomplete { get { lock (Gate) return _incomplete; } }

    /// <summary>Los cambios de este documento dejaron de poder recuperarse (puede llegar desde cualquier hilo).</summary>
    public event Action? ProtectionLost;

    public void Add(ChangeStep step)
    {
        ChangeLog? lost;
        lock (Gate)
        {
            if (_incomplete) return;
            _steps.Add(step);
            _bytes += Size(step);
            lost = KeepWithinLimits();
        }
        lost?.ProtectionLost?.Invoke();
    }

    /// <summary>El motor cargó una versión procesada: es el nuevo punto de partida y los pasos anteriores ya están en ella.</summary>
    /// <param name="delta">La diferencia con el archivo del disco, si conviene: entonces no se conserva el documento.</param>
    internal void Rebase(byte[] content, FileDelta? delta = null)
    {
        ChangeLog? lost;
        lock (Gate)
        {
            Reset();
            _content = delta is null ? content : null;
            _delta = delta;
            _bytes = BaseBytes;
            lost = KeepWithinLimits();
        }
        lost?.ProtectionLost?.Invoke();
    }

    /// <summary>Lo que tiene el motor es exactamente el archivo, o la pestaña se cerró: no hay nada que repetir.</summary>
    public void Clear()
    {
        lock (Gate) Reset();
    }

    /// <summary>Quedan solo los primeros pasos (los demás no se pudieron repetir).</summary>
    public void KeepFirst(int count)
    {
        lock (Gate)
        {
            _steps.RemoveRange(count, _steps.Count - count);
            _shared.Clear();
            _bytes = BaseBytes + _steps.Sum(Size);
        }
    }

    private long BaseBytes => (_content?.LongLength ?? 0) + (_delta?.Bytes ?? 0);

    private long Size(ChangeStep step) => step.Bytes + (step.Shared is { } data && _shared.Add(data) ? data.LongLength : 0);

    private void Reset()
    {
        _steps.Clear();
        _steps.TrimExcess();
        _shared.Clear();
        _content = null;
        _delta = null;
        _bytes = 0;
        _incomplete = false;
        InUse.Remove(this);
    }

    /// <returns>El documento que se quedó sin protección, si hubo que dejar uno.</returns>
    private ChangeLog? KeepWithinLimits()
    {
        InUse.Add(this);
        ChangeLog? largest = _bytes > MaxBytes ? this : InUse.Sum(l => l._bytes) > MaxTotalBytes ? InUse.MaxBy(l => l._bytes) : null;
        if (largest is null) return null;
        largest.Reset();
        largest._incomplete = true;
        return largest;
    }
}
