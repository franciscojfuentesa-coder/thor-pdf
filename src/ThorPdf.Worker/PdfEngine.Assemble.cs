using System.Globalization;
using System.Runtime.InteropServices;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pages;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>Armar un documento nuevo: juntar las páginas elegidas, las duplicadas y las que van en blanco, y recortarlas o cambiarles el tamaño.</summary>
internal sealed partial class PdfEngine
{
    private void RequirePicks(PagePick[] picks)
    {
        foreach (var pick in picks)
        {
            if (pick.IsBlank) continue;
            int pages = pick.Source == 0 ? _pageCount
                : pick.Source <= _sources.Count ? _sources[pick.Source - 1].PageCount
                : throw new EngineException(WorkerErrorCode.InvalidRequest, "Documento de origen no cargado.");
            if (pick.PageIndex >= pages) throw new EngineException(WorkerErrorCode.InvalidRequest, "Página fuera de rango.");
        }
    }

    /// <summary>
    /// Copia las páginas en el orden pedido. Las de un mismo documento van en una sola llamada aunque queden salteadas: así las fuentes e imágenes que
    /// comparten se copian una vez (al intercalar dos documentos, una llamada por página repetía todo). Después se ordenan.
    /// </summary>
    private unsafe void ImportPages(IntPtr dest, PagePick[] picks)
    {
        var order = new int[picks.Length]; // en el lugar final i va la página que se copió en el lugar order[i]
        int copied = 0;
        foreach (var group in picks.Select((Pick, Final) => (Pick, Final)).Where(x => !x.Pick.IsBlank).GroupBy(x => x.Pick.Source))
        {
            IntPtr source = group.Key == 0 ? _document : _sources[group.Key - 1].Document;
            var together = new List<(PagePick Pick, int Final)>();
            var apart = new List<(PagePick Pick, int Final)>();
            var seen = new HashSet<int>();
            foreach (var x in group) (seen.Add(x.Pick.PageIndex) || !HasAnnotations(source, x.Pick.PageIndex) ? together : apart).Add(x);
            Import(source, together);
            // La copia de una página con comentarios va aparte: en la misma llamada las dos páginas compartirían las mismas notas, y cambiar una cambiaría la otra.
            foreach (var x in apart) Import(source, [x]);
        }
        for (int i = 0; i < picks.Length; i++)
        {
            if (!picks[i].IsBlank) continue;
            IntPtr page = FPDFPage_New(dest, copied, picks[i].Shape!.WidthPt, picks[i].Shape!.HeightPt);
            if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear la página en blanco.");
            FPDF_ClosePage(page);
            order[i] = copied++;
        }

        bool sorted = true;
        for (int i = 0; i < order.Length && sorted; i++) sorted = order[i] == i;
        if (sorted) return;
        fixed (int* p = order)
        {
            if (FPDF_MovePages(dest, p, (uint)order.Length, 0) == 0) throw new EngineException(WorkerErrorCode.PageError, "PDFium no pudo ordenar las páginas.");
        }

        void Import(IntPtr source, List<(PagePick Pick, int Final)> pages)
        {
            int[] indices = [.. pages.Select(x => x.Pick.PageIndex)];
            fixed (int* p = indices)
            {
                if (FPDF_ImportPagesByIndex(dest, source, p, (uint)indices.Length, copied) == 0) throw new EngineException(WorkerErrorCode.PageError, "PDFium no pudo copiar las páginas.");
            }
            foreach (var x in pages) order[x.Final] = copied++;
        }
    }

