using System.Runtime.InteropServices;
using ThorPdf.Core;

namespace ThorPdf.Worker;

/// <summary>Lo que qpdf encuentra en la estructura del documento (antes y después de limpiar).</summary>
internal sealed record StructureReport(
    bool HasXmp, int PrivateData, int FilledFields, int Signatures, int Layers, int HiddenLayers, int[] LayerPages,
    bool HasXfa, int Warnings, bool HasInfo, bool HasJavaScript, bool HasEmbeddedFiles, bool HasForm, int MaxDepthHits, ObjectScan Objects);

/// <summary>
/// Lo que aparece al mirar todos los objetos del archivo, estén donde estén: los adjuntos y los metadatos no cuelgan solo de los lugares
/// habituales (una factura electrónica va en /AF, una foto lleva sus propios metadatos).
/// </summary>
/// <param name="Complete">Falso si quedó algo sin mirar: demasiados objetos, o uno anidado a demasiada profundidad.</param>
internal sealed record ObjectScan(int Metadata, int PrivateData, int EmbeddedFiles, int Scripts, bool Complete);

internal sealed partial class PdfEngine
{
    private const int MaxFieldDepth = 32;

    /// <summary>Objetos que se miran uno por uno. Con más, el informe dice que no se revisaron todos.</summary>
    private const int MaxScannedObjects = 1_000_000;

    /// <summary>
    /// Recorre el catálogo, las páginas y el formulario con qpdf. Cuenta lo que la limpieza puede quitar y lo que el
    /// usuario debe saber (firmas, capas ocultas, avisos de estructura). Nunca modifica el documento.
    /// </summary>
    private static StructureReport InspectStructure(byte[] pdf, int maxObjects = MaxScannedObjects)
    {
        IntPtr q = QpdfNative.qpdf_init();
        try
        {
            QpdfNative.qpdf_silence_errors(q);
            Check(q, QpdfNative.qpdf_read_memory(q, Z("documento"), pdf, (ulong)pdf.Length, null), "leer el documento");
            var c = new QpdfCleaner(q);
            uint root = QpdfNative.qpdf_get_root(q);

            bool hasXmp = c.Has(root, "/Metadata");
            int privateData = c.Has(root, "/PieceInfo") ? 1 : 0;

            int layers = 0, hidden = 0;
            if (c.Has(root, "/OCProperties"))
            {
                uint ocp = c.Get(root, "/OCProperties");
                layers = c.Count(c.Get(ocp, "/OCGs"));
                hidden = c.HiddenLayers(ocp, layers);
            }

            bool hasForm = c.Has(root, "/AcroForm"), hasXfa = false;
            int filled = 0, signatures = 0, depthHits = 0;
            if (hasForm)
            {
                uint form = c.Get(root, "/AcroForm");
                hasXfa = c.Has(form, "/XFA");
                if (c.Has(form, "/Fields")) c.CountFields(c.Get(form, "/Fields"), null, 0, ref filled, ref signatures, ref depthHits);
            }

            bool js = false, embedded = false;
            if (c.Has(root, "/Names"))
            {
                uint names = c.Get(root, "/Names");
                js = c.Has(names, "/JavaScript");
                embedded = c.Has(names, "/EmbeddedFiles");
            }

            var layerPages = new List<int>();
            int pages = QpdfNative.qpdf_get_num_pages(q);
            for (int i = 0; i < pages; i++)
            {
                uint page = QpdfNative.qpdf_get_page_n(q, (UIntPtr)i);
                if (c.Has(page, "/PieceInfo")) privateData++;
                if (layers > 0 && c.PageUsesLayers(page)) layerPages.Add(i);
            }

            var objects = c.ScanObjects(maxObjects);

            int warnings = 0;
            while (QpdfNative.qpdf_more_warnings(q) != 0 && warnings < 10_000)
            {
                _ = QpdfNative.qpdf_next_warning(q);
                warnings++;
            }
            QpdfNative.qpdf_oh_release_all(q);
            return new StructureReport(hasXmp, privateData, filled, signatures, layers, hidden, [.. layerPages], hasXfa, warnings, c.Has(QpdfNative.qpdf_get_trailer(q), "/Info"), js, embedded,
                hasForm, depthHits, objects);
        }
        finally
        {
            QpdfNative.qpdf_cleanup(ref q);
        }
    }

