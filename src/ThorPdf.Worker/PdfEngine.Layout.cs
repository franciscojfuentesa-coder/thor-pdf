using System.Text;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

internal sealed partial class PdfEngine
{
    /// <summary>
    /// Palabras de la página con su caja (relativa a la página tal como se ve) y tamaño de letra, para reconstruir
    /// tablas y párrafos al convertir a Excel, Word o PowerPoint. En horizontal se usa la caja ajustada del glifo; en
    /// vertical, la holgada (altura de la línea), para que comas y guiones queden en su línea.
    /// </summary>
    public PageLayout GetPageLayout(ExtractTextRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        if (FPDF_GetPageSizeByIndex(_document, request.PageIndex, out double pageWidth, out double pageHeight) == 0 || pageWidth < 1 || pageHeight < 1)
        {
            throw new EngineException(WorkerErrorCode.PageError, $"No se pudo leer el tamaño de la página {request.PageIndex + 1}.");
        }
        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero)
        {
            throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        }
        // FPDF_GetPageSizeByIndex ya entrega el tamaño visible (con /Rotate aplicado), igual que Normalize.
        float visibleWidth = (float)pageWidth, visibleHeight = (float)pageHeight;

        IntPtr text = IntPtr.Zero;
        var words = new List<LayoutWord>();
        try
        {
            text = FPDFText_LoadPage(page);
            if (text == IntPtr.Zero) return new PageLayout(visibleWidth, visibleHeight, []);
            int n = Math.Min(FPDFText_CountChars(text), Limits.MaxPageTextChars);

            var sb = new StringBuilder();
            float x0 = 0, y0 = 0, x1 = 0, y1 = 0, size = 0;
            void Flush()
            {
                if (sb.Length > 0 && words.Count < Limits.MaxLayoutWords)
                {
                    words.Add(new LayoutWord(sb.ToString(), x0, y0, x1, y1, Math.Clamp(size, 0f, 2000f)));
                }
                sb.Clear();
            }

            for (int i = 0; i < n && words.Count < Limits.MaxLayoutWords; i++)
            {
                uint cp = FPDFText_GetUnicode(text, i);
                if (cp == 2) cp = '-'; // guion de corte al final de la línea (PDFium lo marca con 0x02)
                if (cp == 0 || cp < 0x20 || cp is 0xFFFE or 0xFFFF || cp > 0x10FFFF || (cp <= 0xFFFF && char.IsWhiteSpace((char)cp)))
                {
                    Flush();
                    continue;
                }
                if (FPDFText_GetCharBox(text, i, out double l, out double r, out double b, out double t) == 0) continue;
                if (FPDFText_GetLooseCharBox(text, i, out FS_RECTF loose) != 0 && loose.Top > loose.Bottom)
                {
                    (t, b) = (loose.Top, loose.Bottom);
                }
                var box = Normalize(page, l, t, r, b, 0);
                float cx0 = box.X, cy0 = box.Y, cx1 = box.X + box.Width, cy1 = box.Y + box.Height;
                float fs = VisibleFontSize(text, i);

                if (sb.Length > 0)
                {
                    float height = Math.Max(y1 - y0, cy1 - cy0);
                    float gap = cx0 - x1;
                    bool otherLine = Math.Abs((cy0 + cy1) / 2 - (y0 + y1) / 2) > 0.5f * height;
                    // PDFium ya pone un espacio entre las palabras. Aquí se separa solo un salto grande que no marcó: con menos, una
                    // palabra de letras espaciadas quedaba partida («A g e n d a»).
                    bool farApart = gap > Math.Max(fs, size) / visibleWidth || cx1 < x0;
                    if (otherLine || farApart || sb.Length >= Limits.MaxLayoutWordChars - 2) Flush();
                }
                if (sb.Length == 0)
                {
                    (x0, y0, x1, y1, size) = (cx0, cy0, cx1, cy1, fs);
                }
                else
                {
                    x0 = Math.Min(x0, cx0); y0 = Math.Min(y0, cy0); x1 = Math.Max(x1, cx1); y1 = Math.Max(y1, cy1);
                    size = Math.Max(size, fs);
                }
                if (cp is >= 0xD800 and <= 0xDFFF) sb.Append((char)cp);
                else sb.Append(char.ConvertFromUtf32((int)cp));
            }
            Flush();
        }
        finally
        {
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
        return new PageLayout(visibleWidth, visibleHeight, [.. words]);
    }

    /// <summary>
    /// El tamaño con que se ve la letra. Muchos PDF (los que salen de PowerPoint, por ejemplo) la declaran de tamaño 1 y la agrandan con una
    /// escala: sin contarla, cada letra parecía estar lejos de la siguiente y cada palabra, en otra columna.
    /// </summary>
    private static float VisibleFontSize(IntPtr text, int index)
    {
        double size = FPDFText_GetFontSize(text, index);
        if (FPDFText_GetMatrix(text, index, out var m) != 0)
        {
            double scale = Math.Sqrt((double)m.C * m.C + (double)m.D * m.D);
            if (double.IsFinite(scale) && scale > 0) size *= scale;
        }
        return double.IsFinite(size) && size > 0 ? (float)Math.Min(size, 2000) : 0;
    }
}
