using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Identificar formularios: propone campos a partir de los cuadros dibujados en una página (<see cref="FieldDetector"/>)
/// y crea los campos elegidos como un formulario AcroForm estándar (con qpdf), que se rellena en THOR y en cualquier
/// otro lector. El resultado vuelve al visor como el mismo documento con un cambio pendiente hasta Guardar.
/// </summary>
internal sealed partial class PdfEngine
{
    private const double DetectPixelsPerPoint = 2.0; // 144 ppp: líneas de 0,5 pt siguen siendo visibles
    private const int DetectMaxSide = 2600;
    private const int MaxFieldsPerPage = 300;

    public FormFieldProposal[] DetectFormFields(int pageIndex)
    {
        RequireDocument();
        RequirePage(pageIndex);
        if (FPDF_GetPageSizeByIndex(_document, pageIndex, out double wPt, out double hPt) == 0 || wPt <= 0 || hPt <= 0)
        {
            throw new EngineException(WorkerErrorCode.PageError, $"No se pudo medir la página {pageIndex + 1}.");
        }
        double scale = Math.Min(DetectPixelsPerPoint, DetectMaxSide / Math.Max(wPt, hPt));
        int pw = Math.Max(1, (int)Math.Round(wPt * scale)), ph = Math.Max(1, (int)Math.Round(hPt * scale));
        byte[] render = Render(_document, new RenderPageRequest(pageIndex, pw, ph, 0), _form);
        // Umbral según el fondo de la página: bordes celestes o grises claros (formularios con estilo) o papel
        // escaneado algo gris. Los círculos usan una máscara más estricta.
        var lum = new byte[pw * ph];
        var histogram = new int[256];
        for (int i = 0, s = MessageCodec.PageBitmapHeaderSize; i < lum.Length; i++, s += 4)
        {
            lum[i] = (byte)((render[s] * 29 + render[s + 1] * 150 + render[s + 2] * 77) >> 8);
            histogram[lum[i]]++;
        }
        int background = 128;
        for (int v = 129; v < 256; v++) if (histogram[v] > histogram[background]) background = v;
        int lineThreshold = Math.Clamp(background - 30, 120, 235), blobThreshold = Math.Clamp(background - 55, 110, 215);
        var dark = new bool[lum.Length];
        var blob = new bool[lum.Length];
        for (int i = 0; i < lum.Length; i++)
        {
            dark[i] = lum[i] < lineThreshold;
            blob[i] = lum[i] < blobThreshold;
        }
        var boxes = new FieldDetector(dark, pw, ph, scale, blob).Run(MaxFieldsPerPage);

        IntPtr page = FPDF_LoadPage(_document, pageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {pageIndex + 1}.");
        IntPtr text = FPDFText_LoadPage(page);
        try
        {
            var widgets = ExistingWidgets(page);
            var proposals = new List<FormFieldProposal>();
            var radios = new List<(FieldDetector.Box Box, string Option)>();
            foreach (var b in boxes)
            {
                float x = b.X0 / (float)pw, y = b.Y0 / (float)ph, w = (b.X1 - b.X0) / (float)pw, h = (b.Y1 - b.Y0) / (float)ph;
                if (widgets.Any(r => Overlap(r, x, y, w, h) > 0.5)) continue; // ya es un campo
                switch (b.Kind)
                {
                    case FormFieldKind.Radio:
                        // Una letra «o» del texto no es una opción (el texto invisible del OCR no cuenta: puede haber
                        // leído el círculo como una «o»).
                        if (LetterInside(text, page, x, y, w, h)) continue;
                        radios.Add((b, ""));
                        break;
                    case FormFieldKind.CheckBox:
                        proposals.Add(new FormFieldProposal(FormFieldKind.CheckBox, x, y, w, h,
                            Label(TextNear(text, page, x + w + 0.004f, y - h * 0.3f, 0.45f, h * 1.6f, last: false))));
                        break;
                    default:
                        string name = Label(TextNear(text, page, Math.Max(0, x - 0.30f), y, x - 0.004f - Math.Max(0, x - 0.30f), h, last: true));
                        if (name.Length == 0) name = Label(TextNear(text, page, x, Math.Max(0, y - 0.025f), w, Math.Min(y, 0.025f), last: true));
                        proposals.Add(new FormFieldProposal(FormFieldKind.Text, x, y, w, h, name));
                        break;
                }
            }
            proposals.AddRange(GroupRadios(radios, text, page, pw, ph));
            return [.. Number(proposals).Take(MaxFieldsPerPage).Select(f => f with { Page = pageIndex })];
        }
        finally
        {
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
    }

    /// <summary>Opciones en la misma fila y cerca entre sí: una pregunta con varias respuestas.</summary>
    private static List<FormFieldProposal> GroupRadios(List<(FieldDetector.Box Box, string Option)> radios, IntPtr text, IntPtr page, int pw, int ph)
    {
        var result = new List<FormFieldProposal>();
        var pending = radios.Select(r => r.Box).OrderBy(b => b.Y0).ThenBy(b => b.X0).ToList();
        while (pending.Count > 0)
        {
            var first = pending[0];
            int cy = (first.Y0 + first.Y1) / 2, size = first.Y1 - first.Y0;
            var row = pending.Where(b => Math.Abs((b.Y0 + b.Y1) / 2 - cy) <= size).OrderBy(b => b.X0).ToList();
            pending.RemoveAll(row.Contains);
            float fx = row[0].X0 / (float)pw, fy = row[0].Y0 / (float)ph, fh = size / (float)ph;
            string group = Label(TextNear(text, page, Math.Max(0, fx - 0.32f), fy - fh, fx - 0.004f - Math.Max(0, fx - 0.32f), fh * 3, last: true));
            for (int i = 0; i < row.Count; i++)
            {
                var b = row[i];
                float x = b.X0 / (float)pw, y = b.Y0 / (float)ph, w = (b.X1 - b.X0) / (float)pw, h = (b.Y1 - b.Y0) / (float)ph;
                float right = i + 1 < row.Count ? row[i + 1].X0 / (float)pw - 0.004f : Math.Min(1f, x + w + 0.3f);
                string option = Label(TextNear(text, page, x + w + 0.003f, y - h * 0.5f, Math.Max(0.001f, right - x - w - 0.003f), h * 2, last: false));
                result.Add(new FormFieldProposal(FormFieldKind.Radio, x, y, w, h,
                    group.Length > 0 && option.Length > 0 ? $"{group} · {option}" : option.Length > 0 ? option : group,
                    group, option));
            }
        }
        return result;
    }

    /// <summary>Nombres que faltan o se repiten: «Campo 3», «Nombre 2».</summary>
    private static IEnumerable<FormFieldProposal> Number(List<FormFieldProposal> fields)
    {
        int text = 0, check = 0, groups = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var groupNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in fields)
        {
            var field = f;
            if (f.Kind == FormFieldKind.Radio)
            {
                string key = f.Group.Length > 0 ? f.Group : $"#{f.Y:0.000}";
                if (!groupNames.TryGetValue(key, out string? g))
                {
                    g = f.Group.Length > 0 ? f.Group : $"Opciones {++groups}";
                    groupNames[key] = g;
                }
                string option = f.Option.Length > 0 ? f.Option : "Opción";
                field = f with { Group = g, Option = option, Name = $"{g} · {option}" };
            }
            else if (f.Name.Length == 0)
            {
                field = f with { Name = f.Kind == FormFieldKind.CheckBox ? $"Casilla {++check}" : $"Campo {++text}" };
            }
            string unique = field.Name;
            for (int n = 2; field.Kind != FormFieldKind.Radio && !seen.Add(unique); n++) unique = $"{field.Name} {n}";
            yield return field with { Name = unique };
        }
    }

    /// <summary>Limpia un texto leído para usarlo como nombre de campo.</summary>
    internal static string Label(string raw)
    {
        string s = string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        s = s.Trim().TrimEnd(':', '.', '*', '_', '-', '…').Trim();
        while (s.Contains("__", StringComparison.Ordinal)) s = s.Replace("__", "_", StringComparison.Ordinal);
        s = s.Trim('_', ' ');
        return s.Length > 60 ? s[..60].TrimEnd() : s;
    }

    /// <summary>Texto en un rectángulo relativo de la página; con <paramref name="last"/>, la última línea.</summary>
    private static unsafe string TextNear(IntPtr text, IntPtr page, float x, float y, float w, float h, bool last)
    {
        if (text == IntPtr.Zero || w <= 0 || h <= 0) return "";
        x = Math.Clamp(x, 0, 1); y = Math.Clamp(y, 0, 1);
        w = Math.Min(w, 1 - x); h = Math.Min(h, 1 - y);
        var (l, t) = ToPage(page, x, y);
        var (r, b) = ToPage(page, x + w, y + h);
        double left = Math.Min(l, r), right = Math.Max(l, r), top = Math.Max(t, b), bottom = Math.Min(t, b);
        int count = FPDFText_GetBoundedText(text, left, top, right, bottom, null, 0);
        if (count <= 0) return "";
        count = Math.Min(count, 400);
        char* buffer = stackalloc char[count + 1];
        int got = FPDFText_GetBoundedText(text, left, top, right, bottom, buffer, count);
        string s = new string(buffer, 0, Math.Clamp(got, 0, count)).Replace("\0", "", StringComparison.Ordinal);
        var lines = s.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0) return "";
        return last ? lines[^1] : lines[0];
    }

