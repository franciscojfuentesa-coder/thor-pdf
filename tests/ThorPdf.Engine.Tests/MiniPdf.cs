using System.IO;
using System.IO.Compression;
using System.Text;

namespace ThorPdf.Engine.Tests;

/// <summary>Arma PDF mínimos y válidos (con tabla xref correcta) para las pruebas, sin dependencias.</summary>
internal static class MiniPdf
{
    private static readonly Encoding Latin1 = Encoding.Latin1;

    public static byte[] Obj(string body) => Latin1.GetBytes(body);

    public static byte[] Stream(string dict, byte[] data) =>
        [.. Latin1.GetBytes($"<< {dict} /Length {data.Length} >>\nstream\n"), .. data, .. Latin1.GetBytes("\nendstream")];

    public static byte[] Stream(string dict, string data) => Stream(dict, Latin1.GetBytes(data));

    public static byte[] Flate(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.SmallestSize, leaveOpen: true)) z.Write(data);
        return ms.ToArray();
    }

    /// <summary>Objetos numerados desde 1; el 1 es el catálogo.</summary>
    public static byte[] Build(IReadOnlyList<byte[]> objects, string trailerExtra = "")
    {
        using var ms = new MemoryStream();
        void W(string s) { var b = Latin1.GetBytes(s); ms.Write(b); }
        W("%PDF-1.7\n%\u00e2\u00e3\u00cf\u00d3\n");
        var offsets = new long[objects.Count + 1];
        for (int i = 0; i < objects.Count; i++)
        {
            offsets[i + 1] = ms.Position;
            W($"{i + 1} 0 obj\n");
            ms.Write(objects[i]);
            W("\nendobj\n");
        }
        long xref = ms.Position;
        W($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        for (int i = 1; i <= objects.Count; i++) W($"{offsets[i]:D10} 00000 n \n");
        W($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R {trailerExtra} >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    public const string Secret = "ANA-SECRETA-7731";
    public const string AttachmentSecret = "ADJUNTO-SECRETO-42";
    public const string FieldSecret = "VALOR-SECRETO-55";
    public const string LayerSecret = "CAPA-OCULTA-99";
    public const string PrivateSecret = "DATO-PRIVADO-13";

    private const string Font = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>";

    /// <summary>
    /// Documento con datos ocultos de todo tipo: texto con un secreto (repetido en la página 2 si se pide), información
    /// y XMP con el secreto, JavaScript al abrir, acción de página, adjunto y datos privados de aplicación.
    /// </summary>
    public static byte[] SecretDocument(bool secretOnPage2 = false) => Build(
    [
        Obj("<< /Type /Catalog /Pages 2 0 R /Metadata 7 0 R /OpenAction 8 0 R " +
            "/Names << /EmbeddedFiles << /Names [(adjunto.txt) 9 0 R] >> /JavaScript << /Names [(js) 8 0 R] >> >> " +
            $"/PieceInfo << /App << /Private ({PrivateSecret}) >> >> >>"),
        Obj("<< /Type /Pages /Kids [3 0 R 11 0 R] /Count 2 >>"),
        Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R " +
            $"/AA << /O 8 0 R >> /PieceInfo << /App << /Private ({PrivateSecret}) >> >> >>"),
        Stream("", $"BT /F1 18 Tf 72 700 Td (Nombre: {Secret}) Tj ET\nBT /F1 18 Tf 72 600 Td (Texto visible) Tj ET"),
        Obj(Font),
        Obj($"<< /Title (Informe {Secret}) /Author ({Secret}) /Producer (Generador de prueba) >>"),
        Stream("/Type /Metadata /Subtype /XML", $"<x:xmpmeta xmlns:x='adobe:ns:meta/'><dc:title>{Secret}</dc:title></x:xmpmeta>"),
        Obj("<< /S /JavaScript /JS (app.alert\\(1\\)) >>"),
        Obj("<< /Type /Filespec /F (adjunto.txt) /EF << /F 10 0 R >> >>"),
        Stream("/Type /EmbeddedFile", AttachmentSecret),
        Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 12 0 R >>"),
        Stream("", secretOnPage2 ? $"BT /F1 18 Tf 72 700 Td (Firma: {Secret}) Tj ET" : "BT /F1 18 Tf 72 700 Td (Pagina dos) Tj ET"),
    ], "/Info 6 0 R");

    /// <summary>Formulario con un campo de texto rellenado (valor, valor por defecto y apariencia con el texto).</summary>
    public static byte[] FormDocument() => Build(
    [
        Obj("<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [6 0 R] /DA (/Helv 0 Tf 0 g) /DR << /Font << /Helv 5 0 R >> >> >> >>"),
        Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
        Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R /Annots [6 0 R] >>"),
        Stream("", "BT /F1 12 Tf 72 760 Td (Formulario de prueba) Tj ET"),
        Obj(Font),
        Obj($"<< /Type /Annot /Subtype /Widget /FT /Tx /T (nombre) /V ({FieldSecret}) /DV ({FieldSecret}) /Rect [72 700 300 720] " +
            "/P 3 0 R /F 4 /DA (/Helv 12 Tf 0 g) /AP << /N 7 0 R >> >>"),
        Stream("/Type /XObject /Subtype /Form /BBox [0 0 228 20] /Resources << /Font << /Helv 5 0 R >> >>",
            $"/Tx BMC BT /Helv 12 Tf 2 5 Td ({FieldSecret}) Tj ET EMC"),
    ]);

    /// <summary>Página con una capa oculta al abrir que contiene un secreto.</summary>
    public static byte[] LayerDocument() => Build(
    [
        Obj("<< /Type /Catalog /Pages 2 0 R /OCProperties << /OCGs [6 0 R] /D << /OFF [6 0 R] /Order [6 0 R] >> >> >>"),
        Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
        Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> /Properties << /OC1 6 0 R >> >> /Contents 4 0 R >>"),
        Stream("", $"BT /F1 14 Tf 72 700 Td (Visible) Tj ET\n/OC /OC1 BDC BT /F1 14 Tf 72 650 Td ({LayerSecret}) Tj ET EMC"),
        Obj(Font),
        Obj("<< /Type /OCG /Name (Notas internas) >>"),
    ]);
}
