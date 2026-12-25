using System.Buffers.Binary;
using System.IO.Compression;

namespace ThorPdf.Core.Conversion;

/// <summary>
/// PNG de 8 bits a partir de píxeles BGRA, sin depender de Windows. Con 256 colores o menos usa una paleta: un logo o un diagrama pesa una fracción. No
/// lleva metadatos.
/// </summary>
public static class PngWriter
{
    public static byte[] Encode(ReadOnlySpan<byte> bgra, int width, int height, double dpi = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (bgra.Length < checked(width * height * 4)) throw new ArgumentException("Faltan píxeles.", nameof(bgra));
        var pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bgra)[..(width * height)];

        var palette = Palette(pixels);
        bool alpha = false;
        if (palette is null)
        {
            foreach (uint p in pixels)
            {
                if (p >> 24 == 255) continue;
                alpha = true;
                break;
            }
        }
        int channels = palette is not null ? 1 : alpha ? 4 : 3;
        using var ms = new MemoryStream();
        ms.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = palette is not null ? (byte)3 : alpha ? (byte)6 : (byte)2;
        Chunk(ms, "IHDR", header);
        if (dpi > 0)
        {
            var density = new byte[9];
            BinaryPrimitives.WriteInt32BigEndian(density, (int)Math.Round(dpi / 0.0254));
            BinaryPrimitives.WriteInt32BigEndian(density.AsSpan(4), (int)Math.Round(dpi / 0.0254));
            density[8] = 1;
            Chunk(ms, "pHYs", density);
        }
        if (palette is not null)
        {
            var colors = new byte[palette.Count * 3];
            var transparency = new byte[palette.Count];
            foreach (var (color, index) in palette)
            {
                (colors[index * 3], colors[index * 3 + 1], colors[index * 3 + 2]) = ((byte)(color >> 16), (byte)(color >> 8), (byte)color);
                transparency[index] = (byte)(color >> 24);
            }
            Chunk(ms, "PLTE", colors);
            if (transparency.AsSpan().ContainsAnyExcept((byte)255)) Chunk(ms, "tRNS", transparency);
        }

        using var data = new MemoryStream();
        using (var zip = new ZLibStream(data, CompressionLevel.Optimal, leaveOpen: true))
        {
            int stride = width * channels;
            var row = new byte[stride];
            var above = new byte[stride];
            var line = new byte[stride + 1];
            var best = new byte[stride + 1];
            for (int y = 0; y < height; y++)
            {
                var source = pixels.Slice(y * width, width);
                if (palette is not null)
                {
                    for (int x = 0; x < width; x++) row[x] = (byte)palette[Seen(source[x])];
                    best[0] = 0;
                    row.CopyTo(best, 1);
                }
                else
                {
                    for (int x = 0, i = 0; x < width; x++, i += channels)
                    {
                        uint p = Seen(source[x]);
                        (row[i], row[i + 1], row[i + 2]) = ((byte)(p >> 16), (byte)(p >> 8), (byte)p);
                        if (alpha) row[i + 3] = (byte)(p >> 24);
                    }
                    // El filtro que deja los números más chicos suele ser el que mejor se comprime.
                    long least = long.MaxValue;
                    foreach (byte filter in (ReadOnlySpan<byte>)[1, 2, 4])
                    {
                        long sum = Filter(filter, row, above, line, channels);
                        if (sum >= least) continue;
                        least = sum;
                        line.CopyTo(best, 0);
                    }
                }
                zip.Write(best);
                (row, above) = (above, row);
            }
        }
        Chunk(ms, "IDAT", data.GetBuffer().AsSpan(0, (int)data.Length));
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    /// <summary>Lo del todo transparente no tiene color: un color que nadie ve podría delatar algo, y además pesa.</summary>
    private static uint Seen(uint p) => p >> 24 == 0 ? 0 : p;

    private static Dictionary<uint, int>? Palette(ReadOnlySpan<uint> pixels)
    {
        var found = new Dictionary<uint, int>();
        uint last = 0;
        bool any = false;
        foreach (uint raw in pixels)
        {
            uint p = Seen(raw);
            if (any && p == last) continue;
            (last, any) = (p, true);
            if (found.ContainsKey(p)) continue;
            if (found.Count == 256) return null;
            found.Add(p, found.Count);
        }
        return found;
    }

    private static long Filter(byte filter, byte[] row, byte[] above, byte[] line, int step)
    {
        line[0] = filter;
        long sum = 0;
        for (int i = 0; i < row.Length; i++)
        {
            int a = i >= step ? row[i - step] : 0, b = above[i], c = i >= step ? above[i - step] : 0, guess;
            if (filter == 1) guess = a;
            else if (filter == 2) guess = b;
            else
            {
                int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                guess = pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
            }
            byte value = (byte)(row[i] - guess);
            line[i + 1] = value;
            sum += value < 128 ? value : 256 - value;
        }
        return sum;
    }

    private static readonly uint[] Table = [.. Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    })];

    private static void Chunk(Stream to, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> four = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(four, data.Length);
        to.Write(four);
        uint crc = 0xFFFFFFFF;
        for (int i = 0; i < 4; i++)
        {
            four[i] = (byte)type[i];
            crc = Table[(crc ^ four[i]) & 255] ^ (crc >> 8);
        }
        to.Write(four);
        foreach (byte b in data) crc = Table[(crc ^ b) & 255] ^ (crc >> 8);
        to.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(four, crc ^ 0xFFFFFFFF);
        to.Write(four);
    }
}
