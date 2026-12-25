using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace ThorPdf.Movil;

/// <summary>PDFium entrega azul, verde, rojo; Android usa rojo, verde, azul y opacidad.</summary>
public static class Pixels
{
    public static void ToAndroid(ReadOnlySpan<byte> bgrx, Span<byte> rgba)
    {
        if (rgba.Length < bgrx.Length || bgrx.Length % 4 != 0) throw new ArgumentException("El destino no alcanza.", nameof(rgba));
        int i = 0;
        if (Vector128.IsHardwareAccelerated)
        {
            var order = Vector128.Create((byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15);
            var opaque = Vector128.Create(0xFF000000u).AsByte();
            for (; i + 16 <= bgrx.Length; i += 16) (Vector128.Shuffle(Vector128.Create(bgrx.Slice(i, 16)), order) | opaque).CopyTo(rgba[i..]);
        }
        var from = MemoryMarshal.Cast<byte, uint>(bgrx[i..]);
        var to = MemoryMarshal.Cast<byte, uint>(rgba[i..]);
        for (int p = 0; p < from.Length; p++)
        {
            uint c = from[p];
            to[p] = 0xFF000000 | (c & 0xFF00) | (c >> 16 & 0xFF) | (c & 0xFF) << 16;
        }
    }
}
