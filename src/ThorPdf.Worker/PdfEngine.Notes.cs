using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Notas: leer su autor, fechas, estado y respuestas; cambiar su texto conservando todo lo demás; y eliminarlas de forma que
/// Ctrl+Z las devuelva idénticas, también las de otros lectores.
/// </summary>
internal sealed partial class PdfEngine
{
    /// <summary>Solo lectura o bloqueada: su autor no permite moverla ni eliminarla.</summary>
    private const int LockedFlags = 64 | 128;

    /// <summary>Solo lectura o contenido bloqueado: su autor no permite cambiar el texto.</summary>
    private const int TextLockedFlags = 64 | 512;

    private const string LockedMessage = "Su autor bloqueó este comentario: se puede leer, pero no cambiar.";
    private const string ListChangedMessage = "La lista de comentarios cambió; actualícela e inténtelo de nuevo.";

    /// <summary>El texto que tenía una nota antes de cambiarlo. Nulo: no tenía esa clave.</summary>
    private sealed record OldText(int Index, string Contents, string? Rich, string? Modified);

    /// <summary>El color que tenía una nota antes de cambiarlo (-1: ninguno).</summary>
    private sealed record OldColor(int Index, int Rgb, string? Modified);

    /// <summary>
    /// Comentarios eliminados que todavía se pueden recuperar. PDFium no sabe volver a poner uno que se quitó, así que mientras
    /// tanto quedan ocultos y fuera de las listas; antes de guardar o copiar el documento se quitan de verdad.
    /// </summary>
    private readonly Dictionary<int, HashSet<int>> _deleted = [];

    /// <summary>Hubo comentarios nuevos o cambiados desde que se abrió (una certificación puede no permitirlos).</summary>
    private bool _commented;

    private long _listedChars;

    private bool IsDeleted(int page, int index) => _deleted.TryGetValue(page, out var set) && set.Contains(index);