    /// <summary>
    /// Una letra del texto ocupa el centro del recuadro: si es visible, o si es parte de una palabra del OCR (la «o»
    /// de «generado»). Una letra suelta del OCR no cuenta: suele ser el propio círculo leído como «o».
    /// </summary>
    private static bool LetterInside(IntPtr text, IntPtr page, float x, float y, float w, float h)
    {
        if (text == IntPtr.Zero) return false;
        var (l, t) = ToPage(page, x + w * 0.2f, y + h * 0.2f);
        var (r, b) = ToPage(page, x + w * 0.8f, y + h * 0.8f);
        double left = Math.Min(l, r), right = Math.Max(l, r), bottom = Math.Min(t, b), top = Math.Max(t, b);
        int count = Math.Min(FPDFText_CountChars(text), 100_000);
        for (int i = 0; i < count; i++)
        {
            if (FPDFText_GetCharBox(text, i, out double cl, out double cr, out double cb, out double ct) == 0) continue;
            if (cr < left || cl > right || ct < bottom || cb > top) continue;
            uint u = FPDFText_GetUnicode(text, i);
            if (u > 0xFFFF || !char.IsLetterOrDigit((char)u)) continue;
            IntPtr obj = FPDFText_GetTextObject(text, i);
            bool invisible = obj != IntPtr.Zero && FPDFTextObj_GetTextRenderMode(obj) == 3;
            if (!invisible) return true;
            double size = Math.Max(1, ct - cb);
            if (IsWordNeighbor(text, i - 1, count, cl, cb, ct, size) || IsWordNeighbor(text, i + 1, count, cr, cb, ct, size)) return true;
        }
        return false;
    }

