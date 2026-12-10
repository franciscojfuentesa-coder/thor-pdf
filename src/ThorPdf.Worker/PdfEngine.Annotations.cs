using System.Runtime.InteropServices;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Comentarios: resaltar, subrayar, tachar y notas adhesivas. Se añaden al documento en memoria del motor
/// (el archivo original no se toca) y se guardan con una actualización incremental: los bytes originales
/// quedan intactos al principio del archivo nuevo y los comentarios se agregan al final.
/// </summary>
internal sealed partial class PdfEngine
{
    private const float NoteSize = 20;
    private const int MaxUndo = 200;

    /// <summary>Datos de un resaltado reemplazado, para poder restaurarlo al deshacer.</summary>
    private sealed record HighlightSnapshot(uint R, uint G, uint B, uint A, FS_QUADPOINTSF[] Quads, int Flags, string Contents);

    /// <summary>Cada operación: página, cuántas anotaciones añadió (al final de la lista) y cuáles reemplazó.</summary>
    private readonly LinkedList<(int Page, int Added, List<HighlightSnapshot> Removed)> _annotUndo = new();

    private void RequireAnnotationsAllowed()
    {
        if (!AnnotationsAllowed(_document))
        {
            throw new EngineException(WorkerErrorCode.AssemblyNotAllowed, "El autor de este PDF no permite añadir comentarios.");
        }
    }

    private void PushUndo(int page, int added, List<HighlightSnapshot> removed)
    {
        _annotUndo.AddLast((page, added, removed));
        if (_annotUndo.Count > MaxUndo) _annotUndo.RemoveFirst();
    }

    /// <summary>Punto relativo (0–1, página sin girar) a coordenadas PDF de la página.</summary>
    private static (float X, float Y) ToPage(IntPtr page, float x, float y)
    {
        FPDF_DeviceToPage(page, 0, 0, NormScale, NormScale, 0, (int)Math.Round(x * NormScale), (int)Math.Round(y * NormScale), out double px, out double py);
        return ((float)px, (float)py);
    }

