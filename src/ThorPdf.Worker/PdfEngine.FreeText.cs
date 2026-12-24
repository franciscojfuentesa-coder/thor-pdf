using System.Globalization;
using System.Text;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

internal sealed partial class PdfEngine
{
    /// <summary>
    /// Cuadro de texto libre (anotación FreeText). Su apariencia se dibuja con los contornos de las letras de
    /// Helvetica como trazos vectoriales, sin depender de fuentes: se ve igual en Edge, Acrobat, Chrome o THOR, y
    /// además se guardan el texto (/Contents) y el estilo (/DA) para que Acrobat pueda editarlo.
    /// El texto queda derecho tal como se ve la página aunque esta tenga giro propio (/Rotate).
    /// </summary>
    public void AddFreeText(AddFreeTextRequest request)
    {
        IntPtr page = LoadPageForAnnotation(request.PageIndex);
        IntPtr font = IntPtr.Zero;
        try
        {
            font = FPDFText_LoadStandardFont(_document, "Helvetica");
            if (font == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo cargar la fuente del texto.");
            float size = request.FontSize;

            // Marco visual: origen en el clic, «derecha» y «abajo» tal como se ve la página, en coordenadas PDF.
            var origin = ToPage(page, request.X, request.Y);
            var (rx, ry) = Unit(origin, ToPage(page, Math.Min(1, request.X + 0.01f), request.Y), 1, 0);
            var (dx, dy) = Unit(origin, ToPage(page, request.X, Math.Min(1, request.Y + 0.01f)), 0, -1);
            var left = ToPage(page, 0, request.Y);
            var right = ToPage(page, 1, request.Y);
            float pageWidth = MathF.Sqrt(Sq(right.X - left.X) + Sq(right.Y - left.Y));
            const float Pad = 3;
            float maxLine = Math.Max(size * 2, request.Width * pageWidth - 2 * Pad);

            var widths = new Dictionary<char, float>();
            float Width(char c)
            {
                if (!widths.TryGetValue(c, out float w))
                {
                    w = FPDFFont_GetGlyphWidth(font, c, size, out float gw) != 0 && float.IsFinite(gw) && gw >= 0 ? gw : 0;
                    widths[c] = w;
                }
                return w;
            }

            var lines = Layout(request.Text, maxLine, Width);
            if (lines.Count > 400) throw new EngineException(WorkerErrorCode.InvalidRequest, "El texto es demasiado largo para un cuadro.");
            float leading = size * 1.2f;
            float boxW = lines.Max(l => l.Sum(Width)) + 2 * Pad;
            float boxH = lines.Count * leading + 2 * Pad;

            // Punto local (x a la derecha, y hacia arriba desde la esquina superior izquierda) → página.
            (float X, float Y) Map(float x, float y) => (origin.X + rx * x - dx * y, origin.Y + ry * x - dy * y);

            uint r = (request.Rgb >> 16) & 0xFF, g = (request.Rgb >> 8) & 0xFF, b = request.Rgb & 0xFF;
            var ops = new StringBuilder();
            ops.Append(Num(r / 255f)).Append(' ').Append(Num(g / 255f)).Append(' ').Append(Num(b / 255f)).Append(" rg\n");
            float baseline = -Pad - size * 0.93f;
            foreach (string line in lines)
            {
                float x = Pad;
                foreach (char c in line)
                {
                    AppendGlyph(ops, font, c, size, x, baseline, Map);
                    x += Width(c);
                }
                baseline -= leading;
            }
            ops.Append("f\n");

            var corners = new[] { Map(0, 0), Map(boxW, 0), Map(0, -boxH), Map(boxW, -boxH) };
            var rect = new FS_RECTF
            {
                Left = corners.Min(p => p.X),
                Right = corners.Max(p => p.X),
                Bottom = corners.Min(p => p.Y),
                Top = corners.Max(p => p.Y),
            };

            IntPtr annot = FPDFPage_CreateAnnot(page, FPDF_ANNOT_FREETEXT);
            if (annot == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo crear el cuadro de texto.");
            try
            {
                // El recuadro va antes que la apariencia: PDFium toma el recuadro como BBox de la apariencia.
                FPDFAnnot_SetRect(annot, ref rect);
                FPDFAnnot_SetFlags(annot, FPDF_ANNOT_FLAG_PRINT);
                _ = FPDFAnnot_SetBorder(annot, 0, 0, 0);
                FPDFAnnot_SetStringValue(annot, "Contents", request.Text);
                Sign(annot, request.Mark);
                FPDFAnnot_SetStringValue(annot, "DA",
                    $"/Helv {Num(size)} Tf {Num(r / 255f)} {Num(g / 255f)} {Num(b / 255f)} rg");
                if (FPDFAnnot_SetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL, ops.ToString()) == 0)
                {
                    throw new EngineException(WorkerErrorCode.PageError, "No se pudo dibujar el cuadro de texto.");
                }
            }
            finally
            {
                FPDFPage_CloseAnnot(annot);
            }
            PushUndo(request.PageIndex, 1, []);
        }
        finally
        {
            if (font != IntPtr.Zero) FPDFFont_Close(font);
            FPDF_ClosePage(page);
        }
    }

    private static float Sq(float v) => v * v;

    private static (float X, float Y) Unit((float X, float Y) a, (float X, float Y) b, float fx, float fy)
    {
        float vx = b.X - a.X, vy = b.Y - a.Y, len = MathF.Sqrt(vx * vx + vy * vy);
        return len > 1e-4f ? (vx / len, vy / len) : (fx, fy);
    }

    private static string Num(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Reparte el texto en líneas del ancho dado: corta entre palabras y, si una palabra no cabe, por letras.</summary>
    internal static List<string> Layout(string text, float maxWidth, Func<char, float> width)
    {
        var lines = new List<string>();
        string clean = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace('\t', ' ');
        foreach (string para in clean.Split('\n'))
        {
            var current = new StringBuilder();
            float currentWidth = 0;
            foreach (string word in para.Split(' '))
            {
                float wordWidth = word.Sum(width);
                float space = current.Length > 0 ? width(' ') : 0;
                if (current.Length > 0 && currentWidth + space + wordWidth > maxWidth)
                {
                    lines.Add(current.ToString());
                    current.Clear();
                    currentWidth = 0;
                    space = 0;
                }
                if (wordWidth > maxWidth)
                {
                    // Palabra más larga que la línea: se corta por letras.
                    foreach (char c in word)
                    {
                        float cw = width(c);
                        if (current.Length > 0 && currentWidth + cw > maxWidth)
                        {
                            lines.Add(current.ToString());
                            current.Clear();
                            currentWidth = 0;
                        }
                        current.Append(c);
                        currentWidth += cw;
                    }
                    continue;
                }
                if (space > 0) current.Append(' ');
                current.Append(word);
                currentWidth += space + wordWidth;
            }
            lines.Add(current.ToString());
        }
        while (lines.Count > 1 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    /// <summary>Añade el contorno de una letra (curvas de Bézier y rectas) a la apariencia.</summary>
    private static void AppendGlyph(StringBuilder ops, IntPtr font, char c, float size, float x0, float y0,
        Func<float, float, (float X, float Y)> map)
    {
        if (char.IsWhiteSpace(c)) return;
        IntPtr path = FPDFFont_GetGlyphPath(font, c, size);
        if (path == IntPtr.Zero) return;
        int count = FPDFGlyphPath_CountGlyphSegments(path);
        int pending = 0;
        for (int i = 0; i < count; i++)
        {
            IntPtr seg = FPDFGlyphPath_GetGlyphPathSegment(path, i);
            if (seg == IntPtr.Zero || FPDFPathSegment_GetPoint(seg, out float gx, out float gy) == 0) continue;
            // Los contornos vienen en unidades de 1 punto de letra: se escalan al tamaño pedido.
            var (px, py) = map(x0 + gx * size, y0 + gy * size);
            ops.Append(Num(px)).Append(' ').Append(Num(py));
            switch (FPDFPathSegment_GetType(seg))
            {
                case FPDF_SEGMENT_MOVETO:
                    ops.Append(" m\n");
                    pending = 0;
                    break;
                case FPDF_SEGMENT_BEZIERTO:
                    // Cada curva son tres puntos seguidos.
                    pending++;
                    ops.Append(pending == 3 ? " c\n" : " ");
                    if (pending == 3) pending = 0;
                    break;
                default:
                    ops.Append(" l\n");
                    pending = 0;
                    break;
            }
            if (pending == 0 && FPDFPathSegment_GetClose(seg) != 0) ops.Append("h\n");
        }
    }
}
