using System.IO;
using System.Text;

namespace ThorPdf.App.Tests;

/// <summary>PDF ficticio y liviano: texto con tildes, páginas de varios tamaños, índice y un enlace interno en la primera página.</summary>
internal static class SamplePdf
{
    public static void Write(string path, int pages, Func<int, string[]>? lines = null, bool mixedSizes = false, int linkTo = 0)
    {
        lines ??= i => [$"Página {i} de ejemplo", "Esta pagina va sin tilde.", "El año nuevo y la canción."];
        using var file = File.Create(path);
        var offsets = new List<long>();
        void W(string s) => file.Write(Encoding.Latin1.GetBytes(s));
        void Obj(string s) { offsets.Add(file.Position); W($"{offsets.Count} 0 obj\n{s}\nendobj\n"); }
        W("%PDF-1.7\n");
        const int First = 6; // página i: objetos First + 2i y First + 2i + 1
        Obj("<< /Type /Catalog /Pages 2 0 R /Outlines 4 0 R >>");
        Obj($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(i => $"{First + i * 2} 0 R"))}] >>");
        Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        Obj("<< /Type /Outlines /First 5 0 R /Last 5 0 R /Count 1 >>");
        Obj($"<< /Title (Al final) /Parent 4 0 R /Dest [{First + (pages - 1) * 2} 0 R /Fit] >>");
        for (int i = 0; i < pages; i++)
        {
            var (w, h) = !mixedSizes ? (595, 842) : (i % 3) switch { 0 => (595, 842), 1 => (842, 595), _ => (420, 595) };
            string link = i == 0 && linkTo > 0
                ? $" /Annots [<< /Type /Annot /Subtype /Link /Rect [60 {h - 200} 260 {h - 170}] /Border [0 0 0] /Dest [{First + (linkTo - 1) * 2} 0 R /Fit] >>]" : "";
            Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {w} {h}] /Resources << /Font << /F1 3 0 R >> >> /Contents {First + i * 2 + 1} 0 R{link} >>");
            string content = $"BT /F1 16 Tf 60 {h - 80} Td 24 TL " + string.Concat(lines(i + 1).Select(l => $"({l}) Tj T* ")) + "ET";
            Obj($"<< /Length {Encoding.Latin1.GetByteCount(content)} >>\nstream\n{content}\nendstream");
        }
        long xref = file.Position;
        W($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (long o in offsets) W($"{o:D10} 00000 n \n");
        W($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }
}