    public void AddMarkup(AddMarkupRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        RequireAnnotationsAllowed();
        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        IntPtr text = IntPtr.Zero;
        try
        {
            text = FPDFText_LoadPage(page);
            int n = text == IntPtr.Zero ? 0 : Math.Min(FPDFText_CountChars(text), Limits.MaxPageTextChars);
            if (n <= 0 || FindRange(page, text, n, request.X1, request.Y1, request.X2, request.Y2) is not { } range)
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, "No hay texto seleccionado en esa zona.");
            }
            var boxes = LineBoxes(text, range.Start, range.Count, tight: true);
            if (boxes.Count == 0 || boxes.Count > Limits.MaxMarkupRects)
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, "No hay texto seleccionado en esa zona.");
            }
            var quads = boxes.Select(b => Quad((float)b.L, (float)b.T, (float)b.R, (float)b.B)).ToArray();

            // Un resaltado nuevo reemplaza al anterior en la zona común (no se mezclan los colores):
            // los resaltados que se cruzan se rehacen sin esa parte.
            var removed = new List<HighlightSnapshot>();
            var pieces = new List<HighlightSnapshot>();
            if (request.Kind == MarkupKind.Highlight)
            {
                for (int i = FPDFPage_GetAnnotCount(page) - 1; i >= 0; i--)
                {
                    IntPtr annot = FPDFPage_GetAnnot(page, i);
                    if (annot == IntPtr.Zero) continue;
                    try
                    {
                        if (FPDFAnnot_GetSubtype(annot) != FPDF_ANNOT_HIGHLIGHT) continue;
                        var old = Snapshot(annot);
                        if (old is null || !old.Quads.Any(q => quads.Any(n2 => Overlaps(q, n2)))) continue;
                        var rest = old.Quads.SelectMany(q => Subtract(q, quads)).ToArray();
                        removed.Add(old);
                        if (rest.Length > 0) pieces.Add(old with { Quads = rest });
                    }
                    finally
                    {
                        FPDFPage_CloseAnnot(annot);
                    }
                    FPDFPage_RemoveAnnot(page, i);
                }
            }

            foreach (var piece in pieces) Create(page, FPDF_ANNOT_HIGHLIGHT, piece);
            Create(page, (int)request.Kind, new HighlightSnapshot((request.Rgb >> 16) & 0xFF, (request.Rgb >> 8) & 0xFF, request.Rgb & 0xFF, 255,
                quads, FPDF_ANNOT_FLAG_PRINT, ""));
            PushUndo(request.PageIndex, pieces.Count + 1, removed);
        }
        finally
        {
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
    }

    private static FS_QUADPOINTSF Quad(float l, float t, float r, float b) =>
        // Orden habitual de los puntos: arriba-izquierda, arriba-derecha, abajo-izquierda, abajo-derecha.
        new() { X1 = l, Y1 = t, X2 = r, Y2 = t, X3 = l, Y3 = b, X4 = r, Y4 = b };

    private static (float L, float T, float R, float B) Bounds(FS_QUADPOINTSF q) =>
        (Math.Min(Math.Min(q.X1, q.X2), Math.Min(q.X3, q.X4)), Math.Max(Math.Max(q.Y1, q.Y2), Math.Max(q.Y3, q.Y4)),
         Math.Max(Math.Max(q.X1, q.X2), Math.Max(q.X3, q.X4)), Math.Min(Math.Min(q.Y1, q.Y2), Math.Min(q.Y3, q.Y4)));

    /// <summary>Misma línea (se solapan más de la mitad en vertical) y se cruzan en horizontal.</summary>
    private static bool Overlaps(FS_QUADPOINTSF a, FS_QUADPOINTSF b)
    {
        var (al, at, ar, ab) = Bounds(a);
        var (bl, bt, br, bb) = Bounds(b);
        float vertical = Math.Min(at, bt) - Math.Max(ab, bb);
        float horizontal = Math.Min(ar, br) - Math.Max(al, bl);
        return horizontal > 0.5f && vertical > 0.5f * Math.Min(at - ab, bt - bb);
    }

    /// <summary>La parte de <paramref name="q"/> que no cubren los rectángulos nuevos de la misma línea (0, 1 o 2 tramos por cada uno).</summary>
    private static IEnumerable<FS_QUADPOINTSF> Subtract(FS_QUADPOINTSF q, FS_QUADPOINTSF[] cuts)
    {
        var (l, t, r, b) = Bounds(q);
        var spans = new List<(float L, float R)> { (l, r) };
        foreach (var c in cuts.Where(c => Overlaps(q, c)))
        {
            var (cl, _, cr, _) = Bounds(c);
            spans = [.. spans.SelectMany(s => new[] { (s.L, Math.Min(s.R, cl)), (Math.Max(s.L, cr), s.R) }).Where(s => s.Item2 - s.Item1 > 1f)];
        }
        return spans.Select(s => Quad(s.L, t, s.R, b));
    }

    private static HighlightSnapshot? Snapshot(IntPtr annot)
    {
        int count = (int)Math.Min((ulong)FPDFAnnot_CountAttachmentPoints(annot), (ulong)Limits.MaxMarkupRects);
        if (count <= 0) return null;
        var quads = new List<FS_QUADPOINTSF>(count);
        for (int k = 0; k < count; k++)
        {
            if (FPDFAnnot_GetAttachmentPoints(annot, (UIntPtr)k, out var q) != 0) quads.Add(q);
        }
        if (quads.Count == 0) return null;
        if (FPDFAnnot_GetColor(annot, FPDFANNOT_COLORTYPE_Color, out uint r, out uint g, out uint b, out uint a) == 0)
        {
            (r, g, b, a) = (255u, 230u, 0u, 255u); // sin color propio: amarillo estándar
        }
        string contents = ReadUtf16((buf, len) => FPDFAnnot_GetStringValue(annot, "Contents", buf, len));
        return new HighlightSnapshot(r, g, b, a, [.. quads], FPDFAnnot_GetFlags(annot), contents);
    }

    private static void Create(IntPtr page, int subtype, HighlightSnapshot data)
    {
        IntPtr annot = FPDFPage_CreateAnnot(page, subtype);
        if (annot == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo crear el comentario.");
        try
        {
            FPDFAnnot_SetColor(annot, FPDFANNOT_COLORTYPE_Color, data.R, data.G, data.B, data.A);
            float left = float.MaxValue, bottom = float.MaxValue, right = float.MinValue, top = float.MinValue;
            foreach (var q in data.Quads)
            {
                var quad = q;
                if (FPDFAnnot_AppendAttachmentPoints(annot, ref quad) == 0)
                {
                    throw new EngineException(WorkerErrorCode.PageError, "No se pudo marcar el texto.");
                }
                var (l, t, r, b) = Bounds(q);
                left = Math.Min(left, l); right = Math.Max(right, r); bottom = Math.Min(bottom, b); top = Math.Max(top, t);
            }
            var rect = new FS_RECTF { Left = left, Top = top, Right = right, Bottom = bottom };
            FPDFAnnot_SetRect(annot, ref rect);
            FPDFAnnot_SetFlags(annot, data.Flags);
            if (data.Contents.Length > 0) FPDFAnnot_SetStringValue(annot, "Contents", data.Contents);
        }
        finally
        {
            FPDFPage_CloseAnnot(annot);
        }
    }

    public void AddNote(AddNoteRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        RequireAnnotationsAllowed();
        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        try
        {
            IntPtr annot = FPDFPage_CreateAnnot(page, FPDF_ANNOT_TEXT);
            if (annot == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo crear la nota.");
            try
            {
                var (x, y) = ToPage(page, request.X, request.Y);
                var rect = new FS_RECTF { Left = x, Top = y, Right = x + NoteSize, Bottom = y - NoteSize };
                FPDFAnnot_SetRect(annot, ref rect);
                FPDFAnnot_SetColor(annot, FPDFANNOT_COLORTYPE_Color, (request.Rgb >> 16) & 0xFF, (request.Rgb >> 8) & 0xFF, request.Rgb & 0xFF, 255);
                FPDFAnnot_SetStringValue(annot, "Contents", request.Text);
                FPDFAnnot_SetFlags(annot, FPDF_ANNOT_FLAG_PRINT | FPDF_ANNOT_FLAG_NOZOOM | FPDF_ANNOT_FLAG_NOROTATE);
            }
            finally
            {
                FPDFPage_CloseAnnot(annot);
            }
            PushUndo(request.PageIndex, 1, []);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    /// <summary>Deshace la última operación: quita lo que añadió y restaura los resaltados que reemplazó. Devuelve la página.</summary>
    public int UndoAnnotation()
    {
        RequireDocument();
        if (_annotUndo.Last is not { } last) throw new EngineException(WorkerErrorCode.InvalidRequest, "No hay comentario que deshacer.");
        var (pageIndex, added, removed) = last.Value;
        _annotUndo.RemoveLast();
        IntPtr page = FPDF_LoadPage(_document, pageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {pageIndex + 1}.");
        try
        {
            for (int k = 0; k < added; k++)
            {
                int count = FPDFPage_GetAnnotCount(page);
                if (count <= 0) break;
                FPDFPage_RemoveAnnot(page, count - 1);
            }
            for (int k = removed.Count - 1; k >= 0; k--) Create(page, FPDF_ANNOT_HIGHLIGHT, removed[k]);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
        return pageIndex;
    }

    /// <summary>El documento con los comentarios añadidos, como actualización incremental (el original queda intacto al inicio).</summary>
    public byte[] SaveWithChanges()
    {
        RequireDocument();
        try
        {
            return Save(_document, FPDF_INCREMENTAL);
        }
        catch (EngineException ex) when (ex.Code != WorkerErrorCode.OutOfMemory)
        {
            return Save(_document); // si el guardado incremental no es posible, se reescribe completo
        }
    }
}