    private static bool HasAnnotations(IntPtr document, int index)
    {
        IntPtr page = FPDF_LoadPage(document, index);
        if (page == IntPtr.Zero) return true; // ante la duda, aparte
        try
        {
            return FPDFPage_GetAnnotCount(page) > 0;
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    /// <summary>
    /// Recorta o cambia de tamaño una página ya copiada. Recortar solo mueve el borde visible. Al cambiar de tamaño sin escalar, el contenido no se toca: se
    /// corre el papel. En los dos casos lo que antes estaba fuera del borde sigue sin verse, aunque el papel nuevo sea más grande.
    /// </summary>
    /// <returns>Cuánto se escaló el contenido y hacia dónde se corrió, o null si no se escaló.</returns>
    private static FS_MATRIX? Reshape(IntPtr dest, int index, PageShape asSeen)
    {
        IntPtr page = FPDF_LoadPage(dest, index);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cambiar el tamaño de la página {index + 1}.");
        try
        {
            if (FPDF_GetPageBoundingBox(page, out var box) == 0) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo medir la página {index + 1}.");
            var shape = asSeen.BeforeTurning(FPDFPage_GetRotation(page));
            float width = box.Right - box.Left, height = box.Top - box.Bottom;
            float left = box.Left + width * shape.Left, right = box.Right - width * shape.Right;
            float bottom = box.Bottom + height * shape.Bottom, top = box.Top - height * shape.Top;
            if (!shape.Resizes)
            {
                FPDFPage_SetCropBox(page, left, bottom, right, top);
                return null;
            }

            float w = shape.WidthPt, h = shape.HeightPt, shownW = right - left, shownH = top - bottom;
            FS_MATRIX? scaled = null;
            FS_RECTF paper, clip;
            if (shape.Scale)
            {
                float f = Math.Min(w / shownW, h / shownH);
                var m = new FS_MATRIX { A = f, D = f, E = (w - f * shownW) / 2 - f * left, F = (h - f * shownH) / 2 - f * bottom };
                paper = new FS_RECTF { Left = 0, Bottom = 0, Right = w, Top = h };
                clip = new FS_RECTF { Left = f * left + m.E, Bottom = f * bottom + m.F, Right = f * right + m.E, Top = f * top + m.F };
                scaled = m;
            }
            else
            {
                float x = (left + right - w) / 2, y = (bottom + top - h) / 2;
                paper = new FS_RECTF { Left = x, Bottom = y, Right = x + w, Top = y + h };
                clip = new FS_RECTF { Left = Math.Max(left, x), Bottom = Math.Max(bottom, y), Right = Math.Min(right, x + w), Top = Math.Min(top, y + h) };
            }
            bool done = scaled is { } matrix ? Transform(page, matrix, clip) : Clip(page, clip);
            // Una página sin contenido no tiene nada que escalar, y PDFium también lo informa como error.
            if (!done && FPDFPage_CountObjects(page) > 0) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cambiar el tamaño de la página {index + 1}.");
            if (scaled is { } s) FPDFPage_TransformAnnots(page, s.A, 0, 0, s.D, s.E, s.F);
            FPDFPage_SetMediaBox(page, paper.Left, paper.Bottom, paper.Right, paper.Top);
            FPDFPage_SetCropBox(page, paper.Left, paper.Bottom, paper.Right, paper.Top);
            // Los bordes para imprenta eran los del papel anterior.
            if (FPDFPage_GetTrimBox(page, out _, out _, out _, out _) != 0) FPDFPage_SetTrimBox(page, paper.Left, paper.Bottom, paper.Right, paper.Top);
            if (FPDFPage_GetBleedBox(page, out _, out _, out _, out _) != 0) FPDFPage_SetBleedBox(page, paper.Left, paper.Bottom, paper.Right, paper.Top);
            if (FPDFPage_GetArtBox(page, out _, out _, out _, out _) != 0) FPDFPage_SetArtBox(page, paper.Left, paper.Bottom, paper.Right, paper.Top);
            return scaled;
        }
        finally
        {
            FPDF_ClosePage(page);
        }

        static unsafe bool Transform(IntPtr page, FS_MATRIX matrix, FS_RECTF clip) => FPDFPage_TransFormWithClip(page, &matrix, &clip) != 0;
        static unsafe bool Clip(IntPtr page, FS_RECTF clip) => FPDFPage_TransFormWithClip(page, null, &clip) != 0;
    }

    private static readonly string[] s_pointKeys = ["/QuadPoints", "/L", "/Vertices", "/CL"];

    /// <summary>
    /// PDFium escala el recuadro de cada anotación, pero no los puntos de los resaltados, las líneas ni los trazos: otros lectores (y THOR, al borrar una parte)
    /// los usan. Se corrigen con qpdf, solo si hay alguno.
    /// </summary>
    private static (IntPtr Buffer, nuint Length) ScaleAnnotationPoints(IntPtr buffer, nuint length, Dictionary<int, FS_MATRIX> pages)
    {
        if (!QpdfNative.IsAvailable) return (buffer, length);
        IntPtr q = QpdfNative.qpdf_init();
        try
        {
            QpdfNative.qpdf_silence_errors(q);
            Check(q, QpdfNative.qpdf_read_memory(q, Z("documento"), buffer, length, null), "leer el documento");
            var c = new QpdfCleaner(q);
            bool changed = false;
            foreach (var (index, matrix) in pages)
            {
                uint page = QpdfNative.qpdf_get_page_n(q, (UIntPtr)index);
                if (!c.Has(page, "/Annots")) continue;
                uint annots = c.Get(page, "/Annots");
                for (int i = 0, n = Math.Min(c.Count(annots), Limits.MaxListedAnnotations * 4); i < n; i++)
                {
                    uint annot = QpdfNative.qpdf_oh_get_array_item(q, annots, i);
                    foreach (string key in s_pointKeys)
                    {
                        if (c.Has(annot, key) && Scaled(q, c.Get(annot, key), matrix) is { } points) { QpdfNative.qpdf_oh_replace_key(q, annot, Z(key), points); changed = true; }
                    }
                    if (!c.Has(annot, "/InkList")) continue;
                    uint strokes = c.Get(annot, "/InkList"), list = QpdfNative.qpdf_oh_new_array(q);
                    for (int s = 0, count = c.Count(strokes); s < count; s++)
                    {
                        uint stroke = QpdfNative.qpdf_oh_get_array_item(q, strokes, s);
                        QpdfNative.qpdf_oh_append_item(q, list, Scaled(q, stroke, matrix) ?? stroke);
                    }
                    QpdfNative.qpdf_oh_replace_key(q, annot, Z("/InkList"), list);
                    changed = true;
                }
            }
            if (!changed) return (buffer, length);
            Check(q, QpdfNative.qpdf_init_write_memory(q), "preparar la escritura");
            Check(q, QpdfNative.qpdf_write(q), "escribir el documento");
            nuint size = QpdfNative.qpdf_get_buffer_length(q);
            if (size == 0 || size > Limits.MaxDocumentBytes) throw new EngineException(WorkerErrorCode.OutOfMemory, "Resultado de tamaño inválido.");
            IntPtr copy = Marshal.AllocHGlobal((nint)size);
            unsafe { Buffer.MemoryCopy((void*)QpdfNative.qpdf_get_buffer(q), (void*)copy, size, size); }
            Marshal.FreeHGlobal(buffer);
            return (copy, size);
        }
        catch
        {
            Marshal.FreeHGlobal(buffer); // quien llama ya no lo recibe
            throw;
        }
        finally
        {
            QpdfNative.qpdf_oh_release_all(q);
            QpdfNative.qpdf_cleanup(ref q);
        }

        static uint? Scaled(IntPtr q, uint points, FS_MATRIX m)
        {
            if (QpdfNative.qpdf_oh_is_array(q, points) == 0) return null;
            uint result = QpdfNative.qpdf_oh_new_array(q);
            for (int i = 0, n = Math.Min(QpdfNative.qpdf_oh_get_array_n_items(q, points), 2_000_000); i < n; i++)
            {
                string text = Marshal.PtrToStringUTF8(QpdfNative.qpdf_oh_unparse_resolved(q, QpdfNative.qpdf_oh_get_array_item(q, points, i))) ?? "";
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) return null; // no son puntos: queda como está
                QpdfNative.qpdf_oh_append_item(q, result, QpdfNative.qpdf_oh_new_real_from_double(q, i % 2 == 0 ? value * m.A + m.E : value * m.D + m.F, 3));
            }
            return result;
        }
    }
}