    /// <summary>Recorridos de lectura sobre objetos de qpdf (se suman a <see cref="QpdfCleaner"/>).</summary>
    private sealed partial class QpdfCleaner
    {
        public int Count(uint array) => QpdfNative.qpdf_oh_is_array(q, array) != 0 ? QpdfNative.qpdf_oh_get_array_n_items(q, array) : 0;

        private const int MaxKeys = 10_000;

        /// <summary>Claves de un diccionario (se copian antes de usarlas: el iterador de qpdf es único).</summary>
        public List<string> Keys(uint dict)
        {
            var keys = new List<string>();
            if (QpdfNative.qpdf_oh_is_dictionary(q, dict) == 0) return keys;
            QpdfNative.qpdf_oh_begin_dict_key_iter(q, dict);
            while (QpdfNative.qpdf_oh_dict_more_keys(q) != 0 && keys.Count < MaxKeys)
            {
                if (Marshal.PtrToStringUTF8(QpdfNative.qpdf_oh_dict_next_key(q)) is { } key) keys.Add(key);
            }
            return keys;
        }

        /// <summary>Capas ocultas al abrir: las apagadas o, si todas parten apagadas, las que nadie enciende.</summary>
        public int HiddenLayers(uint properties, int layers)
        {
            if (!Has(properties, "/D")) return 0;
            uint initial = Get(properties, "/D");
            int count = IsName(Get(initial, "/BaseState"), "/OFF") ? layers - Count(Get(initial, "/ON")) : Count(Get(initial, "/OFF"));
            return Math.Clamp(count, 0, layers);
        }

        /// <summary>Recorre los objetos numerados del archivo. La acción recibe el diccionario de cada uno (también el de los flujos).</summary>
        /// <returns>Falso si no se recorrieron todos.</returns>
        public bool ForEachObject(Action<uint> action, int maxObjects = MaxScannedObjects)
        {
            uint size = Get(QpdfNative.qpdf_get_trailer(q), "/Size");
            int last = QpdfNative.qpdf_oh_get_int_value_as_int(q, size) - 1;
            for (int id = 1; id <= Math.Min(last, maxObjects); id++)
            {
                uint oh = QpdfNative.qpdf_get_object_by_id(q, id, 0);
                bool stream = QpdfNative.qpdf_oh_is_stream(q, oh) != 0;
                uint dictionary = stream ? QpdfNative.qpdf_oh_get_dict(q, oh) : oh;
                if (QpdfNative.qpdf_oh_is_dictionary(q, dictionary) != 0) action(dictionary);
                if (stream) QpdfNative.qpdf_oh_release(q, dictionary);
                QpdfNative.qpdf_oh_release(q, oh);
            }
            return last >= 1 && last <= maxObjects; // sin un total creíble no se puede decir que se miraron todos
        }

        /// <summary>Lo que se busca, tal como qpdf lo escribe. Sirve para no recorrer por dentro los objetos que no lo tienen.</summary>
        private static readonly byte[][] Traces = ["/Metadata"u8.ToArray(), "/PieceInfo"u8.ToArray(), "/EF"u8.ToArray(), "/EmbeddedFile"u8.ToArray(), "/J"u8.ToArray()];

