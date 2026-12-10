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

    private void RequireAnnotationsAllowed()
    {
        if (!AnnotationsAllowed(_document))
        {
            throw new EngineException(WorkerErrorCode.AssemblyNotAllowed, "El autor de este PDF no permite añadir comentarios.");
        }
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
        try
        {
            IntPtr annot = FPDFPage_CreateAnnot(page, (int)request.Kind);
            if (annot == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo crear el comentario.");
            try
            {
                SetColor(annot, request.Rgb);
                float left = float.MaxValue, bottom = float.MaxValue, right = float.MinValue, top = float.MinValue;
                foreach (var r in request.Rects)
                {
                    var a = ToPage(page, r.X, r.Y);
                    var b = ToPage(page, r.X + r.Width, r.Y + r.Height);
                    float l = Math.Min(a.X, b.X), rr = Math.Max(a.X, b.X), bt = Math.Min(a.Y, b.Y), t = Math.Max(a.Y, b.Y);
                    // Orden habitual de los puntos: arriba-izquierda, arriba-derecha, abajo-izquierda, abajo-derecha.
                    var quad = new FS_QUADPOINTSF { X1 = l, Y1 = t, X2 = rr, Y2 = t, X3 = l, Y3 = bt, X4 = rr, Y4 = bt };
                    if (FPDFAnnot_AppendAttachmentPoints(annot, ref quad) == 0)
                    {
                        throw new EngineException(WorkerErrorCode.PageError, "No se pudo marcar el texto.");
                    }
                    left = Math.Min(left, l); right = Math.Max(right, rr); bottom = Math.Min(bottom, bt); top = Math.Max(top, t);
                }
                var rect = new FS_RECTF { Left = left, Top = top, Right = right, Bottom = bottom };
                FPDFAnnot_SetRect(annot, ref rect);
                FPDFAnnot_SetFlags(annot, FPDF_ANNOT_FLAG_PRINT);
            }
            finally
            {
                FPDFPage_CloseAnnot(annot);
            }
        }
        finally
        {
            FPDF_ClosePage(page);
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
                SetColor(annot, request.Rgb);
                FPDFAnnot_SetStringValue(annot, "Contents", request.Text);
                FPDFAnnot_SetFlags(annot, FPDF_ANNOT_FLAG_PRINT | FPDF_ANNOT_FLAG_NOZOOM | FPDF_ANNOT_FLAG_NOROTATE);
            }
            finally
            {
                FPDFPage_CloseAnnot(annot);
            }
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    /// <summary>Quita el último comentario de la página (el broker solo lo pide para los que añadió en esta sesión).</summary>
    public void RemoveLastAnnotation(int pageIndex)
    {
        RequireDocument();
        RequirePage(pageIndex);
        IntPtr page = FPDF_LoadPage(_document, pageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {pageIndex + 1}.");
        try
        {
            int count = FPDFPage_GetAnnotCount(page);
            if (count <= 0 || FPDFPage_RemoveAnnot(page, count - 1) == 0)
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, "No hay comentario que quitar.");
            }
        }
        finally
        {
            FPDF_ClosePage(page);
        }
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

    private static void SetColor(IntPtr annot, uint rgb) =>
        FPDFAnnot_SetColor(annot, FPDFANNOT_COLORTYPE_Color, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF, 255);
}
