using System.Runtime.InteropServices;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Qué se perdería al armar un documento nuevo con páginas de este. PDFium copia las páginas, pero no lo que cuelga del documento: los
/// adjuntos, el estado de las capas (lo oculto queda a la vista) ni el destino de los enlaces internos. Se mira antes, para avisar
/// solo de lo que de verdad hay.
/// </summary>
internal sealed partial class PdfEngine
{
    /// <summary>No cambia el documento ni quita los comentarios que todavía se pueden recuperar: el usuario puede cancelar.</summary>
    public DocumentLosses InspectLosses(BuildDocumentRequest request)
    {
        RequireDocument();
        var total = new DocumentLosses();
        foreach (var group in request.Pages.Where(p => !p.IsBlank).GroupBy(p => p.Source))
        {
            if (group.Key > _sources.Count) throw new EngineException(WorkerErrorCode.InvalidRequest, "Documento de origen no cargado.");
            IntPtr document = group.Key == 0 ? _document : _sources[group.Key - 1].Document;
            var found = InspectLosses(document, group.Key, [.. group.Select(p => p.PageIndex)]);
            total = new DocumentLosses(total.Attachments + found.Attachments, total.Links + found.Links, total.HiddenLayers || found.HiddenLayers,
                total.Tagged || found.Tagged, total.SourceOutline || (group.Key > 0 && FPDFBookmark_GetFirstChild(document, IntPtr.Zero) != IntPtr.Zero));
        }
        return total;
    }

    private DocumentLosses InspectLosses(IntPtr document, int source, HashSet<int> pages)
    {
        int attachments = Math.Max(0, FPDFDoc_GetAttachmentCount(document));
        if (!QpdfNative.IsAvailable) return new DocumentLosses(attachments);
        IntPtr q = IntPtr.Zero;
        NativeBuffer? copy = null;
        try
        {
            var (pdf, length) = Plain(document, source, out copy);
            q = QpdfNative.qpdf_init();
            QpdfNative.qpdf_silence_errors(q);
            Check(q, QpdfNative.qpdf_read_memory(q, Z("documento"), pdf, length, null), "leer el documento");
            var c = new QpdfCleaner(q);
            uint root = QpdfNative.qpdf_get_root(q);
            attachments = Math.Max(attachments, c.Count(c.Get(root, "/AF")));
            bool hidden = false;
            if (c.Has(root, "/OCProperties"))
            {
                uint properties = c.Get(root, "/OCProperties");
                hidden = c.HiddenLayers(properties, c.Count(c.Get(properties, "/OCGs"))) > 0;
            }
            int links = 0, count = QpdfNative.qpdf_get_num_pages(q);
            bool exposed = false;
            foreach (int index in pages.Where(p => p < count))
            {
                uint page = QpdfNative.qpdf_get_page_n(q, (UIntPtr)index);
                links += c.InternalLinks(page);
                exposed |= hidden && !exposed && c.PageUsesLayers(page);
            }
            return new DocumentLosses(attachments, links, exposed, c.Has(root, "/StructTreeRoot"));
        }
        catch (EngineException)
        {
            // qpdf no pudo leerlo (archivo muy dañado): se avisa de lo que PDFium sí ve, sin impedir la operación.
            return new DocumentLosses(attachments);
        }
        finally
        {
            if (q != IntPtr.Zero)
            {
                QpdfNative.qpdf_oh_release_all(q);
                QpdfNative.qpdf_cleanup(ref q);
            }
            if (copy is not null)
            {
                copy.GetSpan().Clear();
                ((IDisposable)copy).Dispose();
            }
        }
    }

    /// <summary>
    /// Los bytes del documento sin cifrar. Se usa el archivo original tal cual (THOR no agrega adjuntos, capas ni enlaces); solo si está
    /// cifrado hace falta escribir otra copia. Si se crea una, quien llama la borra.
    /// </summary>
    private unsafe (IntPtr Pdf, ulong Length) Plain(IntPtr document, int source, out NativeBuffer? copy)
    {
        copy = null;
        if (source > 0 || IsEncrypted)
        {
            var (buffer, length) = SaveNative(document, FPDF_REMOVE_SECURITY, 0);
            copy = new NativeBuffer(buffer, length);
        }
        else if (_buffer != IntPtr.Zero)
        {
            return (_buffer, _bufferLength);
        }
        else
        {
            copy = new NativeBuffer(Marshal.AllocHGlobal((nint)_bufferLength), _bufferLength);
            if (s_file is not { IsClosed: false } file || !ReadAt(file, copy.GetSpan(), 0)) throw new EngineException(WorkerErrorCode.FileCorrupt, "No se pudo leer el archivo.");
        }
        return (copy.Pointer, copy.Length);
    }

    private sealed partial class QpdfCleaner
    {
        /// <summary>Enlaces de la página que llevan a otra parte del mismo documento.</summary>
        public int InternalLinks(uint page)
        {
            if (!Has(page, "/Annots")) return 0;
            uint annots = Get(page, "/Annots");
            int links = 0;
            for (int i = 0, n = Math.Min(Count(annots), ThorPdf.Core.Limits.MaxListedAnnotations); i < n; i++)
            {
                uint annot = QpdfNative.qpdf_oh_get_array_item(q, annots, i);
                if (Has(annot, "/Subtype") && IsName(Get(annot, "/Subtype"), "/Link") &&
                    (Has(annot, "/Dest") || (Has(annot, "/A") && IsName(Get(Get(annot, "/A"), "/S"), "/GoTo")))) links++;
            }
            return links;
        }
    }
}