        public ObjectScan ScanObjects(int maxObjects)
        {
            int metadata = 0, privateData = 0, files = 0, specs = 0, scripts = 0;
            bool deep = false;
            // Un dato puede ir dentro de otro objeto, sin número propio: también se mira ahí.
            void Look(uint o, int depth)
            {
                if (depth > MaxFieldDepth) { deep = true; return; }
                if (QpdfNative.qpdf_oh_is_array(q, o) != 0)
                {
                    for (int i = 0, n = QpdfNative.qpdf_oh_get_array_n_items(q, o); i < n; i++) Inside(QpdfNative.qpdf_oh_get_array_item(q, o, i), depth);
                    return;
                }
                if (Has(o, "/Metadata") && (depth == 0 || IsXmp(Get(o, "/Metadata")))) metadata++;
                if (Has(o, "/PieceInfo") && depth == 0) privateData++;
                if (IsFileSpec(o)) specs++;
                if ((Has(o, "/S") && Has(o, "/JS")) || (Has(o, "/S") && IsName(Get(o, "/S"), "/JavaScript"))) scripts++;
                if (Has(o, "/Type") && IsName(Get(o, "/Type"), "/EmbeddedFile")) files++;
                var keys = Keys(o);
                if (keys.Count >= MaxKeys) deep = true;
                foreach (string key in keys) Inside(Get(o, key), depth);
            }
            void Inside(uint child, int depth)
            {
                bool container = QpdfNative.qpdf_oh_is_dictionary(q, child) != 0 || QpdfNative.qpdf_oh_is_array(q, child) != 0;
                if (container && QpdfNative.qpdf_oh_is_indirect(q, child) == 0) Look(child, depth + 1); // los numerados tienen su propio turno
                QpdfNative.qpdf_oh_release(q, child);
            }
            bool complete = ForEachObject(o =>
            {
                if (HasTrace(o)) Look(o, 0);
            }, maxObjects);
            return new ObjectScan(metadata, privateData, Math.Max(files, specs), scripts, complete && !deep);
        }