    /// <summary>El carácter vecino es una letra en la misma línea y pegada (misma palabra).</summary>
    private static bool IsWordNeighbor(IntPtr text, int index, int count, double edge, double bottom, double top, double size)
    {
        if (index < 0 || index >= count) return false;
        uint u = FPDFText_GetUnicode(text, index);
        if (u > 0xFFFF || !char.IsLetterOrDigit((char)u)) return false;
        if (FPDFText_GetCharBox(text, index, out double l, out double r, out double b, out double t) == 0) return false;
        bool sameLine = Math.Min(t, top) - Math.Max(b, bottom) > -0.5 * size;
        double gap = Math.Min(Math.Abs(l - edge), Math.Abs(r - edge));
        return sameLine && gap < 0.6 * size;
    }

    private static List<(float X, float Y, float W, float H)> ExistingWidgets(IntPtr page)
    {
        var list = new List<(float, float, float, float)>();
        int count = Math.Min(FPDFPage_GetAnnotCount(page), Limits.MaxListedAnnotations);
        for (int i = 0; i < count; i++)
        {
            IntPtr annot = FPDFPage_GetAnnot(page, i);
            if (annot == IntPtr.Zero) continue;
            try
            {
                if (FPDFAnnot_GetSubtype(annot) != FPDF_ANNOT_WIDGET || FPDFAnnot_GetRect(annot, out var rc) == 0) continue;
                var n = Normalize(page, rc.Left, Math.Max(rc.Top, rc.Bottom), rc.Right, Math.Min(rc.Top, rc.Bottom), 0);
                list.Add((n.X, n.Y, n.Width, n.Height));
            }
            finally
            {
                FPDFPage_CloseAnnot(annot);
            }
        }
        return list;
    }

