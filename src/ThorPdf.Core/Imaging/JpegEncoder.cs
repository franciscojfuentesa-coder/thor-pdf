namespace ThorPdf.Core.Imaging;

/// <summary>
/// Codificador JPEG base (baseline, Huffman estándar del anexo K de ITU-T T.81), sin dependencias.
/// Color: YCbCr con submuestreo 4:2:0. Gris: un componente. Lo usa el motor aislado para recomprimir
/// imágenes al comprimir un PDF, sin salir del entorno aislado ni depender de códecs del sistema.
/// </summary>
public static class JpegEncoder
{
    private static readonly byte[] ZigZag =
    [
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5,
        12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51,
        58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
    ];

    private static readonly byte[] LumaQuant =
    [
        16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55,
        14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51, 87, 80, 62,
        18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92,
        49, 64, 78, 87, 103, 121, 120, 101, 72, 92, 95, 98, 112, 100, 103, 99,
    ];

    private static readonly byte[] ChromaQuant =
    [
        17, 18, 24, 47, 99, 99, 99, 99, 18, 21, 26, 66, 99, 99, 99, 99,
        24, 26, 56, 99, 99, 99, 99, 99, 47, 66, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99,
    ];

    // Tablas Huffman estándar (anexo K.3): cantidad de códigos por longitud y valores.
    private static readonly byte[] DcLumaBits = [0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0];
    private static readonly byte[] DcLumaVals = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
    private static readonly byte[] DcChromaBits = [0, 3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0];
    private static readonly byte[] DcChromaVals = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
    private static readonly byte[] AcLumaBits = [0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 0x7d];
    private static readonly byte[] AcLumaVals =
    [
        0x01, 0x02, 0x03, 0x00, 0x04, 0x11, 0x05, 0x12, 0x21, 0x31, 0x41, 0x06, 0x13, 0x51, 0x61, 0x07,
        0x22, 0x71, 0x14, 0x32, 0x81, 0x91, 0xa1, 0x08, 0x23, 0x42, 0xb1, 0xc1, 0x15, 0x52, 0xd1, 0xf0,
        0x24, 0x33, 0x62, 0x72, 0x82, 0x09, 0x0a, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x25, 0x26, 0x27, 0x28,
        0x29, 0x2a, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49,
        0x4a, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5a, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69,
        0x6a, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7a, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89,
        0x8a, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9a, 0xa2, 0xa3, 0xa4, 0xa5, 0xa6, 0xa7,
        0xa8, 0xa9, 0xaa, 0xb2, 0xb3, 0xb4, 0xb5, 0xb6, 0xb7, 0xb8, 0xb9, 0xba, 0xc2, 0xc3, 0xc4, 0xc5,
        0xc6, 0xc7, 0xc8, 0xc9, 0xca, 0xd2, 0xd3, 0xd4, 0xd5, 0xd6, 0xd7, 0xd8, 0xd9, 0xda, 0xe1, 0xe2,
        0xe3, 0xe4, 0xe5, 0xe6, 0xe7, 0xe8, 0xe9, 0xea, 0xf1, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7, 0xf8,
        0xf9, 0xfa,
    ];
    private static readonly byte[] AcChromaBits = [0, 2, 1, 2, 4, 4, 3, 4, 7, 5, 4, 4, 0, 1, 2, 0x77];
    private static readonly byte[] AcChromaVals =
    [
        0x00, 0x01, 0x02, 0x03, 0x11, 0x04, 0x05, 0x21, 0x31, 0x06, 0x12, 0x41, 0x51, 0x07, 0x61, 0x71,
        0x13, 0x22, 0x32, 0x81, 0x08, 0x14, 0x42, 0x91, 0xa1, 0xb1, 0xc1, 0x09, 0x23, 0x33, 0x52, 0xf0,
        0x15, 0x62, 0x72, 0xd1, 0x0a, 0x16, 0x24, 0x34, 0xe1, 0x25, 0xf1, 0x17, 0x18, 0x19, 0x1a, 0x26,
        0x27, 0x28, 0x29, 0x2a, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48,
        0x49, 0x4a, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5a, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68,
        0x69, 0x6a, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7a, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87,
        0x88, 0x89, 0x8a, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9a, 0xa2, 0xa3, 0xa4, 0xa5,
        0xa6, 0xa7, 0xa8, 0xa9, 0xaa, 0xb2, 0xb3, 0xb4, 0xb5, 0xb6, 0xb7, 0xb8, 0xb9, 0xba, 0xc2, 0xc3,
        0xc4, 0xc5, 0xc6, 0xc7, 0xc8, 0xc9, 0xca, 0xd2, 0xd3, 0xd4, 0xd5, 0xd6, 0xd7, 0xd8, 0xd9, 0xda,
        0xe2, 0xe3, 0xe4, 0xe5, 0xe6, 0xe7, 0xe8, 0xe9, 0xea, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7, 0xf8,
        0xf9, 0xfa,
    ];

    private static readonly float[,] Cos = BuildCos();

