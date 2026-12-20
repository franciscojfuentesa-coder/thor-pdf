using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Editar → Imágenes: mover y cambiar el tamaño de las imágenes de una página. Solo las que están directamente en la
/// página (no las de un formulario XObject) y no las que la cubren casi entera (una página escaneada es una sola imagen
/// de fondo). El cambio queda pendiente hasta Guardar y se deshace como las ediciones de texto.
/// </summary>
internal sealed partial class PdfEngine
{
    public PageImageInfo[] GetImages(int pageIndex)
    {
        RequireDocument();
        RequirePage(pageIndex);
        IntPtr page = FPDF_LoadPage(_document, pageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {pageIndex + 1}.");
        try
        {
            return [.. MovableImages(page).Select(x => x.Info)];
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    private static List<(PageImageInfo Info, IntPtr Object)> MovableImages(IntPtr page)
    {
        var list = new List<(PageImageInfo, IntPtr)>();
        int count = Math.Min(FPDFPage_CountObjects(page), 200_000);
        for (int i = 0; i < count && list.Count < Limits.MaxTextBlocks; i++)
        {
            IntPtr obj = FPDFPage_GetObject(page, i);
            if (obj == IntPtr.Zero || FPDFPageObj_GetType(obj) != FPDF_PAGEOBJ_IMAGE) continue;
            if (FPDFPageObj_GetBounds(obj, out float l, out float b, out float r, out float t) == 0) continue;
            var n = Normalize(page, l, t, r, b, 0);
            if (n.Width <= 0.002f || n.Height <= 0.002f) continue;
            if (n.Width * n.Height > 0.9f) continue; // fondo o página escaneada
            list.Add((new PageImageInfo(list.Count, n.X, n.Y, n.Width, n.Height), obj));
        }
        return list;
    }

    public bool MoveImage(MoveImageRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        if (IsEncrypted) throw new EngineException(WorkerErrorCode.InvalidRequest, "Quite primero la protección del documento para modificarlo.");
        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        try
        {
            var images = MovableImages(page);
            if (request.Id >= images.Count || !Same(images[request.Id].Info, request.From))
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, "La página cambió mientras se movía la imagen. Vuelva a seleccionarla.");
            }
            IntPtr obj = images[request.Id].Object;
            if (FPDFPageObj_GetBounds(obj, out float l, out float b, out float r, out float t) == 0 || r - l <= 0 || t - b <= 0)
            {
                throw new EngineException(WorkerErrorCode.PageError, "No se pudo medir la imagen.");
            }

            // Destino en coordenadas de la página (las relativas son de la página tal como se ve).
            var (x1, y1) = ToPage(page, request.X, request.Y);
            var (x2, y2) = ToPage(page, request.X + request.W, request.Y + request.H);
            double L = Math.Min(x1, x2), R = Math.Max(x1, x2), B = Math.Min(y1, y2), T = Math.Max(y1, y2);
            double sx = (R - L) / (r - l), sy = (T - B) / (t - b);
            if (!double.IsFinite(sx) || !double.IsFinite(sy) || sx <= 0 || sy <= 0 || sx > 50 || sy > 50)
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, "Tamaño de imagen inválido.");
            }

            bool undoable = (long)_bufferLength <= MaxUndoableDocumentBytes;
            if (undoable) PushTextSnapshot(SaveWithChanges());
            else _textSnapshots.Clear();

            // Escalar desde su esquina y llevarla al destino: la imagen conserva su giro o inclinación propios.
            FPDFPageObj_Transform(obj, sx, 0, 0, sy, L - l * sx, B - b * sy);
            if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo guardar el cambio en la página.");
            return undoable;
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    private static bool Same(PageImageInfo a, PageImageInfo b) =>
        Math.Abs(a.X - b.X) < 0.002f && Math.Abs(a.Y - b.Y) < 0.002f && Math.Abs(a.W - b.W) < 0.002f && Math.Abs(a.H - b.H) < 0.002f;
}