    /// <returns>Las marcas que tenía, para recuperarlo.</returns>
    private int MarkDeleted(int page, int index, IntPtr annot)
    {
        int flags = FPDFAnnot_GetFlags(annot);
        if (FPDFAnnot_SetFlags(annot, flags | FPDF_ANNOT_FLAG_HIDDEN) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo borrar el comentario.");
        if (!_deleted.TryGetValue(page, out var set)) _deleted[page] = set = [];
        set.Add(index);
        return flags;
    }

    private void Restore(IntPtr page, int pageIndex, int index, int flags)
    {
        if (_deleted.TryGetValue(pageIndex, out var set) && set.Remove(index) && set.Count == 0) _deleted.Remove(pageIndex);
        IntPtr annot = FPDFPage_GetAnnot(page, index);
        if (annot == IntPtr.Zero) return;
        FPDFAnnot_SetFlags(annot, flags);
        FPDFPage_CloseAnnot(annot);
    }

    /// <summary>
    /// Quita de verdad los comentarios eliminados. Cambia la numeración, así que el historial de deshacer se vacía. Se llama
    /// siempre antes de generar un archivo: lo eliminado no puede quedar dentro, ni siquiera oculto.
    /// </summary>
    /// <returns>Cuántos quitó.</returns>
    public int PurgeAnnotations()
    {
        RequireDocument();
        if (_deleted.Count == 0) return 0;
        int total = 0;
        foreach (var (pageIndex, set) in _deleted)
        {
            IntPtr page = FPDF_LoadPage(_document, pageIndex);
            if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {pageIndex + 1}.");
            try
            {
                foreach (int index in set.OrderDescending())
                {
                    IntPtr annot = FPDFPage_GetAnnot(page, index);
                    if (annot != IntPtr.Zero) FPDFPage_CloseAnnot(annot);
                    Forget(page, index);
                    if (FPDFPage_RemoveAnnot(page, index) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo borrar el comentario.");
                    total++;
                }
            }
            finally
            {
                FPDF_ClosePage(page);
            }
        }
        _deleted.Clear();
        _annotUndo.Clear();
        return total;
    }

    /// <summary>PDFium puede escribir el objeto aunque ya no esté en la página: que no lleve el texto.</summary>
    private void Forget(IntPtr page, int index)
    {
        IntPtr annot = FPDFPage_GetAnnot(page, index);
        if (annot == IntPtr.Zero) return;
        foreach (string key in (string[])["Contents", "RC", "T", "Subj"])
        {
            if (FPDFAnnot_HasKey(annot, key) != 0) FPDFAnnot_SetStringValue(annot, key, "");
        }
        if (int.TryParse(ReadText(annot, ReplyLinks.ChildKey, 16, out _), out int reply)) _forgottenReplies.Add(reply);
        FPDFPage_CloseAnnot(annot);
    }

    private void ForgetNotes()
    {
        _touched.Clear();
        _forgottenReplies.Clear();
        _deleted.Clear();
        _commented = false;
        _annotUndo.Clear(); // el historial de deshacer pertenece al documento que se cierra
    }

    // ---------------------------------------------------------------- Leer

    /// <summary>Completa los datos del comentario: texto, autor, fechas, estado y a cuál responde.</summary>
    private AnnotationInfo Describe(IntPtr page, IntPtr annot, AnnotationInfo info)
    {
        string contents = ReadText(annot, "Contents", Limits.MaxNoteChars, out bool cut);
        if (_listedChars > Limits.MaxListedNoteChars && contents.Length > 600)
        {
            contents = contents[..600];
            cut = true;
        }
        _listedChars += contents.Length;
        string relation = ReadText(annot, "RT", 32, out _);
        if (info.Subtype == FPDF_ANNOT_FREETEXT)
        {
            var (size, foreign) = DescribeBox(annot);
            info = info with { FontSize = size, ForeignDrawing = foreign };
        }
        return info with
        {
            Contents = WholeCharacters(contents),
            Author = WholeCharacters(ReadText(annot, "T", Limits.MaxAuthorChars, out _)),
            Modified = ReadText(annot, "M", 64, out _),
            Created = ReadText(annot, "CreationDate", 64, out _),
            State = ReadText(annot, "State", 64, out _),
            StateModel = ReadText(annot, "StateModel", 64, out _),
            ReplyTo = ParentOf(page, annot),
            Grouped = relation == "Group",
            Flags = FPDFAnnot_GetFlags(annot),
            HasFormat = HasFormat(ReadText(annot, "RC", Limits.MaxNoteChars, out _)),
            Incomplete = cut,
        };
    }

    // Así empieza el dibujo que PDFium le hace a una nota que no trae el suyo: siempre amarillo, tenga el color que tenga.
    private const string PdfiumNote = "/GS gs 1 1 0 rg\n0 0 0 RG\n1 w\n";

    /// <summary>
    /// El color del comentario (-1: ninguno). PDFium solo lo dice mientras no tiene dibujo, y al mostrar la página le hace uno: por
    /// eso el color desaparecía del panel. En una nota se quita ese dibujo (lo rehace al volver a mostrarla); en los demás, el
    /// color se lee del dibujo mismo.
    /// </summary>
    private static int ReadColor(IntPtr annot, int subtype)
    {
        if (FPDFAnnot_HasKey(annot, "C") == 0 && subtype != FPDF_ANNOT_FREETEXT) return -1;
        if (TryColor(annot, out int own)) return own;
        uint bytes = FPDFAnnot_GetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL, IntPtr.Zero, 0);
        if (bytes <= 2 || bytes > (subtype == FPDF_ANNOT_FREETEXT ? 32 : 1) * 1024 * 1024) return -1; // las letras de un cuadro largo pasan de 1 MB
        string drawing = ReadUtf16((buf, len) => FPDFAnnot_GetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL, buf, len), 16 * 1024 * 1024);
        if (subtype == FPDF_ANNOT_TEXT && drawing.StartsWith(PdfiumNote, StringComparison.Ordinal))
        {
            FPDFAnnot_SetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL, null);
            if (!TryColor(annot, out own)) return -1;
            DrawNote(annot, own);
            return own;
        }
        try
        {
            foreach (Match m in DrawingColors().Matches(drawing))
            {
                var c = m.Groups.Values.Skip(1).Take(3).Select(g => (int)Math.Round(Math.Clamp(double.Parse(g.Value, System.Globalization.CultureInfo.InvariantCulture), 0, 1) * 255)).ToArray();
                bool gray = c[0] == c[1] && c[1] == c[2];
                if (gray && subtype != FPDF_ANNOT_FREETEXT) continue; // negro, blanco y grises: bordes y sombras (en un cuadro de texto, la letra)
                return (c[0] << 16) | (c[1] << 8) | c[2];
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // Un dibujo enorme: sin color antes que esperar.
        }
        return -1;
    }