    private static double Overlap((float X, float Y, float W, float H) a, float x, float y, float w, float h)
    {
        double ix = Math.Max(0, Math.Min(a.X + a.W, x + w) - Math.Max(a.X, x));
        double iy = Math.Max(0, Math.Min(a.Y + a.H, y + h) - Math.Max(a.Y, y));
        double area = Math.Max(1e-9, (double)w * h);
        return ix * iy / area;
    }

    // ---------------------------------------------------------------- Crear los campos

    /// <summary>
    /// Devuelve el documento completo con los campos agregados (no modifica el abierto: el visor lo vuelve a cargar
    /// como cambio pendiente). Campos de texto, casillas y grupos de opciones con su apariencia, fuente Helvetica.
    /// </summary>
    public byte[] AddFormFields(AddFormFieldsRequest request)
    {
        RequireDocument();
        RequireAnnotationsAllowed();
        if (IsEncrypted) throw new EngineException(WorkerErrorCode.InvalidRequest, "Quite primero la protección del documento para crear campos.");
        foreach (var f in request.Fields) RequirePage(f.Page);

        // Rectángulos en puntos PDF de cada página (las coordenadas relativas son de la página tal como se ve).
        var rects = new (double L, double B, double R, double T)[request.Fields.Length];
        foreach (var group in request.Fields.Select((f, i) => (f, i)).GroupBy(x => x.f.Page))
        {
            IntPtr page = FPDF_LoadPage(_document, group.Key);
            if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {group.Key + 1}.");
            try
            {
                foreach (var (f, i) in group)
                {
                    var (x1, y1) = ToPage(page, f.X, f.Y);
                    var (x2, y2) = ToPage(page, f.X + f.W, f.Y + f.H);
                    rects[i] = (Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));
                }
            }
            finally
            {
                FPDF_ClosePage(page);
            }
        }

