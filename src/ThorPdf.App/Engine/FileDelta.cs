using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace ThorPdf.App.Engine;

/// <summary>
/// Un documento descrito por lo que cambia respecto de un archivo del disco. El OCR y los campos nuevos agregan poco a un PDF
/// que puede pesar cientos de MB: conservar solo la diferencia permite recuperarlo sin tener otra copia en memoria. Cada parte que
/// se toma del archivo se comparó byte a byte al crearla, y al armar el documento otra vez se comprueba su SHA-256.
/// </summary>
internal sealed class FileDelta
{
    private const int Block = 4096;
    private const ulong Factor = 0x9E3779B97F4A7C15 | 1;

    /// <param name="From">Dónde empieza en el archivo, o -1 si son bytes propios.</param>
    private readonly record struct Part(long From, int Length);

    private readonly List<Part> _parts = [];
    private readonly byte[] _own;
    private readonly byte[] _hash;
    private readonly int _length;

    private FileDelta(List<Part> parts, byte[] own, byte[] hash, int length) => (_parts, _own, _hash, _length) = (parts, own, hash, length);

    /// <summary>Lo que ocupa en memoria.</summary>
    public long Bytes => _own.LongLength + _parts.Count * 16L + 100;

    /// <summary>La diferencia, o null si no conviene (no se parecen) o el archivo no se pudo leer.</summary>
    public static FileDelta? Create(byte[] document, SafeFileHandle file)
    {
        try
        {
            long fileLength = RandomAccess.GetLength(file);
            if (document.Length < Block || fileLength < Block) return null;
            var blocks = Index(file, fileLength);
            var parts = new List<Part>();
            using var own = new MemoryStream();
            int literal = 0; // desde aquí, todavía sin asignar
            void Flush(int end)
            {
                if (end <= literal) return;
                own.Write(document, literal, end - literal);
                parts.Add(new Part(-1, end - literal));
            }

            ulong leaving = 1;
            for (int i = 0; i < Block; i++) leaving *= Factor;
            byte[] buffer = new byte[1 << 16];
            int at = 0;
            ulong hash = Hash(document.AsSpan(0, Block));
            while (at + Block <= document.Length)
            {
                if (blocks.TryGetValue(hash, out long from) && Same(document, at, file, fileLength, from, buffer) is >= Block and var same)
                {
                    Flush(at);
                    parts.Add(new Part(from, same));
                    literal = at += same;
                    if (at + Block <= document.Length) hash = Hash(document.AsSpan(at, Block));
                    continue;
                }
                if (at + Block < document.Length) hash = hash * Factor + document[at + Block] + 1 - (document[at] + 1UL) * leaving;
                at++;
            }
            Flush(document.Length);
            var delta = new FileDelta(parts, own.ToArray(), SHA256.HashData(document), document.Length);
            return delta.Bytes < document.LongLength * 3 / 4 ? delta : null;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>El documento completo otra vez. Lanza si el archivo ya no es el mismo.</summary>
    public async Task<byte[]> RestoreAsync(SafeFileHandle file, CancellationToken ct)
    {
        byte[] document = new byte[_length];
        int at = 0, own = 0;
        foreach (var part in _parts)
        {
            if (part.From < 0)
            {
                Buffer.BlockCopy(_own, own, document, at, part.Length);
                own += part.Length;
            }
            else
            {
                for (int done = 0; done < part.Length;)
                {
                    int read = await RandomAccess.ReadAsync(file, document.AsMemory(at + done, part.Length - done), part.From + done, ct).ConfigureAwait(false);
                    if (read == 0) throw new InvalidDataException(L.T("El archivo cambió desde que se abrió."));
                    done += read;
                }
            }
            at += part.Length;
        }
        if (!SHA256.HashData(document).AsSpan().SequenceEqual(_hash)) throw new InvalidDataException(L.T("El archivo cambió desde que se abrió."));
        return document;
    }

    private static Dictionary<ulong, long> Index(SafeFileHandle file, long length)
    {
        var blocks = new Dictionary<ulong, long>((int)(length / Block) + 1);
        byte[] buffer = new byte[Block * 64];
        for (long at = 0; at + Block <= length;)
        {
            int read = Fill(file, buffer, at);
            if (read < Block) break;
            for (int i = 0; i + Block <= read; i += Block) blocks.TryAdd(Hash(buffer.AsSpan(i, Block)), at + i);
            at += read / Block * Block;
        }
        return blocks;
    }

    private static int Fill(SafeFileHandle file, byte[] buffer, long at)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int read = RandomAccess.Read(file, buffer.AsSpan(total), at + total);
            if (read == 0) break;
            total += read;
        }
        return total;
    }

    private static ulong Hash(ReadOnlySpan<byte> block)
    {
        ulong hash = 0;
        foreach (byte b in block) hash = hash * Factor + b + 1;
        return hash;
    }

    /// <summary>Cuántos bytes seguidos son iguales en los dos.</summary>
    private static int Same(byte[] document, int at, SafeFileHandle file, long length, long from, byte[] buffer)
    {
        int same = 0;
        while (at + same < document.Length && from + same < length)
        {
            int read = RandomAccess.Read(file, buffer, from + same);
            if (read == 0) break;
            int n = Math.Min(read, document.Length - at - same);
            int equal = document.AsSpan(at + same, n).CommonPrefixLength(buffer.AsSpan(0, n));
            same += equal;
            if (equal < n) break;
        }
        return same;
    }
}