    private static bool TryColor(IntPtr annot, out int rgb)
    {
        bool ok = FPDFAnnot_GetColor(annot, FPDFANNOT_COLORTYPE_Color, out uint r, out uint g, out uint b, out _) != 0;
        rgb = ok ? (int)(((r & 0xFF) << 16) | ((g & 0xFF) << 8) | (b & 0xFF)) : -1;
        return ok;
    }

    /// <summary>Antes de mostrar la página: las notas que no traen su dibujo llevan el ícono de su color, no el amarillo de PDFium.</summary>
    private static void DrawNotes(IntPtr page)
    {
        int count = FPDFPage_GetAnnotCount(page);
        for (int i = 0; i < count; i++)
        {
            IntPtr annot = FPDFPage_GetAnnot(page, i);
            if (annot == IntPtr.Zero) continue;
            // Sin dibujo, o con el amarillo de PDFium (también el que quedó guardado con versiones anteriores).
            if (FPDFAnnot_GetSubtype(annot) == FPDF_ANNOT_TEXT && FPDFAnnot_HasKey(annot, "C") != 0)
            {
                if (TryColor(annot, out int rgb)) DrawNote(annot, rgb);
                else _ = ReadColor(annot, FPDF_ANNOT_TEXT);
            }
            FPDFPage_CloseAnnot(annot);
        }
    }

