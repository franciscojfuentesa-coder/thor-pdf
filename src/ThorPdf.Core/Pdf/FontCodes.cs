using System.Buffers.Binary;

namespace ThorPdf.Core.Pdf;

/// <summary>
/// Una letra, un código. En Arial y otras fuentes de Windows el espacio y el espacio que no se corta (U+00A0) comparten dibujo, igual que el guion y el guion
/// opcional (U+00AD). PDFium anota en el PDF un solo código por dibujo, y era el segundo: el texto se veía bien, pero no se encontraba al buscarlo ni se copiaba
/// igual. Aquí se rehace la tabla de la fuente para que cada dibujo tenga únicamente su código corriente.
/// </summary>
public static class FontCodes
{
    private const int TableRecord = 16, Head = 0x68656164, Cmap = 0x636D6170;

    /// <summary>La fuente con un código por dibujo y con qué letra se escribe cada una de las que quedaron sin el suyo. Si algo no calza, la misma fuente.</summary>
    public static (byte[] Font, IReadOnlyDictionary<char, char> Instead) Unique(byte[] font)
    {
        var instead = new Dictionary<char, char>();
        try
        {
            var codes = Read(font);
            var first = new Dictionary<int, int>();
            foreach (var (code, glyph) in codes.OrderBy(c => c.Key is >= 0xE000 and <= 0xF8FF).ThenBy(c => c.Key)) first.TryAdd(glyph, code); // los de uso privado, al final
            if (first.Count == 0 || first.Count == codes.Count) return (font, instead);
            byte[] unique = Write(font, new(first.ToDictionary(f => f.Value, f => f.Key)));
            foreach (var (code, glyph) in codes)
            {
                if (first[glyph] is var kept && kept != code && code <= char.MaxValue && kept <= char.MaxValue) instead[(char)code] = (char)kept;
            }
            return (unique, instead);
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            instead.Clear();
            return (font, instead);
        }
    }

    /// <summary>El dibujo de cada código, según la tabla Unicode más completa de la fuente.</summary>
    public static SortedDictionary<int, int> Read(ReadOnlySpan<byte> font)
    {
        var codes = new SortedDictionary<int, int>();
        if (Find(font, Cmap) is not { } record) return codes;
        var cmap = font[(int)U32(font, record + 8)..];
        int wide = 0, narrow = 0;
        for (int i = 0; i < U16(cmap, 2); i++)
        {
            int platform = U16(cmap, 4 + 8 * i), encoding = U16(cmap, 6 + 8 * i), at = checked((int)U32(cmap, 8 + 8 * i));
            if (platform != 0 && (platform, encoding) is not ((3, 1) or (3, 10))) continue; // la de símbolos no es Unicode
            if (U16(cmap, at) == 12) wide = at;
            else if (U16(cmap, at) == 4) narrow = at;
        }
        if (wide > 0)
        {
            var table = cmap[wide..];
            uint groups = U32(table, 12);
            long total = 0;
            for (int i = 0; i < groups; i++)
            {
                uint start = U32(table, 16 + 12 * i), end = U32(table, 20 + 12 * i), glyph = U32(table, 24 + 12 * i);
                if (start > end || end > 0x10FFFF || (total += end - start + 1) > 0x110000) throw new ArgumentException("Tabla de letras dañada.");
                for (uint c = start; c <= end; c++) Add((int)c, checked((int)(glyph + c - start)));
            }
        }
        else if (narrow > 0)
        {
            var table = cmap[narrow..];
            int twice = U16(table, 6) & ~1;
            for (int i = 0; i < twice; i += 2)
            {
                int end = U16(table, 14 + i), start = U16(table, 16 + twice + i), delta = U16(table, 16 + 2 * twice + i), offsetAt = 16 + 3 * twice + i, offset = U16(table, offsetAt);
                for (int c = start; c <= end && c < 0xFFFF; c++)
                {
                    int glyph = offset == 0 ? c : U16(table, offsetAt + offset + 2 * (c - start));
                    if (glyph != 0) Add(c, (glyph + delta) & 0xFFFF);
                }
            }
        }
        return codes;

        void Add(int code, int glyph)
        {
            if (glyph != 0) codes[code] = glyph;
        }
    }

    /// <summary>La misma fuente con otra tabla de letras, que va al final; lo demás queda en su lugar.</summary>
    public static byte[] Write(byte[] font, SortedDictionary<int, int> codes)
    {
        int record = Find(font, Cmap) ?? throw new ArgumentException("La fuente no tiene tabla de letras.");
        int head = Find(font, Head) ?? throw new ArgumentException("La fuente no tiene encabezado.");
        var groups = new List<(int Start, int End, int Glyph)>();
        foreach (var (code, glyph) in codes)
        {
            if (groups.Count > 0 && groups[^1] is var last && last.End == code - 1 && last.Glyph + code - last.Start == glyph) groups[^1] = last with { End = code };
            else groups.Add((code, code, glyph));
        }

        int at = (font.Length + 3) & ~3, length = 12 + 16 + 12 * groups.Count;
        byte[] result = new byte[at + length];
        font.CopyTo(result, 0);
        var table = result.AsSpan(at);
        BinaryPrimitives.WriteUInt16BigEndian(table[2..], 1); // una tabla, Unicode completo
        BinaryPrimitives.WriteUInt16BigEndian(table[4..], 3);
        BinaryPrimitives.WriteUInt16BigEndian(table[6..], 10);
        BinaryPrimitives.WriteInt32BigEndian(table[8..], 12);
        BinaryPrimitives.WriteUInt16BigEndian(table[12..], 12);
        BinaryPrimitives.WriteInt32BigEndian(table[16..], length - 12);
        BinaryPrimitives.WriteInt32BigEndian(table[24..], groups.Count);
        for (int i = 0; i < groups.Count; i++)
        {
            BinaryPrimitives.WriteInt32BigEndian(table[(28 + 12 * i)..], groups[i].Start);
            BinaryPrimitives.WriteInt32BigEndian(table[(32 + 12 * i)..], groups[i].End);
            BinaryPrimitives.WriteInt32BigEndian(table[(36 + 12 * i)..], groups[i].Glyph);
        }
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(record + 4), Sum(table));
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(record + 8), at);
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(record + 12), length);
        var whole = result.AsSpan(checked((int)U32(font, head + 8) + 8), 4); // la suma de toda la fuente se calcula con este lugar en cero
        whole.Clear();
        BinaryPrimitives.WriteUInt32BigEndian(whole, unchecked(0xB1B0AFBA - Sum(result)));
        return result;
    }

    private static int? Find(ReadOnlySpan<byte> font, int tag)
    {
        if (font.Length < 12 || U32(font, 0) is not (0x00010000 or 0x4F54544F or 0x74727565)) return null; // una sola fuente, no una colección
        for (int i = 0; i < U16(font, 4); i++)
        {
            if (U32(font, 12 + TableRecord * i) == tag) return 12 + TableRecord * i;
        }
        return null;
    }

    private static uint Sum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        for (int i = 0; i + 4 <= data.Length; i += 4) sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(data[i..]));
        return sum;
    }

    private static ushort U16(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data[at..]);
    private static uint U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32BigEndian(data[at..]);
}