    private static float[,] BuildCos()
    {
        var c = new float[8, 8];
        for (int x = 0; x < 8; x++)
        {
            for (int u = 0; u < 8; u++) c[x, u] = (float)Math.Cos((2 * x + 1) * u * Math.PI / 16);
        }
        return c;
    }

    /// <summary>
    /// Codifica píxeles: <paramref name="channels"/> = 1 (gris) o 3 (R, G, B), filas contiguas sin relleno.
    /// <paramref name="quality"/> de 1 a 100 (escala IJG).
    /// </summary>
    public static byte[] Encode(ReadOnlySpan<byte> pixels, int width, int height, int channels, int quality)
    {
        if (width is < 1 or > 65535 || height is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(width), "Tamaño de imagen fuera de rango.");
        if (channels is not (1 or 3)) throw new ArgumentOutOfRangeException(nameof(channels));
        if (pixels.Length < (long)width * height * channels) throw new ArgumentException("Faltan píxeles.", nameof(pixels));
        quality = Math.Clamp(quality, 1, 100);

        byte[] qLuma = ScaleQuant(LumaQuant, quality);
        byte[] qChroma = ScaleQuant(ChromaQuant, quality);
        var dcL = BuildHuffman(DcLumaBits, DcLumaVals);
        var acL = BuildHuffman(AcLumaBits, AcLumaVals);
        var dcC = BuildHuffman(DcChromaBits, DcChromaVals);
        var acC = BuildHuffman(AcChromaBits, AcChromaVals);

        var output = new MemoryStream(width * height * channels / 8 + 1024);
        WriteHeaders(output, width, height, channels, qLuma, qChroma);

        var bits = new BitWriter(output);
        Span<float> block = stackalloc float[64];
        int prevY = 0, prevCb = 0, prevCr = 0;

        if (channels == 1)
        {
            for (int by = 0; by < height; by += 8)
            {
                for (int bx = 0; bx < width; bx += 8)
                {
                    for (int y = 0; y < 8; y++)
                    {
                        int sy = Math.Min(by + y, height - 1) * width;
                        for (int x = 0; x < 8; x++) block[y * 8 + x] = pixels[sy + Math.Min(bx + x, width - 1)] - 128f;
                    }
                    prevY = EncodeBlock(bits, block, qLuma, prevY, dcL, acL);
                }
            }
        }
        else
        {
            Span<float> yBlock = stackalloc float[256];
            Span<float> cb = stackalloc float[256];
            Span<float> cr = stackalloc float[256];
            for (int my = 0; my < height; my += 16)
            {
                for (int mx = 0; mx < width; mx += 16)
                {
                    for (int y = 0; y < 16; y++)
                    {
                        int row = Math.Min(my + y, height - 1) * width;
                        for (int x = 0; x < 16; x++)
                        {
                            int p = (row + Math.Min(mx + x, width - 1)) * 3;
                            float r = pixels[p], g = pixels[p + 1], b = pixels[p + 2];
                            yBlock[y * 16 + x] = 0.299f * r + 0.587f * g + 0.114f * b - 128f;
                            cb[y * 16 + x] = -0.168736f * r - 0.331264f * g + 0.5f * b;
                            cr[y * 16 + x] = 0.5f * r - 0.418688f * g - 0.081312f * b;
                        }
                    }
                    for (int q = 0; q < 4; q++)
                    {
                        int ox = (q & 1) * 8, oy = (q >> 1) * 8;
                        for (int y = 0; y < 8; y++)
                        {
                            for (int x = 0; x < 8; x++) block[y * 8 + x] = yBlock[(oy + y) * 16 + ox + x];
                        }
                        prevY = EncodeBlock(bits, block, qLuma, prevY, dcL, acL);
                    }
                    Subsample(cb, block);
                    prevCb = EncodeBlock(bits, block, qChroma, prevCb, dcC, acC);
                    Subsample(cr, block);
                    prevCr = EncodeBlock(bits, block, qChroma, prevCr, dcC, acC);
                }
            }
        }

        bits.Flush();
        output.WriteByte(0xFF);
        output.WriteByte(0xD9); // EOI
        return output.ToArray();
    }

