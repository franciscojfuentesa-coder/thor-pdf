using System.Globalization;
using System.Text;

namespace ThorPdf.Core.Pdf;

/// <summary>
/// PDF sintético para la prueba de memoria (y las pruebas automáticas): N páginas A4 con un título, varios párrafos de
/// texto, una tabla de rectángulos y un dibujo vectorial, todo con objetos propios por página (como un documento
/// real). No contiene datos personales.
/// </summary>
public static class TestDocument
{
    public static byte[] Build(int pages)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pages, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pages, 20000);
        var ms = new MemoryStream();
        var offsets = new List<long>();
        void Write(string s)
        {
            byte[] b = Encoding.Latin1.GetBytes(s);
            ms.Write(b, 0, b.Length);
        }
        void Obj(int num, string body)
        {
            while (offsets.Count < num) offsets.Add(0);
            offsets[num - 1] = ms.Position;
            Write($"{num} 0 obj\n{body}\nendobj\n");
        }

        Write("%PDF-1.7\n%\u00e2\u00e3\u00cf\u00d3\n");
        // 1 catálogo, 2 árbol de páginas, 3 y 4 fuentes; cada página usa 2 objetos (página + contenido) desde el 5.
        var kids = new StringBuilder();
        for (int i = 0; i < pages; i++) kids.Append(CultureInfo.InvariantCulture, $"{5 + i * 2} 0 R ");
        Obj(1, "<< /Type /Catalog /Pages 2 0 R >>");
        Obj(2, $"<< /Type /Pages /Kids [{kids}] /Count {pages} >>");
        Obj(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        Obj(4, "<< /Type /Font /Subtype /Type1 /BaseFont /Times-Roman /Encoding /WinAnsiEncoding >>");
        for (int i = 0; i < pages; i++)
        {
            int pageNum = 5 + i * 2;
            string content = PageContent(i + 1, pages);
            Obj(pageNum, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] " +
                         $"/Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {pageNum + 1} 0 R >>");
            Obj(pageNum + 1, $"<< /Length {Encoding.Latin1.GetByteCount(content)} >>\nstream\n{content}\nendstream");
        }
        long xref = ms.Position;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (long o in offsets) Write($"{o:D10} 00000 n \n");
        Write($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static readonly string[] Sentences =
    [
        "La cooperativa registro una temporada estable y amplio sus invernaderos del sector norte.",
        "Las ventas a almacenes de barrio crecieron y la feria de los sabados se consolido.",
        "El huerto escolar recibio visitas guiadas durante todo el ano.",
        "Se propone sumar variedades de temporada larga y talleres abiertos de semillas.",
        "Los costos de riego bajaron gracias al nuevo sistema por goteo.",
        "Este documento es un ejemplo ficticio generado por THOR PDF para medir la memoria.",
    ];

    private static string PageContent(int number, int total)
    {
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        sb.Append(ci, $"0.15 0.32 0.5 rg 0 792 595 50 re f\n");
        sb.Append(ci, $"BT /F1 20 Tf 1 1 1 rg 50 810 Td (Informe de prueba - pagina {number} de {total}) Tj ET\n");
        double y = 750;
        for (int p = 0; p < 5; p++)
        {
            sb.Append(ci, $"BT /F2 11 Tf 0 0 0 rg 13.5 TL 50 {y:0} Td\n");
            for (int l = 0; l < 6; l++)
            {
                string line = Sentences[(number + p + l) % Sentences.Length];
                sb.Append(ci, $"({line}) Tj T*\n");
            }
            sb.Append("ET\n");
            y -= 6 * 13.5 + 12;
        }
        // Tabla y gráfico de barras vectoriales.
        for (int r = 0; r < 6; r++)
        {
            double w = 80 + (number * 37 + r * 53) % 300;
            sb.Append(ci, $"0.2 0.4 0.7 rg 150 {y - r * 18:0} {w:0} 12 re f\n");
            sb.Append(ci, $"BT /F1 9 Tf 0 0 0 rg 50 {y - r * 18 + 2:0} Td (Fila {r + 1}) Tj ET\n");
        }
        sb.Append(ci, $"0.8 0.3 0.2 RG 2 w 50 100 m 150 {140 + number % 60} l 250 120 l 350 {160 - number % 40} l 450 130 l 545 170 l S\n");
        return sb.ToString();
    }
}
