using System.Buffers.Binary;
using ThorPdf.Core.Pdf;
using Xunit;

namespace ThorPdf.Core.Tests;

/// <summary>Un solo código por dibujo en la fuente que se incrusta al editar texto.</summary>
public class FontCodesTests
{
    /// <summary>Una fuente mínima, solo con encabezado y tabla de letras del formato 4, el corriente: un tramo por letra.</summary>
    private static byte[] Font(params (int Code, int Glyph)[] letters)
    {
        var parts = letters.OrderBy(l => l.Code).Append((Code: 0xFFFF, Glyph: 0)).ToList();
        int n = parts.Count, length = 16 + 8 * n, cmap = 12 + 2 * 16 + 56;
        byte[] font = new byte[cmap + 12 + length];
        void Put(int at, int value) => BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(at), (ushort)value);
        void Table(int at, string tag, int offset, int size)
        {
            System.Text.Encoding.ASCII.GetBytes(tag).CopyTo(font, at);
            BinaryPrimitives.WriteInt32BigEndian(font.AsSpan(at + 8), offset);
            BinaryPrimitives.WriteInt32BigEndian(font.AsSpan(at + 12), size);
        }
        Put(0, 1);
        Put(4, 2);
        Table(12, "cmap", cmap, 12 + length);
        Table(28, "head", 44, 54);
        (int, int)[] start = [(2, 1), (4, 3), (6, 1), (10, 12), (12, 4), (14, length), (18, 2 * n)];
        foreach (var (at, value) in start) Put(cmap + at, value);
        for (int i = 0; i < n; i++)
        {
            int at = cmap + 26 + 2 * i;
            Put(at, parts[i].Code);
            Put(at + 2 * n + 2, parts[i].Code);
            Put(at + 4 * n + 2, parts[i].Glyph - parts[i].Code);
        }
        return font;
    }

    [Fact]
    public void SharedDrawings_KeepTheCommonLetter()
    {
        byte[] font = Font((' ', 3), ('-', 16), ('A', 36), (0xA0, 3), (0xAD, 16), (0xF041, 36), (0xF0B7, 99));
        Assert.Equal(7, FontCodes.Read(font).Count);
        var (unique, instead) = FontCodes.Unique(font);
        Assert.Equal([(' ', 3), ('-', 16), ('A', 36), (0xF0B7, 99)], FontCodes.Read(unique).Select(c => (c.Key, c.Value)));
        Assert.Equal([('\u00A0', ' '), ('\u00AD', '-'), ('\uF041', 'A')], instead.Select(i => (i.Key, i.Value)));
        Assert.Equal(font[60..90], unique[60..90]); // lo demás no se toca
        uint sum = 0;
        for (int i = 0; i < unique.Length; i += 4) sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(unique.AsSpan(i)));
        Assert.Equal(0xB1B0AFBA, sum); // la suma que exige el formato
    }

    [Fact]
    public void FontWithoutSharedDrawings_IsLeftAsItIs()
    {
        byte[] font = Font((' ', 3), ('A', 36));
        var (unique, instead) = FontCodes.Unique(font);
        Assert.Same(font, unique);
        Assert.Empty(instead);
    }

    [Fact]
    public void ConsecutiveLetters_AndThoseBeyondTheFirst65536_SurviveARoundTrip()
    {
        var codes = new SortedDictionary<int, int> { ['a'] = 10, ['b'] = 11, ['c'] = 12, ['d'] = 40, [0x1F600] = 41 };
        Assert.Equal(codes, FontCodes.Read(FontCodes.Write(Font(('A', 36)), codes)));
    }

    [Fact]
    public void DamagedFonts_AreReturnedUntouched()
    {
        byte[] font = Font((' ', 3), ('-', 16), (0xA0, 3), (0xAD, 16));
        var random = new Random(5);
        for (int round = 0; round < 3000; round++)
        {
            byte[] bad = round % 3 == 0 ? font[..random.Next(font.Length)] : (byte[])font.Clone();
            for (int k = 0; k < 3 && bad.Length > 0; k++) bad[random.Next(bad.Length)] = (byte)random.Next(256);
            var (result, instead) = FontCodes.Unique(bad);
            if (ReferenceEquals(result, bad)) Assert.Empty(instead);
            else Assert.NotEmpty(result);
        }
        Assert.Same(Array.Empty<byte>(), FontCodes.Unique([]).Font);
    }
}
