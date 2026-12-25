using System.Buffers.Binary;

namespace ThorPdf.Core.Imaging;

/// <summary>
/// Datos básicos de un JPEG leídos de sus cabeceras, sin decodificar la imagen: tamaño, componentes de color,
/// resolución (JFIF) y orientación (EXIF, la que ponen los teléfonos al sacar fotos en vertical).
/// </summary>
public readonly record struct JpegInfo(int Width, int Height, int Components, double DpiX, double DpiY, int Orientation)
{
    public static bool LooksLikeJpeg(ReadOnlySpan<byte> data) => data.Length > 4 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

    public static bool TryParse(ReadOnlySpan<byte> data, out JpegInfo info)
    {
        info = default;
        if (!LooksLikeJpeg(data)) return false;
        double dpiX = 0, dpiY = 0;
        int orientation = 1;
        int pos = 2;
        while (pos + 4 <= data.Length)
        {
            if (data[pos] != 0xFF) return false;
            byte marker = data[pos + 1];
            if (marker == 0xFF) { pos++; continue; } // relleno
            if (marker is 0xD8 or 0x01 || (marker >= 0xD0 && marker <= 0xD7)) { pos += 2; continue; }
            if (marker is 0xD9 or 0xDA) return false; // fin o datos sin haber visto el tamaño
            int length = BinaryPrimitives.ReadUInt16BigEndian(data[(pos + 2)..]);
            if (length < 2 || pos + 2 + length > data.Length) return false;
            var segment = data.Slice(pos + 4, length - 2);

            if (marker == 0xE0 && segment.Length >= 12 && segment[..5].SequenceEqual("JFIF\0"u8))
            {
                int units = segment[7];
                int x = BinaryPrimitives.ReadUInt16BigEndian(segment[8..]), y = BinaryPrimitives.ReadUInt16BigEndian(segment[10..]);
                double factor = units switch { 1 => 1, 2 => 2.54, _ => 0 };
                if (factor > 0 && x > 0 && y > 0) { dpiX = x * factor; dpiY = y * factor; }
            }
            else if (marker == 0xE1 && segment.Length > 14 && segment[..6].SequenceEqual("Exif\0\0"u8))
            {
                orientation = ExifOrientation(segment[6..]);
            }
            else if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC))
            {
                if (segment.Length < 6) return false;
                int height = BinaryPrimitives.ReadUInt16BigEndian(segment[1..]);
                int width = BinaryPrimitives.ReadUInt16BigEndian(segment[3..]);
                int components = segment[5];
                if (width <= 0 || height <= 0 || components is not (1 or 3 or 4)) return false;
                info = new JpegInfo(width, height, components, dpiX, dpiY, orientation);
                return true;
            }
            pos += 2 + length;
        }
        return false;
    }

    /// <summary>Etiqueta 0x0112 del primer directorio EXIF (1..8); 1 si no está o es inválida.</summary>
    private static int ExifOrientation(ReadOnlySpan<byte> tiff)
    {
        if (tiff.Length < 8) return 1;
        bool little = tiff[0] == 'I' && tiff[1] == 'I';
        if (!little && !(tiff[0] == 'M' && tiff[1] == 'M')) return 1;
        uint ifd = U32(tiff, 4, little);
        if (ifd < 8 || ifd + 2 > tiff.Length) return 1;
        int count = U16(tiff, (int)ifd, little);
        for (int i = 0; i < count; i++)
        {
            int entry = (int)ifd + 2 + i * 12;
            if (entry + 12 > tiff.Length) return 1;
            if (U16(tiff, entry, little) == 0x0112)
            {
                int value = U16(tiff, entry + 8, little);
                return value is >= 1 and <= 8 ? value : 1;
            }
        }
        return 1;
    }

    private static ushort U16(ReadOnlySpan<byte> s, int at, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(s[at..]) : BinaryPrimitives.ReadUInt16BigEndian(s[at..]);

    private static uint U32(ReadOnlySpan<byte> s, int at, bool little) =>
        little ? BinaryPrimitives.ReadUInt32LittleEndian(s[at..]) : BinaryPrimitives.ReadUInt32BigEndian(s[at..]);
}

/// <summary>Colocación de una imagen en la página según su orientación EXIF.</summary>
public static class ImagePlacement
{
    /// <summary>La orientación que resulta de girarla además esos cuartos de vuelta a la derecha.</summary>
    public static int Turn(int orientation, int quarters)
    {
        int[] turns = orientation is 2 or 4 or 5 or 7 ? [2, 7, 4, 5] : [1, 6, 3, 8]; // reflejadas o no
        return turns[(Array.IndexOf(turns, orientation is >= 1 and <= 8 ? orientation : 1) + (quarters % 4 + 4)) % 4];
    }

    /// <summary>Las orientaciones 5 a 8 intercambian ancho y alto al mostrarse.</summary>
    public static bool SwapsAxes(int orientation) => orientation is >= 5 and <= 8;

    /// <summary>
    /// Matriz PDF (a b c d e f) que lleva el cuadrado unidad de la imagen al rectángulo (x, y, w, h) de la página, con
    /// la imagen girada o volteada según la orientación EXIF. w y h son las medidas tal como se ve.
    /// </summary>
    public static (double A, double B, double C, double D, double E, double F) Matrix(int orientation, double x, double y, double w, double h) => orientation switch
    {
        2 => (-w, 0, 0, h, x + w, y),
        3 => (-w, 0, 0, -h, x + w, y + h),
        4 => (w, 0, 0, -h, x, y + h),
        5 => (0, -h, -w, 0, x + w, y + h),
        6 => (0, -h, w, 0, x, y + h),
        7 => (0, h, w, 0, x, y),
        8 => (0, h, -w, 0, x + w, y),
        _ => (w, 0, 0, h, x, y),
    };
}