    private static void Subsample(ReadOnlySpan<float> src16, Span<float> dst8)
    {
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                int i = y * 2 * 16 + x * 2;
                dst8[y * 8 + x] = (src16[i] + src16[i + 1] + src16[i + 16] + src16[i + 17]) * 0.25f;
            }
        }
    }

    private static byte[] ScaleQuant(byte[] table, int quality)
    {
        int scale = quality < 50 ? 5000 / quality : 200 - quality * 2;
        var result = new byte[64];
        for (int i = 0; i < 64; i++) result[i] = (byte)Math.Clamp((table[i] * scale + 50) / 100, 1, 255);
        return result;
    }

    private static int EncodeBlock(BitWriter bits, Span<float> block, byte[] quant, int prevDc,
        (ushort Code, byte Length)[] dc, (ushort Code, byte Length)[] ac)
    {
        Span<int> coef = stackalloc int[64];
        Span<float> tmp = stackalloc float[64];

        // DCT 2D separable: filas y luego columnas.
        for (int y = 0; y < 8; y++)
        {
            for (int u = 0; u < 8; u++)
            {
                float s = 0;
                for (int x = 0; x < 8; x++) s += block[y * 8 + x] * Cos[x, u];
                tmp[y * 8 + u] = s * (u == 0 ? 0.70710678f : 1f) * 0.5f;
            }
        }
        for (int u = 0; u < 8; u++)
        {
            for (int v = 0; v < 8; v++)
            {
                float s = 0;
                for (int y = 0; y < 8; y++) s += tmp[y * 8 + u] * Cos[y, v];
                float value = s * (v == 0 ? 0.70710678f : 1f) * 0.5f;
                coef[v * 8 + u] = (int)MathF.Round(value / quant[v * 8 + u]);
            }
        }

        int dcValue = coef[0];
        WriteValue(bits, dc, 0, dcValue - prevDc, isDc: true);

        int run = 0;
        for (int k = 1; k < 64; k++)
        {
            int c = coef[ZigZag[k]];
            if (c == 0)
            {
                run++;
                continue;
            }
            while (run > 15)
            {
                bits.Write(ac[0xF0].Code, ac[0xF0].Length); // ZRL
                run -= 16;
            }
            WriteValue(bits, ac, run, c, isDc: false);
            run = 0;
        }
        if (run > 0) bits.Write(ac[0x00].Code, ac[0x00].Length); // EOB
        return dcValue;
    }

    private static void WriteValue(BitWriter bits, (ushort Code, byte Length)[] table, int run, int value, bool isDc)
    {
        int abs = Math.Abs(value);
        int size = 0;
        while (abs >> size != 0) size++;
        int symbol = isDc ? size : (run << 4) | size;
        var (code, length) = table[symbol];
        if (length == 0) throw new InvalidOperationException("Símbolo Huffman no definido.");
        bits.Write(code, length);
        if (size > 0)
        {
            int extra = value >= 0 ? value : value + (1 << size) - 1;
            bits.Write((uint)extra, size);
        }
    }

    private static (ushort Code, byte Length)[] BuildHuffman(byte[] counts, byte[] values)
    {
        var table = new (ushort, byte)[256];
        int code = 0, k = 0;
        for (int length = 1; length <= 16; length++)
        {
            for (int i = 0; i < counts[length - 1]; i++) table[values[k++]] = ((ushort)code++, (byte)length);
            code <<= 1;
        }
        return table;
    }

    private static void WriteHeaders(Stream s, int width, int height, int channels, byte[] qLuma, byte[] qChroma)
    {
        s.Write([0xFF, 0xD8]); // SOI
        s.Write([0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0]); // APP0 JFIF

        // DQT
        int tables = channels == 1 ? 1 : 2;
        s.Write([0xFF, 0xDB, 0, (byte)(2 + 65 * tables)]);
        s.WriteByte(0);
        for (int i = 0; i < 64; i++) s.WriteByte(qLuma[ZigZag[i]]);
        if (channels == 3)
        {
            s.WriteByte(1);
            for (int i = 0; i < 64; i++) s.WriteByte(qChroma[ZigZag[i]]);
        }

        // SOF0
        s.Write([0xFF, 0xC0, 0, (byte)(8 + 3 * channels), 8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, (byte)channels]);
        if (channels == 1)
        {
            s.Write([1, 0x11, 0]);
        }
        else
        {
            s.Write([1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1]);
        }

        // DHT
        WriteHuffman(s, 0x00, DcLumaBits, DcLumaVals);
        WriteHuffman(s, 0x10, AcLumaBits, AcLumaVals);
        if (channels == 3)
        {
            WriteHuffman(s, 0x01, DcChromaBits, DcChromaVals);
            WriteHuffman(s, 0x11, AcChromaBits, AcChromaVals);
        }

        // SOS
        if (channels == 1)
        {
            s.Write([0xFF, 0xDA, 0, 8, 1, 1, 0x00, 0, 63, 0]);
        }
        else
        {
            s.Write([0xFF, 0xDA, 0, 12, 3, 1, 0x00, 2, 0x11, 3, 0x11, 0, 63, 0]);
        }
    }

    private static void WriteHuffman(Stream s, byte classAndId, byte[] counts, byte[] values)
    {
        int length = 2 + 1 + 16 + values.Length;
        s.Write([0xFF, 0xC4, (byte)(length >> 8), (byte)length, classAndId]);
        s.Write(counts);
        s.Write(values);
    }

    private sealed class BitWriter(Stream output)
    {
        private uint _buffer;
        private int _count;

        public void Write(uint value, int length)
        {
            for (int i = length - 1; i >= 0; i--)
            {
                _buffer = (_buffer << 1) | ((value >> i) & 1);
                if (++_count == 8) Emit();
            }
        }

        private void Emit()
        {
            byte b = (byte)_buffer;
            output.WriteByte(b);
            if (b == 0xFF) output.WriteByte(0x00); // relleno obligatorio
            _buffer = 0;
            _count = 0;
        }

        public void Flush()
        {
            while (_count != 0) Write(1, 1); // completar con unos
        }
    }
}
