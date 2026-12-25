using System.Runtime.InteropServices;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Limpiar datos ocultos: información del documento (autor, programa, fechas), metadatos XMP, datos privados, adjuntos,
/// scripts y acciones automáticas; según lo elegido, comentarios, índice, valores del formulario y capas ocultas. El
/// resultado se verifica y se informa lo que queda y lo que no se revisó.
/// </summary>
internal sealed partial class PdfEngine
{
    private static readonly (string Tag, string Label)[] InfoTags =
    [
        ("Title", "Título"), ("Author", "Autor"), ("Subject", "Asunto"), ("Keywords", "Palabras clave"),
        ("Creator", "Aplicación de origen"), ("Producer", "Generador PDF"), ("CreationDate", "Fecha de creación"), ("ModDate", "Fecha de modificación"),
    ];

    /// <summary>Tope de objetos que se miran al revisar. Las pruebas lo bajan para comprobar qué se informa cuando no alcanza.</summary>
    internal int ScanLimit { get; init; } = MaxScannedObjects;

    public HiddenDataReport InspectHidden()
    {
        RequireDocument();
        PurgeAnnotations();
        var fields = new List<string>();
        foreach (var (tag, label) in InfoTags)
        {
            string value = ReadUtf16((buf, len) => FPDF_GetMetaText(_document, tag, buf, len)).Trim();
            if (value.Length > 0) fields.Add($"{label}: {value}");
        }
        var list = new List<AnnotationInfo>();
        for (int p = 0; p < _pageCount && list.Count < Limits.MaxListedAnnotations; p++) CollectAnnotations(p, list);

        var notes = new List<string>();
        StructureReport? structure = null;
        if (QpdfNative.IsAvailable)
        {
            byte[]? plain = null;
            try
            {
                plain = SaveDecrypted();
                structure = InspectStructure(plain, ScanLimit);
            }
            catch (EngineException ex)
            {
                notes.Add("No se pudo analizar la estructura interna del archivo (" + ex.Message + "). Los recuentos de metadatos XMP, " +
                          "formularios, firmas y capas pueden estar incompletos.");
            }
            finally
            {
                if (plain is not null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(plain);
            }
        }
        else
        {
            notes.Add("No se encontró qpdf: no se analizaron metadatos XMP, formularios, firmas ni capas.");
        }
        if (list.Count >= Limits.MaxListedAnnotations) notes.Add($"Hay más de {Limits.MaxListedAnnotations} comentarios: solo se contaron los primeros.");
        notes.AddRange(StructureNotes(structure));
        if (structure is { Objects.Complete: false }) notes.Add("El archivo tiene demasiados objetos: no se revisaron todos.");
        notes.Add("No se revisa el contenido visible de las páginas (texto e imágenes). Para quitar datos que se ven, use Ocultar información.");

        return new HiddenDataReport([.. fields], Math.Max(Math.Max(0, FPDFDoc_GetAttachmentCount(_document)), structure?.Objects.EmbeddedFiles ?? 0),
            Math.Max(Math.Max(0, FPDFDoc_GetJavaScriptActionCount(_document)), structure?.Objects.Scripts ?? 0), list.Count, GetOutline().Items.Length, FPDF_GetFormType(_document) != 0)
        {
            HasXmp = structure is { } s && (s.HasXmp || s.Objects.Metadata > 0),
            PrivateData = Math.Max(structure?.PrivateData ?? 0, structure?.Objects.PrivateData ?? 0),
            FilledFields = structure?.FilledFields ?? 0,
            Signatures = Math.Max(structure?.Signatures ?? 0, Math.Max(0, FPDF_GetSignatureCount(_document))),
            Layers = structure?.Layers ?? 0,
            HiddenLayers = structure?.HiddenLayers ?? 0,
            LayerPages = structure?.LayerPages ?? [],
            Incomplete = structure is null || !structure.Objects.Complete || structure.MaxDepthHits > 0,
            NotAnalyzed = [.. notes],
        };
    }

    /// <summary>Avisos sobre lo que la estructura tiene y THOR no interpreta del todo.</summary>
    private static IEnumerable<string> StructureNotes(StructureReport? s)
    {
        if (s is null) yield break;
        if (s.HasXfa) yield return "El documento tiene un formulario dinámico XFA: THOR no interpreta su contenido; la limpieza lo quita.";
        if (s.Warnings > 0) yield return $"El archivo tiene {s.Warnings} problema(s) de estructura que qpdf debe reparar al leerlo: revise que el resultado se vea completo.";
        if (s.MaxDepthHits > 0) yield return "El formulario tiene campos anidados a demasiada profundidad: los más profundos no se analizaron.";
    }

    public ProcessedDocument Sanitize(SanitizeRequest request)
    {
        RequireDocument();
        RequireAssemblyAllowed(_document);
        PurgeAnnotations();
        if (!QpdfNative.IsAvailable) throw new EngineException(WorkerErrorCode.Unknown, "No se encontró qpdf junto al motor.");
        byte[] plain = SaveDecrypted();
        byte[]? prepared = null;
        try
        {
            var before = InspectStructure(plain, ScanLimit);
            int comments = 0;
            if (request.RemoveComments)
            {
                var list = new List<AnnotationInfo>();
                for (int p = 0; p < _pageCount && list.Count < Limits.MaxListedAnnotations; p++) CollectAnnotations(p, list);
                comments = list.Count;
            }
            bool hadInfo = InfoTags.Any(t => ReadUtf16((buf, len) => FPDF_GetMetaText(_document, t.Tag, buf, len)).Trim().Length > 0);
            var notes = new ReportNotes();
            bool removeForm = false, removeLayers = false;
            int[] rasterized = request.RasterizeLayerPages ? before.LayerPages : [];

            // Pasos con PDFium antes de qpdf: convertir en imagen las páginas con capas y fijar el formulario.
            if (rasterized.Length > 0 || request.Form == FormCleanup.Flatten)
            {
                (prepared, bool hadFields) = PrepareWithPdfium(plain, rasterized, request.Form == FormCleanup.Flatten, request.RemoveComments);
                removeForm = request.Form == FormCleanup.Flatten || hadFields;
                if (hadFields && request.Form != FormCleanup.Flatten)
                {
                    notes.Add(NoteSection.Kept, "Una página con capas tenía campos de formulario: el formulario quedó fijo en todas las páginas (ya no se puede rellenar).");
                }
                removeLayers = rasterized.Length > 0;
            }

            byte[] result = DeepClean(prepared ?? plain, request, removeForm, removeLayers, ScanLimit);
            StructureReport after;
            try
            {
                after = InspectStructure(result, ScanLimit);
            }
            catch (EngineException ex)
            {
                // Una copia que no se puede ni leer para comprobarla no se entrega.
                throw new EngineException(ex.Code, "No se pudo verificar la copia limpia, así que no se guardó. El original no cambió.");
            }
            bool scripts = after.HasJavaScript || after.Objects.Scripts > 0, files = after.HasEmbeddedFiles || after.Objects.EmbeddedFiles > 0;
            bool metadata = after.HasXmp || after.Objects.Metadata > 0, privateData = after.PrivateData > 0 || after.Objects.PrivateData > 0;
            bool complete = after.Objects.Complete && after.MaxDepthHits == 0 && after.Warnings == 0;

            // Informe de lo hecho y de lo que queda, verificado sobre el resultado.
            if (hadInfo && !after.HasInfo) notes.Add(NoteSection.Removed, "La información del documento (título, autor, programa y fechas).");
            // «Los metadatos» son todos: solo se dice si se comprobó que no queda ninguno.
            if ((before.HasXmp || before.Objects.Metadata > 0) && !metadata)
            {
                notes.Add(NoteSection.Removed, complete ? "Los metadatos XMP, también los de imágenes y otras partes del archivo." : "Los metadatos XMP que se encontraron.");
            }
            if ((before.PrivateData > 0 || before.Objects.PrivateData > 0) && !privateData)
            {
                notes.Add(NoteSection.Removed, complete ? "Los datos privados de aplicaciones de edición." : "Los datos privados de aplicaciones de edición que se encontraron.");
            }
            if (before.Objects.EmbeddedFiles > after.Objects.EmbeddedFiles) notes.Add(NoteSection.Removed, $"Archivos adjuntos: {before.Objects.EmbeddedFiles - after.Objects.EmbeddedFiles}.");
            if ((before.HasJavaScript || before.Objects.Scripts > 0) && !scripts)
            {
                notes.Add(NoteSection.Removed, complete ? "Los scripts y las acciones automáticas." : "Los scripts y las acciones automáticas que se encontraron.");
            }
            if (comments > 0) notes.Add(NoteSection.Removed, $"Comentarios: {comments}.");
            bool hadOutline = FPDFBookmark_GetFirstChild(_document, IntPtr.Zero) != IntPtr.Zero;
            if (hadOutline) notes.Add(request.KeepOutline ? NoteSection.Kept : NoteSection.Removed, "El índice (marcadores).");
            if (rasterized.Length > 0)
            {
                notes.Add(NoteSection.Removed, $"{rasterized.Length} página(s) con capas se convirtieron en imagen: el contenido de las capas ocultas ya no está; " +
                          "en esas páginas el texto ya no se puede seleccionar.");
            }
            if (before.Signatures > 0)
            {
                bool kept = request.Form == FormCleanup.Keep && after.Signatures > 0;
                notes.Add(kept ? NoteSection.Kept : NoteSection.Removed, kept
                    ? $"La copia conserva {after.Signatures} firma(s) digital(es), pero ya no son válidas: el documento cambió después de firmarse."
                    : $"Se quitaron {before.Signatures} firma(s) digital(es) junto con los datos del formulario.");
            }
            if (request.Form == FormCleanup.ClearValues && before.FilledFields > 0) notes.Add(NoteSection.Removed, $"Se vaciaron {before.FilledFields} campo(s) del formulario.");
            if (request.Form == FormCleanup.Flatten && before.HasForm) notes.Add(NoteSection.Removed, "Lo escrito en el formulario quedó fijo en la página y el formulario se quitó.");
            if (request.Form == FormCleanup.Keep && after.FilledFields > 0)
            {
                notes.Add(NoteSection.Kept, $"Se conservaron {after.FilledFields} campo(s) con datos escritos, como eligió.");
            }
            if (after.LayerPages.Length > 0 || after.Layers > 0)
            {
                notes.Add(NoteSection.Kept, $"El documento conserva {Math.Max(after.Layers, after.LayerPages.Length)} capa(s) ({after.HiddenLayers} oculta(s) al abrir): su contenido sigue en el archivo.");
            }
            Verification verification;
            if (scripts || files || metadata || privateData || after.HasInfo)
            {
                verification = Verification.Failed;
                notes.Add(NoteSection.Attention, "Aviso: la verificación encontró restos (" + string.Join(", ", new[]
                {
                    scripts ? "scripts" : null, files ? "adjuntos" : null, metadata ? "metadatos XMP" : null,
                    privateData ? "datos privados de aplicaciones" : null, after.HasInfo ? "información del documento" : null,
                }.OfType<string>()) + "). Revise el archivo con otra herramienta antes de compartirlo.");
            }
            else if (!complete)
            {
                verification = Verification.Partial;
                notes.Add(NoteSection.Attention, "La copia puede conservar metadatos, adjuntos o scripts, porque no se pudo revisar entera. Revísela con otra herramienta antes de compartirla.");
            }
            else
            {
                verification = Verification.Complete;
                notes.Add(NoteSection.Checked, "Verificación del resultado: se revisó la copia completa y no se encontró información del documento, metadatos XMP, datos privados de aplicaciones, adjuntos ni scripts.");
            }
            if (!after.Objects.Complete) notes.Add(NoteSection.NotReviewed, "El archivo tiene demasiados objetos: no se revisaron todos.");
            if (after.Warnings > 0) notes.Add(NoteSection.NotReviewed, "La copia tiene partes dañadas que no se pudieron leer bien.");
            foreach (string note in StructureNotes(before)) notes.Add(NoteSection.NotReviewed, note);
            notes.Add(NoteSection.NotReviewed, "No se revisa el contenido visible de las páginas (texto e imágenes). Para quitar datos que se ven, use Ocultar información.");
            return notes.With(result, verification);
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(plain);
            if (prepared is not null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(prepared);
        }
    }

    /// <summary>
    /// Sobre una copia en memoria: convierte en imagen las páginas indicadas (el contenido de las capas ocultas
    /// desaparece) y, si se pide o si alguna de esas páginas tenía campos, fija el formulario en las demás páginas.
    /// Antes de fijar se quitan los comentarios si el usuario pidió quitarlos, para que no queden fijos.
    /// </summary>
    private unsafe (byte[] Pdf, bool HadFields) PrepareWithPdfium(byte[] plain, int[] rasterize, bool flatten, bool removeComments)
    {
        IntPtr buffer = Marshal.AllocHGlobal(plain.Length);
        IntPtr temp = IntPtr.Zero;
        try
        {
            Marshal.Copy(plain, 0, buffer, plain.Length);
            temp = FPDF_LoadMemDocument64(buffer, (nuint)plain.Length, (byte[]?)null);
            if (temp == IntPtr.Zero) throw new EngineException(WorkerErrorCode.FileCorrupt, "No se pudo preparar la copia para limpiar.");
            bool hadFields = false;
            foreach (int index in rasterize) hadFields |= RasterizePage(temp, index, []);

            if (flatten || hadFields)
            {
                var done = new HashSet<int>(rasterize);
                int count = FPDF_GetPageCount(temp);
                for (int i = 0; i < count; i++)
                {
                    if (done.Contains(i)) continue;
                    IntPtr page = FPDF_LoadPage(temp, i);
                    if (page == IntPtr.Zero) continue;
                    try
                    {
                        if (removeComments)
                        {
                            for (int k = FPDFPage_GetAnnotCount(page) - 1; k >= 0; k--)
                            {
                                IntPtr annot = FPDFPage_GetAnnot(page, k);
                                if (annot == IntPtr.Zero) continue;
                                int subtype = FPDFAnnot_GetSubtype(annot);
                                FPDFPage_CloseAnnot(annot);
                                if (subtype is not (FPDF_ANNOT_WIDGET or 2)) _ = FPDFPage_RemoveAnnot(page, k); // 2 = enlace
                            }
                        }
                        _ = FPDFPage_Flatten(page, FLAT_NORMALDISPLAY);
                    }
                    finally
                    {
                        FPDF_ClosePage(page);
                    }
                }
            }
            return (Save(temp), hadFields);
        }
        finally
        {
            if (temp != IntPtr.Zero) FPDF_CloseDocument(temp);
            new Span<byte>((void*)buffer, plain.Length).Clear();
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>
    /// Limpieza con qpdf sobre el documento completo (así se conserva el formulario si se pide). Se quitan: la
    /// información del documento, los metadatos XMP, los datos privados de aplicaciones, los adjuntos, los scripts y
    /// acciones automáticas (del documento, de las páginas, de los campos y de los enlaces que no sean ir a una página o
    /// a una web) y, según lo elegido, los comentarios, el índice, los valores del formulario y las capas. Al escribir,
    /// qpdf deja fuera todo objeto que ya no se usa, así que lo quitado no queda en el archivo.
    /// </summary>
    private static byte[] DeepClean(byte[] pdf, SanitizeRequest request, bool removeForm, bool removeLayers, int limit)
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
            // Estén donde estén: una factura electrónica cuelga de /AF y una foto trae sus propios metadatos.
            _ = c.ForEachObject(o =>
            {
                foreach (string key in new[] { "/Metadata", "/PieceInfo", "/AF" }) c.Remove(o, key);
                if (c.Has(o, "/Title") && c.Has(o, "/A")) c.CleanActions(o); // entrada del índice
            }, limit);
            foreach (string key in new[] { "/Metadata", "/OpenAction", "/AA", "/PieceInfo", "/SpiderInfo", "/Perms", "/AF" }) c.Remove(root, key);
            if (!request.KeepOutline) c.Remove(root, "/Outlines");
            if (removeLayers) c.Remove(root, "/OCProperties");
            if (c.Has(root, "/Names"))
            {
                uint names = c.Get(root, "/Names");
                c.Remove(names, "/JavaScript");
                c.Remove(names, "/EmbeddedFiles");
            }
            if (removeForm)
            {
                c.Remove(root, "/AcroForm");
            }
            else if (c.Has(root, "/AcroForm"))
            {
                uint form = c.Get(root, "/AcroForm");
                c.Remove(form, "/XFA");
                if (c.Has(form, "/Fields"))
                {
                    c.CleanFieldTree(c.Get(form, "/Fields"), 0);
                    if (request.Form == FormCleanup.ClearValues)
                    {
                        c.ClearFieldValues(c.Get(form, "/Fields"), null, 0);
                        QpdfNative.qpdf_oh_replace_key(q, form, Z("/NeedAppearances"), QpdfNative.qpdf_oh_new_bool(q, 1));
                    }
                }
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
                    if (c.IsName(subtype, "/FileAttachment"))
                    {
                        c.Remove(annot, "/FS"); // su ventana emergente o una respuesta todavía apuntan aquí y salvarían el archivo
                        continue;
                    }
                    if (c.IsName(subtype, "/Popup") && c.Has(annot, "/Parent") && c.IsName(c.Get(c.Get(annot, "/Parent"), "/Subtype"), "/FileAttachment")) continue;
                    if (widget && removeForm) continue;               // campo de un formulario quitado
                    if (request.RemoveComments && !widget && !link) continue;
                    c.CleanActions(annot);
                    c.Remove(annot, "/PieceInfo");
                    QpdfNative.qpdf_oh_append_item(q, keep, annot);
                }
                QpdfNative.qpdf_oh_replace_key(q, page, Z("/Annots"), keep);
            }

            Check(q, QpdfNative.qpdf_init_write_memory(q), "preparar la escritura");
            Check(q, QpdfNative.qpdf_write(q), "escribir el documento");
            ulong length = (ulong)QpdfNative.qpdf_get_buffer_length(q);
            if (length == 0 || length > Limits.MaxDocumentBytes) throw new EngineException(WorkerErrorCode.OutOfMemory, "Resultado de tamaño inválido.");
            var result = new byte[length];
            Marshal.Copy(QpdfNative.qpdf_get_buffer(q), result, 0, (int)length);
            QpdfNative.qpdf_oh_release_all(q);
            return result;
        }
        finally
        {
            QpdfNative.qpdf_cleanup(ref q);
        }
    }

    /// <summary>Notas del informe, cada una con la parte a la que pertenece.</summary>
    private sealed class ReportNotes
    {
        private readonly List<(NoteSection Section, string Text)> _notes = [];

        public void Add(NoteSection section, string text) => _notes.Add((section, text));

        public ProcessedDocument With(byte[] pdf, Verification verification) =>
            new(pdf, [.. _notes.Select(n => n.Text)]) { Sections = [.. _notes.Select(n => n.Section)], Verification = verification };
    }

    /// <summary>Ayudas para recorrer objetos con la API en C de qpdf.</summary>
    private sealed partial class QpdfCleaner
    {
        private readonly IntPtr q;

        public QpdfCleaner(IntPtr qpdf) => q = qpdf;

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
            if (IsName(kind, "/GoTo") || IsName(kind, "/URI")) Remove(action, "/Next"); // detrás puede venir un script
            else Remove(oh, "/A");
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
