using ThorPdf.Core.Ipc;

namespace ThorPdf.App.Engine;

/// <summary>Un cambio que el motor ya aplicó: el mismo pedido, para repetirlo en otro motor.</summary>
public sealed record ChangeStep(MessageType Type, Func<ReadOnlyMemory<byte>> Encode, long Bytes);

/// <summary>
/// Los cambios sin guardar de una pestaña, en orden y solo en memoria. Viven en el proceso del motor; si este se detiene, un
/// motor nuevo abre el mismo archivo y los repite. No se escribe nada en el disco. Ocupan lo que pesan los pedidos (texto,
/// posiciones, imágenes agregadas); si pasaran del límite se dejan de guardar, y la pestaña lo dice.
/// </summary>
public sealed class ChangeLog
{
    internal static long MaxBytes { get; set; } = 64L << 20;

    private readonly List<ChangeStep> _steps = [];
    private byte[]? _content;

    /// <summary>El documento sobre el que se aplican los pasos, si ya no es el archivo del disco (OCR, campos creados).</summary>
    public byte[]? Content { get { lock (_steps) return _content; } }

    public ChangeStep[] Steps { get { lock (_steps) return [.. _steps]; } }

    public long Bytes { get; private set; }

    /// <summary>Ocupaban demasiado: si el motor se detiene, los cambios sin guardar no se pueden recuperar.</summary>
    public bool IsIncomplete { get; private set; }

    public void Add(ChangeStep step)
    {
        lock (_steps)
        {
            if (IsIncomplete) return;
            _steps.Add(step);
            Bytes += step.Bytes;
            GiveUpIfTooLarge();
        }
    }

    /// <summary>El motor cargó una versión procesada: es el nuevo punto de partida y los pasos anteriores ya están en ella.</summary>
    public void Rebase(byte[] content)
    {
        lock (_steps)
        {
            Clear();
            _content = content;
            Bytes = content.LongLength;
            GiveUpIfTooLarge();
        }
    }

    /// <summary>Lo que tiene el motor es exactamente el archivo: no hay nada que repetir.</summary>
    public void Clear()
    {
        lock (_steps)
        {
            _steps.Clear();
            _content = null;
            Bytes = 0;
            IsIncomplete = false;
        }
    }

    /// <summary>Quedan solo los primeros pasos (los demás no se pudieron repetir).</summary>
    public void KeepFirst(int count)
    {
        lock (_steps)
        {
            _steps.RemoveRange(count, _steps.Count - count);
            Bytes = (_content?.LongLength ?? 0) + _steps.Sum(s => s.Bytes);
        }
    }

    private void GiveUpIfTooLarge()
    {
        if (Bytes <= MaxBytes) return;
        Clear();
        IsIncomplete = true;
    }
}