    [GeneratedRegex(@"(?<![\w.])(\d*\.?\d+)\s+(\d*\.?\d+)\s+(\d*\.?\d+)\s+(?:rg|RG)\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex DrawingColors();

    /// <summary>
    /// El ícono de una nota, con la misma forma que el de PDFium y del color dado. El dibujo parte del origen y no del lugar de la nota en
    /// la página: así también lo muestran MuPDF y los lectores que lo usan (SumatraPDF) cuando la página está girada.
    /// </summary>
    private static void DrawNote(IntPtr annot, int rgb)
    {
        if (FPDFAnnot_GetRect(annot, out var rect) == 0) return;
        float width = Math.Abs(rect.Right - rect.Left), top = Math.Abs(rect.Top - rect.Bottom);
        double size = Math.Min(width, top);
        if (!float.IsFinite(width) || !float.IsFinite(top) || !(size > 1)) return;
        double scale = Math.Min(1, size / NoteSize);
        static string N(double value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        string P(double x, double y) => N(x * scale) + " " + N(top - y * scale);
        var origin = new FS_RECTF { Left = 0, Bottom = 0, Right = width, Top = top };
        FPDFAnnot_SetRect(annot, ref origin); // PDFium toma de aquí el marco del dibujo
        FPDFAnnot_SetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL,
            $"{N(((rgb >> 16) & 0xFF) / 255.0)} {N(((rgb >> 8) & 0xFF) / 255.0)} {N((rgb & 0xFF) / 255.0)} rg\n0 0 0 RG\n1 w\n" +
            $"{P(0.5, 0.5)} m {P(19.5, 0.5)} l {P(19.5, 15.5)} l {P(8.5, 15.5)} l {P(6.5, 19.5)} l {P(4.5, 15.5)} l {P(0.5, 15.5)} l h B\n" +
            $"{P(2.5, 4.25)} m {P(17.5, 4.25)} l {P(2.5, 8)} m {P(17.5, 8)} l {P(2.5, 11.75)} m {P(17.5, 11.75)} l S\n");
        FPDFAnnot_SetRect(annot, ref rect);
    }

    private static int LinkedIndex(IntPtr page, IntPtr annot, string key)
    {
        IntPtr linked = FPDFAnnot_GetLinkedAnnot(annot, key);
        if (linked == IntPtr.Zero) return -1;
        int index = FPDFPage_GetAnnotIndex(page, linked);
        FPDFPage_CloseAnnot(linked);
        return Math.Max(-1, index);
    }

    /// <summary>Un texto del comentario; si pasa de <paramref name="max"/>, solo su principio.</summary>
    private static string ReadText(IntPtr annot, string key, int max, out bool cut)
    {
        cut = false;
        uint bytes = FPDFAnnot_GetStringValue(annot, key, IntPtr.Zero, 0);
        if (bytes <= 2) return "";
        if (bytes > 64 * 1024 * 1024)
        {
            cut = true;
            return "";
        }
        IntPtr buffer = Marshal.AllocHGlobal((int)bytes);
        try
        {
            // PDFium no escribe nada si el búfer es menor que lo necesario: se lee entero y se corta aquí.
            uint written = FPDFAnnot_GetStringValue(annot, key, buffer, bytes);
            int chars = (int)Math.Min(written, bytes) / 2 - 1;
            if (chars <= 0) return "";
            cut = chars > max;
            return Marshal.PtrToStringUni(buffer, Math.Min(chars, max));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Sin medios caracteres (un emoji cortado, un PDF dañado): el protocolo no los admite.</summary>
    private static string WholeCharacters(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsSurrogate(text[i])) continue;
            if (i + 1 < text.Length && char.IsSurrogatePair(text[i], text[i + 1])) { i++; continue; }
            var clean = new StringBuilder(text.Length);
            foreach (var rune in text.EnumerateRunes()) clean.Append(rune); // los sueltos quedan como «�»
            return clean.ToString();
        }
        return text;
    }

    [GeneratedRegex(@"<\s*(b|i|u|s|strong|em|sub|sup|strike)\b|font-weight\s*:\s*(bold|[6-9]00)|font-style\s*:\s*italic|text-decoration\s*:\s*(?!none)\w|vertical-align\s*:\s*[^;""']*[1-9]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex FormatMarks();

    [GeneratedRegex(@"[;""'\s]color\s*:\s*(#[0-9a-f]{3,8}|\w+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex Colors();

    /// <summary>
    /// El texto enriquecido (RC) tiene formato que se nota. Otros lectores lo escriben siempre, también para texto simple, con la
    /// fuente y el color negro: eso no cuenta.
    /// </summary>
    internal static bool HasFormat(string rich)
    {
        if (rich.Length == 0) return false;
        try
        {
            return FormatMarks().IsMatch(rich) || Colors().Matches(rich).Any(m => m.Groups[1].Value.ToLowerInvariant() is not ("#000000" or "#000" or "black"));
        }
        catch (RegexMatchTimeoutException)
        {
            return true; // ante la duda, se avisa
        }
    }

    /// <summary>El mismo texto como texto enriquecido sin formato: los lectores que prefieren RC no pueden seguir mostrando el anterior.</summary>
    internal static string PlainRich(string text)
    {
        var body = new StringBuilder("<?xml version=\"1.0\"?><body xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:xfa=\"http://www.xfa.org/schema/xfa-data/1.0/\" " +
                                     "xfa:APIVersion=\"Acrobat:11.0.0\" xfa:spec=\"2.0.2\">");
        foreach (string line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            string valid = string.Concat(line.Where(c => c == '\t' || c >= ' ' && c is not ('\uFFFE' or '\uFFFF')));
            body.Append("<p dir=\"ltr\">").Append(SecurityElement.Escape(valid)).Append("</p>");
        }
        return body.Append("</body>").ToString();
    }

    // ---------------------------------------------------------------- Cambiar

    /// <summary>
    /// Comentarios cuyo texto se puede cambiar aquí: los que llevan un texto aparte. En un cuadro de texto o un sello, el texto
    /// es su dibujo.
    /// </summary>
    private static bool HasOwnText(int subtype) => subtype is 1 or (>= 4 and <= 12) or 14 or 15;

    /// <summary>El comentario que se pide cambiar. Comprueba que sigue siendo el mismo que vio el usuario.</summary>
    private IntPtr OpenAnnotation(IntPtr page, int pageIndex, int index, int subtype, uint check)
    {
        IntPtr annot = IsDeleted(pageIndex, index) ? IntPtr.Zero : FPDFPage_GetAnnot(page, index);
        if (annot == IntPtr.Zero) throw new EngineException(WorkerErrorCode.InvalidRequest, "El comentario ya no existe; actualice la lista.");
        if (FPDFAnnot_GetSubtype(annot) != subtype || !IsUserComment(subtype) ||
            (check != 0 && AnnotationInfo.TextCheck(WholeCharacters(ReadText(annot, "Contents", Limits.MaxNoteChars, out _))) != check))
        {
            FPDFPage_CloseAnnot(annot);
            throw new EngineException(WorkerErrorCode.InvalidRequest, ListChangedMessage);
        }
        return annot;
    }

    /// <summary>Cambia solo el texto (y la fecha de modificación): autor, color, lugar y lo que haya puesto otro lector quedan igual.</summary>
    public void EditAnnotation(EditAnnotationRequest request)
    {
        IntPtr page = LoadPageForAnnotation(request.PageIndex);
        try
        {
            IntPtr annot = OpenAnnotation(page, request.PageIndex, request.Index, request.Subtype, request.Check);
            try
            {
                if (!HasOwnText(request.Subtype)) throw new EngineException(WorkerErrorCode.InvalidRequest, "El texto de este comentario no se puede cambiar aquí.");
                if ((FPDFAnnot_GetFlags(annot) & TextLockedFlags) != 0) throw new EngineException(WorkerErrorCode.InvalidRequest, LockedMessage);
                string contents = ReadText(annot, "Contents", int.MaxValue, out bool cut);
                if (cut || contents.Length > Limits.MaxNoteChars)
                {
                    throw new EngineException(WorkerErrorCode.InvalidRequest, "Esta nota es demasiado larga para cambiarla aquí sin perder una parte.");
                }
                var old = new OldText(request.Index, contents, Existing(annot, "RC"), Existing(annot, "M"));
                if (FPDFAnnot_SetStringValue(annot, "Contents", request.Text) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo cambiar la nota.");
                if (old.Rich is not null) FPDFAnnot_SetStringValue(annot, "RC", PlainRich(request.Text));
                if (request.When.Length > 0) FPDFAnnot_SetStringValue(annot, "M", request.When);
                PushUndo(new UndoEntry(request.PageIndex, 0, [], Text: old));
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

    /// <summary>
    /// Cambia el color de una nota: su ícono, y el dato que leen los demás programas. Autor, texto, fechas de creación, respuestas y estados
    /// quedan iguales. Si el ícono lo dibujó otro programa a su manera no se toca: PDFium no podría devolverlo igual al deshacer.
    /// </summary>
    public void RecolorAnnotation(RecolorAnnotationRequest request)
    {
        IntPtr page = LoadPageForAnnotation(request.PageIndex);
        try
        {
            IntPtr annot = OpenAnnotation(page, request.PageIndex, request.Index, request.Subtype, request.Check);
            try
            {
                if (request.Subtype != FPDF_ANNOT_TEXT) throw new EngineException(WorkerErrorCode.InvalidRequest, "El color de este comentario no se puede cambiar aquí.");
                if ((FPDFAnnot_GetFlags(annot) & TextLockedFlags) != 0) throw new EngineException(WorkerErrorCode.InvalidRequest, LockedMessage);
                if (!HasPlainIcon(annot)) throw new EngineException(WorkerErrorCode.InvalidRequest, ForeignIconMessage);
                var old = new OldColor(request.Index, ReadColor(annot, FPDF_ANNOT_TEXT), Existing(annot, "M"));
                SetNoteColor(annot, (int)request.Rgb);
                if (request.When.Length > 0) FPDFAnnot_SetStringValue(annot, "M", request.When);
                PushUndo(new UndoEntry(request.PageIndex, 0, [], Color: old));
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

    private const string ForeignIconMessage = "El ícono de esta nota lo dibujó otro programa: su color no se puede cambiar sin alterarlo.";

    /// <summary>Sin dibujo propio, o con el que ponen PDFium y THOR: ese se puede rehacer igual.</summary>
    private static bool HasPlainIcon(IntPtr annot)
    {
        uint bytes = FPDFAnnot_GetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL, IntPtr.Zero, 0);
        if (bytes <= 2) return true;
        if (bytes > 8192) return false;
        string drawing = ReadUtf16((buf, len) => FPDFAnnot_GetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL, buf, len));
        return drawing.StartsWith(PdfiumNote, StringComparison.Ordinal) || PlainIcon().IsMatch(drawing);
    }

    [GeneratedRegex(@"\A[\d.]+ [\d.]+ [\d.]+ rg\n0 0 0 RG\n1 w\n[-\d. mlhB\n]+S\n\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex PlainIcon();

    /// <summary>PDFium solo deja cambiar el color mientras la nota no tiene dibujo: se quita, se cambia y se dibuja otra vez.</summary>
    private static void SetNoteColor(IntPtr annot, int rgb)
    {
        FPDFAnnot_SetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL, null);
        if (FPDFAnnot_SetColor(annot, FPDFANNOT_COLORTYPE_Color, (uint)(rgb >> 16) & 0xFF, (uint)(rgb >> 8) & 0xFF, (uint)rgb & 0xFF, 255) == 0)
        {
            throw new EngineException(WorkerErrorCode.PageError, "No se pudo cambiar el color de la nota.");
        }
        DrawNote(annot, rgb);
    }

    private static void RestoreColor(IntPtr page, OldColor old)
    {
        IntPtr annot = FPDFPage_GetAnnot(page, old.Index);
        if (annot == IntPtr.Zero) return;
        try
        {
            SetNoteColor(annot, old.Rgb < 0 ? 0xFFFF00 : old.Rgb); // sin color propio, PDFium y los demás lectores la muestran amarilla
            if (old.Modified is not null) FPDFAnnot_SetStringValue(annot, "M", old.Modified);
        }
        finally
        {
            FPDFPage_CloseAnnot(annot);
        }
    }

    private static string? Existing(IntPtr annot, string key) => FPDFAnnot_HasKey(annot, key) == 0 ? null : ReadText(annot, key, int.MaxValue, out _);

    private static void RestoreText(IntPtr page, OldText old)
    {
        IntPtr annot = FPDFPage_GetAnnot(page, old.Index);
        if (annot == IntPtr.Zero) return;
        try
        {
            FPDFAnnot_SetStringValue(annot, "Contents", old.Contents);
            if (old.Rich is not null) FPDFAnnot_SetStringValue(annot, "RC", old.Rich);
            if (old.Modified is not null) FPDFAnnot_SetStringValue(annot, "M", old.Modified);
        }
        finally
        {
            FPDFPage_CloseAnnot(annot);
        }
    }

    /// <summary>
    /// Elimina un comentario con todo lo que depende de él: sus respuestas y estados, y su ventana emergente. Se deshace como una
    /// sola operación.
    /// </summary>
    public void DeleteAnnotation(DeleteAnnotationRequest request)
    {
        IntPtr page = LoadPageForAnnotation(request.PageIndex);
        try
        {
            IntPtr target = OpenAnnotation(page, request.PageIndex, request.Index, request.Subtype, request.Check);
            int flags = FPDFAnnot_GetFlags(target);
            FPDFPage_CloseAnnot(target);
            if ((flags & LockedFlags) != 0) throw new EngineException(WorkerErrorCode.InvalidRequest, LockedMessage);

            _linkedIds = null;
            int count = FPDFPage_GetAnnotCount(page);
            var parents = new int[count];
            for (int i = 0; i < count; i++)
            {
                parents[i] = -1;
                IntPtr annot = FPDFPage_GetAnnot(page, i);
                if (annot == IntPtr.Zero) continue;
                parents[i] = LinkedIndex(page, annot, FPDFAnnot_GetSubtype(annot) == 16 ? "Parent" : "IRT");
                if (parents[i] < 0) parents[i] = ParentOf(page, annot);
                FPDFPage_CloseAnnot(annot);
            }
            var family = new HashSet<int> { request.Index };
            for (bool grew = true; grew;)
            {
                grew = false;
                for (int i = 0; i < count; i++) grew |= parents[i] >= 0 && family.Contains(parents[i]) && family.Add(i);
            }

            var removed = new List<(int Index, int Flags)>();
            foreach (int index in family.Order())
            {
                if (IsDeleted(request.PageIndex, index)) continue;
                IntPtr annot = FPDFPage_GetAnnot(page, index);
                if (annot == IntPtr.Zero) continue;
                try
                {
                    removed.Add((index, MarkDeleted(request.PageIndex, index, annot)));
                }
                finally
                {
                    FPDFPage_CloseAnnot(annot);
                }
            }
            PushUndo(request.PageIndex, 0, removed);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }
}