        private unsafe bool HasTrace(uint o)
        {
            var text = MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)QpdfNative.qpdf_oh_unparse_resolved(q, o));
            foreach (byte[] trace in Traces)
            {
                if (text.IndexOf(trace) >= 0) return true;
            }
            return false;
        }

        /// <summary>/EF con un archivo dentro: una fuente de la página también puede llamarse «EF».</summary>
        private bool IsFileSpec(uint oh)
        {
            if (!Has(oh, "/EF")) return false;
            uint files = Get(oh, "/EF");
            return new[] { "/F", "/UF", "/DOS", "/Mac", "/Unix" }.Any(k => Has(files, k));
        }

        /// <summary>Por su contenido y no solo por el nombre: una imagen de la página también puede llamarse «Metadata».</summary>
        private bool IsXmp(uint oh)
        {
            if (QpdfNative.qpdf_oh_is_stream(q, oh) == 0) return false;
            uint dictionary = QpdfNative.qpdf_oh_get_dict(q, oh);
            return IsName(Get(dictionary, "/Type"), "/Metadata") || IsName(Get(dictionary, "/Subtype"), "/XML");
        }

        /// <summary>Tipo de campo (/Tx, /Btn, /Ch, /Sig), heredado del padre si el campo no lo dice.</summary>
        public string? FieldType(uint field, string? inherited)
        {
            if (!Has(field, "/FT")) return inherited;
            uint ft = Get(field, "/FT");
            foreach (string t in new[] { "/Tx", "/Btn", "/Ch", "/Sig" })
            {
                if (IsName(ft, t)) return t;
            }
            return inherited;
        }

        /// <summary>El campo tiene algo escrito, marcado o elegido (o una firma).</summary>
        public bool HasValue(uint field)
        {
            if (!Has(field, "/V")) return false;
            uint v = Get(field, "/V");
            if (QpdfNative.qpdf_oh_is_null(q, v) != 0) return false;
            if (QpdfNative.qpdf_oh_is_string(q, v) != 0)
            {
                _ = QpdfNative.qpdf_oh_get_binary_string_value(q, v, out UIntPtr length);
                return length != UIntPtr.Zero;
            }
            if (QpdfNative.qpdf_oh_is_name(q, v) != 0) return !IsName(v, "/Off");
            if (QpdfNative.qpdf_oh_is_array(q, v) != 0) return Count(v) > 0;
            return QpdfNative.qpdf_oh_is_dictionary(q, v) != 0; // firma
        }

        public void CountFields(uint array, string? inherited, int depth, ref int filled, ref int signatures, ref int depthHits)
        {
            if (QpdfNative.qpdf_oh_is_array(q, array) == 0) return;
            if (depth > MaxFieldDepth) { depthHits++; return; }
            int count = Math.Min(Count(array), Limits.MaxFormFields * 4);
            for (int i = 0; i < count; i++)
            {
                uint field = QpdfNative.qpdf_oh_get_array_item(q, array, i);
                if (QpdfNative.qpdf_oh_is_dictionary(q, field) == 0) continue;
                string? ft = FieldType(field, inherited);
                if (HasValue(field))
                {
                    if (ft == "/Sig") signatures++;
                    else filled++;
                }
                if (Has(field, "/Kids")) CountFields(Get(field, "/Kids"), ft, depth + 1, ref filled, ref signatures, ref depthHits);
            }
        }

        /// <summary>
        /// La página usa capas: recursos /Properties que son grupos (/OCG u /OCMD), objetos /XObject marcados con /OC
        /// (también un nivel dentro de formularios XObject) o anotaciones con /OC.
        /// </summary>
        public bool PageUsesLayers(uint page) => ResourcesUseLayers(Get(page, "/Resources"), 0) || AnnotationsUseLayers(page);

        private bool ResourcesUseLayers(uint resources, int depth)
        {
            if (QpdfNative.qpdf_oh_is_dictionary(q, resources) == 0 || depth > 3) return false;
            if (Has(resources, "/Properties"))
            {
                uint props = Get(resources, "/Properties");
                foreach (string key in Keys(props))
                {
                    uint p = Get(props, key);
                    uint type = Get(p, "/Type");
                    if (IsName(type, "/OCG") || IsName(type, "/OCMD")) return true;
                }
            }
            if (Has(resources, "/XObject"))
            {
                uint xobjects = Get(resources, "/XObject");
                foreach (string key in Keys(xobjects).Take(2000))
                {
                    uint x = Get(xobjects, key);
                    if (Has(x, "/OC")) return true;
                    if (Has(x, "/Resources") && ResourcesUseLayers(Get(x, "/Resources"), depth + 1)) return true;
                }
            }
            return false;
        }

        private bool AnnotationsUseLayers(uint page)
        {
            if (!Has(page, "/Annots")) return false;
            uint annots = Get(page, "/Annots");
            int n = Math.Min(Count(annots), Limits.MaxListedAnnotations * 4);
            for (int i = 0; i < n; i++)
            {
                if (Has(QpdfNative.qpdf_oh_get_array_item(q, annots, i), "/OC")) return true;
            }
            return false;
        }

        /// <summary>
        /// Vacía el formulario: borra lo escrito y lo elegido, desmarca casillas y quita las firmas. Las apariencias
        /// de texto se quitan para que no muestren el valor anterior; el lector las vuelve a dibujar vacías.
        /// </summary>
        public void ClearFieldValues(uint array, string? inherited, int depth)
        {
            if (depth > MaxFieldDepth || QpdfNative.qpdf_oh_is_array(q, array) == 0) return;
            int count = Math.Min(Count(array), Limits.MaxFormFields * 4);
            for (int i = 0; i < count; i++)
            {
                uint node = QpdfNative.qpdf_oh_get_array_item(q, array, i);
                if (QpdfNative.qpdf_oh_is_dictionary(q, node) == 0) continue;
                string? ft = FieldType(node, inherited);
                bool widget = IsName(Get(node, "/Subtype"), "/Widget") || Has(node, "/Rect");
                if (ft == "/Btn")
                {
                    if (Has(node, "/V")) QpdfNative.qpdf_oh_replace_key(q, node, Z("/V"), QpdfNative.qpdf_oh_new_name(q, Z("/Off")));
                    if (Has(node, "/DV")) QpdfNative.qpdf_oh_replace_key(q, node, Z("/DV"), QpdfNative.qpdf_oh_new_name(q, Z("/Off")));
                    // Solo se desmarca si la casilla tiene dibujo para «apagada»; así no desaparecen los botones.
                    if (Has(node, "/AS") && Has(node, "/AP") && Has(Get(Get(node, "/AP"), "/N"), "/Off"))
                    {
                        QpdfNative.qpdf_oh_replace_key(q, node, Z("/AS"), QpdfNative.qpdf_oh_new_name(q, Z("/Off")));
                    }
                }
                else
                {
                    Remove(node, "/V");
                    Remove(node, "/DV"); // valor por defecto: también puede contener lo escrito
                    Remove(node, "/RV");
                    Remove(node, "/I");
                    if (widget) Remove(node, "/AP");
                }
                if (Has(node, "/Kids")) ClearFieldValues(Get(node, "/Kids"), ft, depth + 1);
            }
        }
    }
}
