using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Engine.Tests;

/// <summary>Documentos ficticios para el OCR: páginas digitales, escaneadas y mezclas de las dos.</summary>
internal static class ScanPdf
{
    public static readonly string[] Lines =
    [
        "Contrato ficticio de arriendo", "La persona arrendataria pagara cada mes", "la suma de 450000 pesos el quinto dia", "y mantendra la casa en buen estado.",
        "Las partes firman en dos ejemplares", "sin valor legal, solo para probar.",
    ];

    /// <summary>Renglones como texto digital, desde arriba.</summary>
    public static string Text(params string[] lines) => string.Concat(lines.Select((l, i) => $"BT /F1 18 Tf 72 {740 - 34 * i} Td ({l}) Tj ET\n"));

    public const string Picture = "q 595 0 0 842 0 0 cm /Im1 Do Q\n";

    /// <summary>El texto invisible que deja un programa de OCR.</summary>
    public static string Layer(params string[] lines) => string.Concat(lines.Select((l, i) => $"BT 3 Tr /F1 18 Tf 72 {740 - 34 * i} Td ({l}) Tj ET\n"));

    /// <summary>Un documento con esos contenidos; <see cref="Picture"/> pone en ellos la imagen.</summary>
    public static byte[] Document(byte[]? picture, params string[] pages)
    {
        var objects = new List<byte[]>
        {
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj($"<< /Type /Pages /Count {pages.Length} /Kids [{string.Join(' ', pages.Select((_, i) => $"{5 + 2 * i} 0 R"))}] >>"),
            MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            picture is null ? MiniPdf.Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8", [255])
                : MiniPdf.Stream($"/Type /XObject /Subtype /Image /Width {Width} /Height {Height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode", picture),
        };
        for (int i = 0; i < pages.Length; i++)
        {
            objects.Add(MiniPdf.Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> /XObject << /Im1 4 0 R >> >> /Contents {6 + 2 * i} 0 R >>"));
            objects.Add(MiniPdf.Stream("", pages[i]));
        }
        return MiniPdf.Build(objects);
    }

    public const int Width = 1240, Height = 1754;

    /// <summary>Una página dibujada, como la dejaría un escáner a 150 ppp.</summary>
    public static byte[] Scan(PageBitmap page)
    {
        var rgb = new byte[page.Width * page.Height * 3];
        for (int i = 0, s = page.Offset; i < rgb.Length; i += 3, s += 4) (rgb[i], rgb[i + 1], rgb[i + 2]) = (page.Pixels[s + 2], page.Pixels[s + 1], page.Pixels[s]);
        return JpegEncoder.Encode(rgb, page.Width, page.Height, 3, 85);
    }
}
