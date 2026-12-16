using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Limpiar datos ocultos: el documento se reconstruye copiando solo las páginas a un documento nuevo, con lo que
/// quedan fuera la información del documento (autor, programa, fechas), los metadatos XMP, los archivos adjuntos,
/// los scripts y las acciones del documento y el formulario interactivo. Opcionalmente, también los comentarios.
/// </summary>
internal sealed partial class PdfEngine
{
    private static readonly (string Tag, string Label)[] InfoTags =
    [
        ("Title", "Título"), ("Author", "Autor"), ("Subject", "Asunto"), ("Keywords", "Palabras clave"),
        ("Creator", "Aplicación de origen"), ("Producer", "Generador PDF"), ("CreationDate", "Fecha de creación"), ("ModDate", "Fecha de modificación"),
    ];

    public HiddenDataReport InspectHidden()
    {
        RequireDocument();
        var fields = new List<string>();
        foreach (var (tag, label) in InfoTags)
        {
            string value = ReadUtf16((buf, len) => FPDF_GetMetaText(_document, tag, buf, len)).Trim();
            if (value.Length > 0) fields.Add($"{label}: {value}");
        }
        int comments = 0;
        var list = new List<AnnotationInfo>();
        for (int p = 0; p < _pageCount && list.Count < Limits.MaxListedAnnotations; p++) CollectAnnotations(p, list);
        comments = list.Count;
        return new HiddenDataReport([.. fields], Math.Max(0, FPDFDoc_GetAttachmentCount(_document)),
            Math.Max(0, FPDFDoc_GetJavaScriptActionCount(_document)), comments, GetOutline().Items.Length, FPDF_GetFormType(_document) != 0);
    }

    public unsafe byte[] Sanitize(SanitizeRequest request)
    {
        RequireDocument();
        RequireAssemblyAllowed(_document);
        IntPtr dest = FPDF_CreateNewDocument();
        if (dest == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear el documento nuevo.");
        try
        {
            int[] all = Enumerable.Range(0, _pageCount).ToArray();
            fixed (int* p = all)
            {
                if (FPDF_ImportPagesByIndex(dest, _document, p, (uint)all.Length, 0) == 0)
                {
                    throw new EngineException(WorkerErrorCode.PageError, "PDFium no pudo copiar las páginas.");
                }
            }

            if (request.RemoveComments)
            {
                for (int i = 0; i < _pageCount; i++)
                {
                    IntPtr page = FPDF_LoadPage(dest, i);
                    if (page == IntPtr.Zero) continue;
                    try
                    {
                        for (int k = FPDFPage_GetAnnotCount(page) - 1; k >= 0; k--)
                        {
                            IntPtr annot = FPDFPage_GetAnnot(page, k);
                            if (annot == IntPtr.Zero) continue;
                            int subtype;
                            try
                            {
                                subtype = FPDFAnnot_GetSubtype(annot);
                            }
                            finally
                            {
                                FPDFPage_CloseAnnot(annot);
                            }
                            if (IsUserComment(subtype) || subtype == 16) FPDFPage_RemoveAnnot(page, k); // comentarios y sus ventanas
                        }
                    }
                    finally
                    {
                        FPDF_ClosePage(page);
                    }
                }
            }

            byte[] pdf = Save(dest);
            // PDFium guarda también los objetos que ya nadie usa (p. ej. los comentarios recién quitados, con su texto):
            // qpdf reescribe el archivo solo con lo que se usa.
            if (QpdfNative.IsAvailable) pdf = RewriteWithoutLeftovers(pdf, [], removeForm: false, stripStructure: false);
            try
            {
                // PDFium anota «PDFium» y la fecha de guardado en la información del documento: se vacía.
                byte[] blank = PdfAppendix.BlankInfo(pdf);
                if (VerifiesAsPdf(blank, _pageCount)) pdf = blank;
            }
            catch (FormatException)
            {
            }
            if (request.KeepOutline)
            {
                // Solo el índice, sin información del documento.
                var outline = GetOutline().Items.Select(o => new OutlineNode(o.Title, o.Level, o.PageIndex)).ToList();
                try
                {
                    byte[] withOutline = PdfAppendix.Append(pdf, outline, []);
                    if (VerifiesAsPdf(withOutline, _pageCount)) pdf = withOutline;
                }
                catch (FormatException)
                {
                    // Se entrega sin índice.
                }
            }
            return pdf;
        }
        finally
        {
            FPDF_CloseDocument(dest);
        }
    }
}
