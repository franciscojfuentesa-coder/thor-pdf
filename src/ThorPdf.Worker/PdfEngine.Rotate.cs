using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Giro de una página en el documento abierto del motor. Igual que los comentarios, el cambio queda en memoria
/// (el archivo original no se toca) y se escribe al guardar con la actualización incremental de SaveWithChanges.
/// </summary>
internal sealed partial class PdfEngine
{
    /// <summary>Gira la página y devuelve su tamaño nuevo (ancho y alto se intercambian con un cuarto de vuelta).</summary>
    public PageSize RotatePage(RotatePageRequest request)
    {
        RequireDocument();
        RequireAssemblyAllowed(_document);
        if (request.PageIndex >= _pageCount) throw new EngineException(WorkerErrorCode.InvalidRequest, "Página fuera de rango.");
        _changedPages.Add(request.PageIndex);
        ResetEditJournal(); // al girar cambian las coordenadas de la página: el historial de Editar ya no correspondería

        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        try
        {
            int current = ((FPDFPage_GetRotation(page) % 4) + 4) % 4;
            FPDFPage_SetRotation(page, (current + request.QuarterTurns + 4) % 4);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
        if (FPDF_GetPageSizeByIndex(_document, request.PageIndex, out double w, out double h) == 0 ||
            !double.IsFinite(w) || !double.IsFinite(h) || w <= 0 || h <= 0)
        {
            w = 595; h = 842; // mismo criterio que al abrir: tamaño ilegible → A4
        }
        return new PageSize((float)Math.Min(w, Limits.MaxPageSizePoints), (float)Math.Min(h, Limits.MaxPageSizePoints));
    }
}