        byte[] current = SaveWithChanges(new SaveDocumentRequest(AllowSignatureLoss: true)); // qpdf lo reescribe entero; la ventana ya avisó
        IntPtr q = QpdfNative.qpdf_init();
        try
        {
            QpdfNative.qpdf_silence_errors(q);
            Check(q, QpdfNative.qpdf_read_memory(q, Z("documento"), current, (ulong)current.Length, null), "leer el documento");
            new AcroFormBuilder(q).Add(request, rects);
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

    /// <summary>Arma los objetos del formulario con la API en C de qpdf.</summary>
    private sealed class AcroFormBuilder(IntPtr q)
    {
        private uint Name(string n) => QpdfNative.qpdf_oh_new_name(q, Z(n));
        private uint Str(string s) => QpdfNative.qpdf_oh_new_unicode_string(q, Z(s));
        private uint Int(long v) => QpdfNative.qpdf_oh_new_integer(q, v);
        private uint Real(double v) => QpdfNative.qpdf_oh_new_real_from_double(q, v, 3);
        private void Set(uint dict, string key, uint value) => QpdfNative.qpdf_oh_replace_key(q, dict, Z(key), value);
        private bool Has(uint dict, string key) => QpdfNative.qpdf_oh_has_key(q, dict, Z(key)) != 0;
        private uint Get(uint dict, string key) => QpdfNative.qpdf_oh_get_key(q, dict, Z(key));
        private uint Dict() => QpdfNative.qpdf_oh_new_dictionary(q);
        private uint Indirect(uint oh) => QpdfNative.qpdf_make_indirect_object(q, oh);

        private uint Array(params double[] values)
        {
            uint a = QpdfNative.qpdf_oh_new_array(q);
            foreach (double v in values) QpdfNative.qpdf_oh_append_item(q, a, Real(v));
            return a;
        }

        private uint Font(string baseFont, bool winAnsi)
        {
            uint f = Dict();
            Set(f, "/Type", Name("/Font"));
            Set(f, "/Subtype", Name("/Type1"));
            Set(f, "/BaseFont", Name(baseFont));
            if (winAnsi) Set(f, "/Encoding", Name("/WinAnsiEncoding"));
            return Indirect(f);
        }

        /// <summary>Flujo de apariencia (XObject de formulario) del tamaño del campo.</summary>
        private uint Appearance(double w, double h, string content, uint? font, string fontName)
        {
            uint stream = QpdfNative.qpdf_oh_new_stream(q);
            byte[] data = Encoding.ASCII.GetBytes(content);
            QpdfNative.qpdf_oh_replace_stream_data(q, stream, data, (UIntPtr)data.Length, QpdfNative.qpdf_oh_new_null(q), QpdfNative.qpdf_oh_new_null(q));
            uint dict = QpdfNative.qpdf_oh_get_dict(q, stream);
            Set(dict, "/Type", Name("/XObject"));
            Set(dict, "/Subtype", Name("/Form"));
            Set(dict, "/BBox", Array(0, 0, w, h));
            if (font is { } f)
            {
                uint fonts = Dict();
                Set(fonts, fontName, f);
                uint res = Dict();
                Set(res, "/Font", fonts);
                Set(dict, "/Resources", res);
            }
            return stream;
        }

        private static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>Nombre PDF ASCII para el valor de una opción («Mañana» → /Manana).</summary>
        private static string ExportName(string option, int index)
        {
            var sb = new StringBuilder();
            foreach (char c in option.Normalize(NormalizationForm.FormD))
            {
                if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9') sb.Append(c);
                else if (c == ' ' && sb.Length > 0 && sb[^1] != '_') sb.Append('_');
                if (sb.Length >= 40) break;
            }
            string s = sb.ToString().Trim('_');
            return "/" + (s.Length > 0 ? s : $"Opcion{index + 1}");
        }

        public void Add(AddFormFieldsRequest request, (double L, double B, double R, double T)[] rects)
        {
            uint root = QpdfNative.qpdf_get_root(q);

            uint helv = Font("/Helvetica", winAnsi: true);
            uint zadb = Font("/ZapfDingbats", winAnsi: false);

            uint form;
            if (Has(root, "/AcroForm") && QpdfNative.qpdf_oh_is_dictionary(q, Get(root, "/AcroForm")) != 0) form = Get(root, "/AcroForm");
            else
            {
                form = Indirect(Dict());
                Set(root, "/AcroForm", form);
            }
            uint fields = Has(form, "/Fields") && QpdfNative.qpdf_oh_is_array(q, Get(form, "/Fields")) != 0 ? Get(form, "/Fields") : QpdfNative.qpdf_oh_new_array(q);
            Set(form, "/Fields", fields);
            if (!Has(form, "/DA")) Set(form, "/DA", Str("/Helv 0 Tf 0 g"));
            uint dr = Has(form, "/DR") && QpdfNative.qpdf_oh_is_dictionary(q, Get(form, "/DR")) != 0 ? Get(form, "/DR") : Dict();
            Set(form, "/DR", dr);
            uint drFonts = Has(dr, "/Font") && QpdfNative.qpdf_oh_is_dictionary(q, Get(dr, "/Font")) != 0 ? Get(dr, "/Font") : Dict();
            Set(dr, "/Font", drFonts);
            if (!Has(drFonts, "/Helv")) Set(drFonts, "/Helv", helv);
            if (!Has(drFonts, "/ZaDb")) Set(drFonts, "/ZaDb", zadb);

            // Página y lista de anotaciones de cada página con campos nuevos.
            var pages = new Dictionary<int, (uint Page, uint Annots)>();
            (uint Page, uint Annots) PageOf(int index)
            {
                if (pages.TryGetValue(index, out var known)) return known;
                uint page = QpdfNative.qpdf_get_page_n(q, (UIntPtr)index);
                if (QpdfNative.qpdf_oh_is_dictionary(q, page) == 0) throw new EngineException(WorkerErrorCode.PageError, $"No se encontró la página {index + 1}.");
                uint list = Has(page, "/Annots") && QpdfNative.qpdf_oh_is_array(q, Get(page, "/Annots")) != 0 ? Get(page, "/Annots") : QpdfNative.qpdf_oh_new_array(q);
                Set(page, "/Annots", list);
                return pages[index] = (page, list);
            }

            var groups = new Dictionary<string, (uint Parent, uint Kids)>(StringComparer.Ordinal);
            for (int i = 0; i < request.Fields.Length; i++)
            {
                var f = request.Fields[i];
                var (page, annots) = PageOf(f.Page);
                var (l, b, r, t) = rects[i];
                double w = Math.Max(1, r - l), h = Math.Max(1, t - b);
                uint widget = Dict();
                Set(widget, "/Type", Name("/Annot"));
                Set(widget, "/Subtype", Name("/Widget"));
                Set(widget, "/Rect", Array(l, b, r, t));
                Set(widget, "/F", Int(4)); // imprimible
                Set(widget, "/P", page);
                uint flags = f.Required ? 2u : 0u;
                switch (f.Kind)
                {
                    case FormFieldKind.Text:
                    {
                        Set(widget, "/FT", Name("/Tx"));
                        Set(widget, "/T", Str(FieldName(f.Name)));
                        Set(widget, "/DA", Str("/Helv 0 Tf 0 g"));
                        if (h > 40) flags |= 1u << 12; // varias líneas en recuadros altos
                        if (flags != 0) Set(widget, "/Ff", Int(flags));
                        uint ap = Dict();
                        Set(ap, "/N", Appearance(w, h, "/Tx BMC EMC", null, ""));
                        Set(widget, "/AP", ap);
                        uint wref = Indirect(widget);
                        QpdfNative.qpdf_oh_append_item(q, annots, wref);
                        QpdfNative.qpdf_oh_append_item(q, fields, wref);
                        break;
                    }
                    case FormFieldKind.CheckBox:
                    {
                        Set(widget, "/FT", Name("/Btn"));
                        Set(widget, "/T", Str(FieldName(f.Name)));
                        if (flags != 0) Set(widget, "/Ff", Int(flags));
                        Set(widget, "/V", Name("/Off"));
                        Set(widget, "/AS", Name("/Off"));
                        Set(widget, "/DA", Str("/ZaDb 0 Tf 0 g"));
                        uint mk = Dict();
                        Set(mk, "/CA", Str("4"));
                        Set(widget, "/MK", mk);
                        double size = Math.Min(w, h) * 0.8;
                        string check = $"q BT 0 g /ZaDb {N(size)} Tf {N((w - size * 0.85) / 2)} {N((h - size * 0.7) / 2)} Td (4) Tj ET Q";
                        uint states = Dict();
                        Set(states, "/Yes", Appearance(w, h, check, zadb, "/ZaDb"));
                        Set(states, "/Off", Appearance(w, h, "", null, ""));
                        uint ap = Dict();
                        Set(ap, "/N", states);
                        Set(widget, "/AP", ap);
                        uint wref = Indirect(widget);
                        QpdfNative.qpdf_oh_append_item(q, annots, wref);
                        QpdfNative.qpdf_oh_append_item(q, fields, wref);
                        break;
                    }
                    default:
                    {
                        string groupName = FieldName(f.Group.Length > 0 ? f.Group : f.Name);
                        if (!groups.TryGetValue(groupName, out var group))
                        {
                            uint parent = Dict();
                            Set(parent, "/FT", Name("/Btn"));
                            Set(parent, "/T", Str(groupName));
                            Set(parent, "/Ff", Int((1 << 15) | (1 << 14) | flags)); // opción, sin poder desmarcar todas
                            Set(parent, "/V", Name("/Off"));
                            uint kids = QpdfNative.qpdf_oh_new_array(q);
                            Set(parent, "/Kids", kids);
                            uint pref = Indirect(parent);
                            QpdfNative.qpdf_oh_append_item(q, fields, pref);
                            group = (pref, kids);
                            groups[groupName] = group;
                        }
                        string export = ExportName(f.Option.Length > 0 ? f.Option : f.Name, i);
                        Set(widget, "/Parent", group.Parent);
                        Set(widget, "/AS", Name("/Off"));
                        Set(widget, "/DA", Str("/ZaDb 0 Tf 0 g"));
                        uint mk = Dict();
                        Set(mk, "/CA", Str("l"));
                        Set(widget, "/MK", mk);
                        // Punto relleno dentro del círculo (curvas de Bézier).
                        double cx = w / 2, cy = h / 2, rr = Math.Min(w, h) * 0.28, k = rr * 0.5523;
                        string dot = $"q 0 g {N(cx + rr)} {N(cy)} m {N(cx + rr)} {N(cy + k)} {N(cx + k)} {N(cy + rr)} {N(cx)} {N(cy + rr)} c " +
                                     $"{N(cx - k)} {N(cy + rr)} {N(cx - rr)} {N(cy + k)} {N(cx - rr)} {N(cy)} c " +
                                     $"{N(cx - rr)} {N(cy - k)} {N(cx - k)} {N(cy - rr)} {N(cx)} {N(cy - rr)} c " +
                                     $"{N(cx + k)} {N(cy - rr)} {N(cx + rr)} {N(cy - k)} {N(cx + rr)} {N(cy)} c f Q";
                        uint states = Dict();
                        Set(states, export, Appearance(w, h, dot, null, ""));
                        Set(states, "/Off", Appearance(w, h, "", null, ""));
                        uint ap = Dict();
                        Set(ap, "/N", states);
                        Set(widget, "/AP", ap);
                        uint wref = Indirect(widget);
                        QpdfNative.qpdf_oh_append_item(q, annots, wref);
                        QpdfNative.qpdf_oh_append_item(q, group.Kids, wref);
                        break;
                    }
                }
            }
            if (QpdfNative.qpdf_has_error(q) != 0) Check(q, QpdfNative.QPDF_ERRORS, "crear los campos");
        }

        /// <summary>En un nombre de campo el punto separa niveles: se reemplaza.</summary>
        private static string FieldName(string name)
        {
            string s = name.Replace('.', ' ').Trim();
            return s.Length == 0 ? "Campo" : s;
        }
    }
}
