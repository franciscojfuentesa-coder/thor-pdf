using Microsoft.Win32.SafeHandles;

namespace ThorPdf.Worker;

/// <summary>
/// Al comprobar un PDF de miles de páginas, PDFium lo leía en 18.000 trozos de unos cientos de bytes, y cada uno era una llamada a Windows. Aquí se leen
/// bloques más grandes y se reparten: 650 llamadas. Dura lo que la comprobación y ocupa medio MB. Todo sigue saliendo del disco; si un bloque no se
/// puede leer, falla igual que antes. Al abrir no se usa: ahí las páginas están repartidas por todo el archivo y no ahorraba nada.
/// </summary>
internal sealed class ReadAhead(SafeFileHandle file, long length)
{
    private const int Block = 16 * 1024, Slots = 32;

    private readonly byte[] _data = new byte[Block * Slots];
    private readonly long[] _held = [.. Enumerable.Repeat(-1L, Slots)];

    public bool IsFor(SafeFileHandle? other) => ReferenceEquals(file, other);

    /// <summary>Llena <paramref name="target"/> desde esa posición. Falso si no se pudo entero.</summary>
    public bool Read(Span<byte> target, long position)
    {
        if (position < 0 || target.Length > length - position) return false;
        if (target.Length >= Block) return PdfEngine.ReadAt(file, target, position);
        while (target.Length > 0)
        {
            long block = position / Block;
            int slot = (int)(block % Slots), from = (int)(position % Block), size = (int)Math.Min(Block, length - block * Block);
            var data = _data.AsSpan(slot * Block, size);
            if (_held[slot] != block)
            {
                _held[slot] = -1;
                if (!PdfEngine.ReadAt(file, data, block * Block)) return false;
                _held[slot] = block;
            }
            int part = Math.Min(target.Length, size - from);
            data.Slice(from, part).CopyTo(target);
            target = target[part..];
            position += part;
        }
        return true;
    }
}
