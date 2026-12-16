using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Limpiar datos ocultos: información del documento (autor, programa, fechas), metadatos XMP, adjuntos, scripts y
/// acciones automáticas; opcionalmente comentarios e índice. El formulario se conserva (sin sus scripts).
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

    public byte[] Sanitize(SanitizeRequest request)
    {
        RequireDocument();
        RequireAssemblyAllowed(_document);
        if (!QpdfNative.IsAvailable) throw new EngineException(WorkerErrorCode.Unknown, "No se encontró qpdf junto al motor.");
        byte[] plain = SaveDecrypted();
        try
        {
            return DeepClean(plain, request);
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>
    /// Limpieza con qpdf sobre el documento completo (así se conserva el formulario). Se quitan: la información del
    /// documento, los metadatos XMP, los adjuntos, los scripts y acciones automáticas (del documento, de las páginas,
    /// de los campos y de los enlaces que no sean ir a una página o a una web) y, si se pide, los comentarios y el
    /// índice. Al escribir, qpdf deja fuera todo objeto que ya no se usa, así que lo quitado no queda en el archivo.
    /// </summary>
    private static byte[] DeepClean(byte[] pdf, SanitizeRequest request)
    {
        IntPtr q = QpdfNative.qpdf_init();
        try
        {
            QpdfNative.qpdf_silence_errors(q);
            Check(q, QpdfNative.qpdf_read_memory(q, Z("documento"), pdf, (ulong)pdf.Length, null), "leer el documento");
            var c = new QpdfCleaner(q);
            uint trailer = QpdfNative.qpdf_get_trailer(q);
            uint root = QpdfNative.qpdf_get_root(q);
            c.Remove(trailer, "/Info");
            foreach (string key in new[] { "/Metadata", "/OpenAction", "/AA", "/PieceInfo", "/SpiderInfo", "/Perms" }) c.Remove(root, key);
            if (!request.KeepOutline) c.Remove(root, "/Outlines");
            if (c.Has(root, "/Names"))
            {
                uint names = c.Get(root, "/Names");
                c.Remove(names, "/JavaScript");
                c.Remove(names, "/EmbeddedFiles");
            }
            if (c.Has(root, "/AcroForm"))
            {
                uint form = c.Get(root, "/AcroForm");
                c.Remove(form, "/XFA");
                if (c.Has(form, "/Fields")) c.CleanFieldTree(c.Get(form, "/Fields"), 0);
            }

            int pages = QpdfNative.qpdf_get_num_pages(q);
            for (int i = 0; i < pages; i++)
            {
                uint page = QpdfNative.qpdf_get_page_n(q, (UIntPtr)i);
                c.Remove(page, "/AA");
                c.Remove(page, "/PieceInfo");
                if (!c.Has(page, "/Annots")) continue;
                uint annots = c.Get(page, "/Annots");
                if (QpdfNative.qpdf_oh_is_array(q, annots) == 0) continue;
                uint keep = QpdfNative.qpdf_oh_new_array(q);
                int count = Math.Min(QpdfNative.qpdf_oh_get_array_n_items(q, annots), Limits.MaxListedAnnotations * 4);
                for (int k = 0; k < count; k++)
                {
                    uint annot = QpdfNative.qpdf_oh_get_array_item(q, annots, k);
                    if (QpdfNative.qpdf_oh_is_dictionary(q, annot) == 0) continue;
                    uint subtype = c.Get(annot, "/Subtype");
                    bool widget = c.IsName(subtype, "/Widget"), link = c.IsName(subtype, "/Link");
                    if (c.IsName(subtype, "/FileAttachment")) continue; // adjunto
                    if (request.RemoveComments && !widget && !link) continue;
                    c.CleanActions(annot);
                    QpdfNative.qpdf_oh_append_item(q, keep, annot);
                }
                QpdfNative.qpdf_oh_replace_key(q, page, Z("/Annots"), keep);
            }

            Check(q, QpdfNative.qpdf_init_write_memory(q), "preparar la escritura");
            Check(q, QpdfNative.qpdf_write(q), "escribir el documento");
            ulong length = (ulong)QpdfNative.qpdf_get_buffer_length(q);
            if (length == 0 || length > Limits.MaxDocumentBytes) throw new EngineException(WorkerErrorCode.OutOfMemory, "Resultado de tamaño inválido.");
            var result = new byte[length];
            System.Runtime.InteropServices.Marshal.Copy(QpdfNative.qpdf_get_buffer(q), result, 0, (int)length);
            QpdfNative.qpdf_oh_release_all(q);
            return result;
        }
        finally
        {
            QpdfNative.qpdf_cleanup(ref q);
        }
    }

    /// <summary>Ayudas para recorrer objetos con la API en C de qpdf.</summary>
    private sealed class QpdfCleaner(IntPtr q)
    {
        public bool Has(uint oh, string key) => QpdfNative.qpdf_oh_is_dictionary(q, oh) != 0 && QpdfNative.qpdf_oh_has_key(q, oh, Z(key)) != 0;

        public uint Get(uint oh, string key) => QpdfNative.qpdf_oh_get_key(q, oh, Z(key));

        public void Remove(uint oh, string key)
        {
            if (Has(oh, key)) QpdfNative.qpdf_oh_remove_key(q, oh, Z(key));
        }

        public bool IsName(uint oh, string name) => QpdfNative.qpdf_oh_is_name_and_equals(q, oh, Z(name)) != 0;

        /// <summary>Quita acciones automáticas (/AA) y toda acción (/A) que no sea ir a una página o abrir una web.</summary>
        public void CleanActions(uint oh)
        {
            Remove(oh, "/AA");
            if (!Has(oh, "/A")) return;
            uint action = Get(oh, "/A");
            uint kind = Get(action, "/S");
            if (!(IsName(kind, "/GoTo") || IsName(kind, "/URI"))) Remove(oh, "/A");
        }

        /// <summary>Campos del formulario y sus hijos (con límite de profundidad por si hay ciclos).</summary>
        public void CleanFieldTree(uint array, int depth)
        {
            if (depth > 32 || QpdfNative.qpdf_oh_is_array(q, array) == 0) return;
            int count = Math.Min(QpdfNative.qpdf_oh_get_array_n_items(q, array), Limits.MaxFormFields * 4);
            for (int i = 0; i < count; i++)
            {
                uint field = QpdfNative.qpdf_oh_get_array_item(q, array, i);
                if (QpdfNative.qpdf_oh_is_dictionary(q, field) == 0) continue;
                CleanActions(field);
                if (Has(field, "/Kids")) CleanFieldTree(Get(field, "/Kids"), depth + 1);
            }
        }
    }
}
