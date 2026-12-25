using System.Runtime.InteropServices;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using ThorPdf.Core.Reading;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>Error de PDFium traducido a un código del protocolo.</summary>
internal sealed class EngineException(WorkerErrorCode code, string message) : Exception(message)
{
    public WorkerErrorCode Code { get; } = code;
}

/// <summary>
/// Envoltura de un documento PDFium. Un trabajador atiende un único documento;
/// PDFium no es seguro para hilos, así que todo se llama desde un solo hilo.
/// </summary>
internal sealed partial class PdfEngine : IDisposable
{
    private IntPtr _buffer;
    private nuint _bufferLength;
    private IntPtr _document;
    private int _pageCount;

    /// <summary>Hizo falta una contraseña para abrirlo (la contraseña no se conserva).</summary>
    private bool _openedWithPassword;

    public PdfEngine() => FPDF_InitLibrary();

    public DocumentInfo Open(OpenDocumentRequest request)
    {
        CloseDocument();

        // PDFium exige que el búfer siga vivo mientras el documento esté abierto.
        (_buffer, _document) = Load(request);
        _bufferLength = (nuint)request.Data.Length;
        _openedWithPassword = request.Password is not null;
        return AfterOpen();
    }

    private DocumentInfo AfterOpen()
    {
        _ownerUnlocked = false;

        int count = FPDF_GetPageCount(_document);
        if (count <= 0 || count > Limits.MaxPages)
        {
            CloseDocument();
            throw new EngineException(WorkerErrorCode.FileCorrupt, $"Número de páginas no admitido: {count}.");
        }
        _pageCount = count;
        InitForms();
        return CurrentInfo();
    }

    private DocumentInfo CurrentInfo()
    {
        int count = _pageCount;
        int formType = FPDF_GetFormType(_document);
        var form = formType switch { 0 => FormKind.None, 1 => FormKind.AcroForm, _ => FormKind.Xfa };
        return new DocumentInfo(count, PageSizes(_document, count), AssemblyAllowed(_document), AnnotationsAllowed(_document),
            FormsAllowed(_document), form, IsEncrypted, HasSignature());
    }

    private static PageSize[] PageSizes(IntPtr document, int count)
    {
        var pages = new PageSize[count];
        for (int i = 0; i < count; i++)
        {
            if (FPDF_GetPageSizeByIndex(document, i, out double w, out double h) == 0 ||
                !double.IsFinite(w) || !double.IsFinite(h) || w <= 0 || h <= 0)
            {
                // Página con tamaño ilegible: se usa A4 para no bloquear el resto del documento.
                w = 595; h = 842;
            }
            pages[i] = new PageSize(
                (float)Math.Min(w, Limits.MaxPageSizePoints),
                (float)Math.Min(h, Limits.MaxPageSizePoints));
        }
        return pages;
    }

    /// <summary>
    /// Dibuja la página directamente en la carga del mensaje de respuesta (cabecera + píxeles BGRx),
    /// sin búferes intermedios: en pantallas 4K una página puede ocupar decenas de MB.
    /// </summary>
    public byte[] RenderToPayload(RenderPageRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        return Render(_document, request, _form, request.Comments == CommentView.AsInFile ? null : this);
    }

    private static byte[]? s_spare;

    /// <summary>
    /// La página ya se envió: su búfer se guarda para la próxima del mismo tamaño (al leer, casi todas lo son), en vez de
    /// dejar decenas de MB por recoger en cada dibujo. Se guarda uno solo.
    /// </summary>
    public static void Recycle(byte[] payload)
    {
        if (payload.Length >= 1 << 20) s_spare = payload;
    }

    /// <summary>Miniatura de una página de un documento cargado para combinar.</summary>
    public byte[] RenderSourcePage(SourceRenderRequest request)
    {
        RequireDocument();
        if (request.Source > _sources.Count)
        {
            throw new EngineException(WorkerErrorCode.InvalidRequest, "Documento de origen no cargado.");
        }
        var (_, document, count) = _sources[request.Source - 1];
        if (request.Page.PageIndex >= count)
        {
            throw new EngineException(WorkerErrorCode.InvalidRequest, "Página fuera de rango.");
        }
        return Render(document, request.Page);
    }

    /// <summary>
    /// Dibuja una página. Con <paramref name="form"/> los campos de formulario se dibujan con el motor de formularios
    /// (muestra los valores actuales); sin él, con su apariencia guardada.
    /// </summary>
    private static unsafe byte[] Render(IntPtr document, RenderPageRequest request, IntPtr form = default, PdfEngine? viewer = null)
    {
        // Con 90/270 grados el resultado tiene ancho y alto intercambiados.
        bool swapped = request.Rotation % 2 == 1;
        int width = swapped ? request.PixelHeight : request.PixelWidth;
        int height = swapped ? request.PixelWidth : request.PixelHeight;

        IntPtr page = FPDF_LoadPage(document, request.PageIndex);
        if (page == IntPtr.Zero)
        {
            throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        }

        IntPtr bitmap = IntPtr.Zero;
        DrawNotes(page); // antes que nada: PDFium les pone su dibujo amarillo al preparar el formulario
        var threads = viewer?.HideReplies(page, request);
        if (form != IntPtr.Zero) FORM_OnAfterLoadPage(page, form);
        try
        {
            byte[] payload = MessageCodec.AllocatePageBitmap(width, height, Interlocked.Exchange(ref s_spare, null));
            fixed (byte* p = payload)
            {
                bitmap = FPDFBitmap_CreateEx(width, height, FPDFBitmap_BGRx, (IntPtr)(p + MessageCodec.PageBitmapHeaderSize), width * 4);
                if (bitmap == IntPtr.Zero)
                {
                    throw new EngineException(WorkerErrorCode.OutOfMemory, "Memoria insuficiente para renderizar la página.");
                }
                FPDFBitmap_FillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);
                FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, request.Rotation, FPDF_ANNOT);
                if (form != IntPtr.Zero)
                {
                    uint* pixels = (uint*)(p + MessageCodec.PageBitmapHeaderSize);
                    var overlay = CommentsOverFields(page, width, height, request.Rotation, pixels);
                    FPDF_FFLDraw(form, bitmap, page, 0, 0, width, height, request.Rotation, FPDF_ANNOT);
                    overlay?.Restore(pixels, width);
                }
                FPDFBitmap_Destroy(bitmap); // no libera el búfer externo
                bitmap = IntPtr.Zero;
                if (request.Mode != ReadingMode.Original)
                {
                    ApplyReadingMode(page, (uint*)(p + MessageCodec.PageBitmapHeaderSize), width, height, request.Rotation, request.Mode);
                }
                if (threads is not null) DrawResolved(page, threads.Resolved, (uint*)(p + MessageCodec.PageBitmapHeaderSize), width, height, request.Rotation);
            }
            return payload;
        }
        finally
        {
            if (bitmap != IntPtr.Zero) FPDFBitmap_Destroy(bitmap);
            if (threads is not null) ShowAgain(page, threads.Hidden);
            if (form != IntPtr.Zero) FORM_OnBeforeClosePage(page, form);
            FPDF_ClosePage(page);
        }
    }

    /// <summary>
    /// Comentarios (texto, sellos, dibujos…) que caen encima de campos de formulario. El motor de formularios dibuja
    /// los campos al final, tapándolos; se guardan aquí los píxeles de esos comentarios para volver a ponerlos encima.
    /// </summary>
    private sealed unsafe class CommentOverlay(int left, int top, int width, int height, uint[] withComments, uint[] withoutComments, List<(int L, int T, int R, int B)> rects)
    {
        public void Restore(uint* pixels, int stride)
        {
            foreach (var (l, t, r, b) in rects)
            {
                for (int y = t; y < b; y++)
                {
                    int row = (y - top) * width;
                    for (int x = l; x < r; x++)
                    {
                        int i = row + (x - left);
                        // Solo donde el comentario cambió algo respecto a la página sin comentarios (sus letras o trazos).
                        if (withComments[i] != withoutComments[i]) pixels[(long)y * stride + x] = withComments[i];
                    }
                }
            }
        }
    }

    private static unsafe CommentOverlay? CommentsOverFields(IntPtr page, int width, int height, int rotation, uint* pixels)
    {
        int count = Math.Min(FPDFPage_GetAnnotCount(page), Limits.MaxListedAnnotations);
        if (count <= 1) return null;
        var fields = new List<FS_RECTF>();
        var comments = new List<FS_RECTF>();
        for (int i = 0; i < count; i++)
        {
            IntPtr annot = FPDFPage_GetAnnot(page, i);
            if (annot == IntPtr.Zero) continue;
            try
            {
                int subtype = FPDFAnnot_GetSubtype(annot);
                if (subtype is 2 or 16 || FPDFAnnot_GetRect(annot, out var rect) == 0) continue; // enlaces y ventanas emergentes
                (subtype == FPDF_ANNOT_WIDGET ? fields : comments).Add(rect);
            }
            finally
            {
                FPDFPage_CloseAnnot(annot);
            }
        }
        static bool Overlaps(FS_RECTF a, FS_RECTF b) =>
            Math.Min(a.Left, a.Right) < Math.Max(b.Left, b.Right) && Math.Max(a.Left, a.Right) > Math.Min(b.Left, b.Right) &&
            Math.Min(a.Bottom, a.Top) < Math.Max(b.Bottom, b.Top) && Math.Max(a.Bottom, a.Top) > Math.Min(b.Bottom, b.Top);

        var rects = new List<(int L, int T, int R, int B)>();
        foreach (var c in comments.Where(c => fields.Any(f => Overlaps(c, f))))
        {
            FPDF_PageToDevice(page, 0, 0, width, height, rotation, c.Left, c.Top, out int x1, out int y1);
            FPDF_PageToDevice(page, 0, 0, width, height, rotation, c.Right, c.Bottom, out int x2, out int y2);
            int l = Math.Clamp(Math.Min(x1, x2) - 2, 0, width), r = Math.Clamp(Math.Max(x1, x2) + 2, 0, width);
            int t = Math.Clamp(Math.Min(y1, y2) - 2, 0, height), b = Math.Clamp(Math.Max(y1, y2) + 2, 0, height);
            if (r > l && b > t) rects.Add((l, t, r, b));
        }
        if (rects.Count == 0) return null;

        int left = rects.Min(q => q.L), top = rects.Min(q => q.T);
        int w = rects.Max(q => q.R) - left, h = rects.Max(q => q.B) - top;
        if ((long)w * h > 16L * 1024 * 1024) return null; // zona enorme: se deja como antes
        var with = new uint[w * h];
        for (int y = 0; y < h; y++)
        {
            new ReadOnlySpan<uint>(pixels + (long)(top + y) * width + left, w).CopyTo(with.AsSpan(y * w, w));
        }

        // La misma zona, sin comentarios: se dibuja la página entera desplazada sobre un mapa de bits pequeño.
        var without = new uint[w * h];
        fixed (uint* q = without)
        {
            IntPtr small = FPDFBitmap_CreateEx(w, h, FPDFBitmap_BGRx, (IntPtr)q, w * 4);
            if (small == IntPtr.Zero) return null;
            try
            {
                FPDFBitmap_FillRect(small, 0, 0, w, h, 0xFFFFFFFF);
                FPDF_RenderPageBitmap(small, page, -left, -top, width, height, rotation, 0);
            }
            finally
            {
                FPDFBitmap_Destroy(small);
            }
        }
        return new CommentOverlay(left, top, w, h, with, without, rects);
    }

    public unsafe PageText ExtractText(ExtractTextRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);

        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero)
        {
            throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        }
        IntPtr text = IntPtr.Zero;
        try
        {
            text = FPDFText_LoadPage(page);
            if (text == IntPtr.Zero) return new PageText(string.Empty);

            int count = Math.Min(FPDFText_CountChars(text), Limits.MaxPageTextChars);
            if (count <= 0) return new PageText(string.Empty);

            var buffer = new char[count + 1]; // + terminador nulo
            int written;
            fixed (char* p = buffer)
            {
                written = FPDFText_GetText(text, 0, count, p);
            }
            int length = Math.Clamp(written - 1, 0, count);
            return new PageText(new string(buffer, 0, length));
        }
        finally
        {
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
    }

    /// <summary>Recorre el índice en profundidad, con límites de cantidad y profundidad y detección de ciclos.</summary>
    public DocumentOutline GetOutline()
    {
        RequireDocument();
        var items = new List<OutlineItem>();
        var seen = new HashSet<IntPtr>();
        var stack = new Stack<(IntPtr Bookmark, int Level)>();

        void PushSiblings(IntPtr first, int level)
        {
            // Se apilan en orden inverso para visitar en el orden del documento.
            var siblings = new List<IntPtr>();
            for (IntPtr b = first; b != IntPtr.Zero && siblings.Count < Limits.MaxOutlineItems; b = FPDFBookmark_GetNextSibling(_document, b))
            {
                if (!seen.Add(b)) break; // ciclo
                siblings.Add(b);
            }
            for (int i = siblings.Count - 1; i >= 0; i--) stack.Push((siblings[i], level));
        }

        PushSiblings(FPDFBookmark_GetFirstChild(_document, IntPtr.Zero), 0);
        while (stack.Count > 0 && items.Count < Limits.MaxOutlineItems)
        {
            var (bookmark, level) = stack.Pop();
            string title = ReadUtf16((buf, len) => FPDFBookmark_GetTitle(bookmark, buf, len));
            items.Add(new OutlineItem(level, string.IsNullOrWhiteSpace(title) ? "(sin título)" : title.Trim(), BookmarkPage(bookmark)));
            if (level + 1 < Limits.MaxOutlineDepth)
            {
                PushSiblings(FPDFBookmark_GetFirstChild(_document, bookmark), level + 1);
            }
        }
        return new DocumentOutline(items.ToArray());
    }

    private int BookmarkPage(IntPtr bookmark)
    {
        IntPtr dest = FPDFBookmark_GetDest(_document, bookmark);
        if (dest == IntPtr.Zero)
        {
            // Solo se lee el destino de la acción; nunca se ejecuta.
            IntPtr action = FPDFBookmark_GetAction(bookmark);
            if (action != IntPtr.Zero) dest = FPDFAction_GetDest(_document, action);
        }
        if (dest == IntPtr.Zero) return -1;
        int page = FPDFDest_GetDestPageIndex(_document, dest);
        return page >= 0 && page < _pageCount ? page : -1;
    }

    public DocumentProperties GetProperties()
    {
        RequireDocument();
        var entries = new List<PropertyEntry>();
        (string Tag, string Name)[] tags =
        [
            ("Title", "Título"), ("Author", "Autor"), ("Subject", "Asunto"), ("Keywords", "Palabras clave"),
            ("Creator", "Aplicación de origen"), ("Producer", "Generador PDF"),
            ("CreationDate", "Fecha de creación"), ("ModDate", "Fecha de modificación"),
        ];
        foreach (var (tag, name) in tags)
        {
            string value = ReadUtf16((buf, len) => FPDF_GetMetaText(_document, tag, buf, len));
            entries.Add(new PropertyEntry(name, tag.EndsWith("Date", StringComparison.Ordinal) ? FormatPdfDate(value) : value));
        }

        entries.Add(new PropertyEntry("Versión PDF",
            FPDF_GetFileVersion(_document, out int v) != 0 ? $"{v / 10}.{v % 10}" : "desconocida"));
        entries.Add(new PropertyEntry("Páginas", _pageCount.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        int revision = FPDF_GetSecurityHandlerRevision(_document);
        entries.Add(new PropertyEntry("Cifrado", revision < 0 ? "No" : revision >= 5 ? $"Sí (AES-256, revisión {revision})" : $"Sí (revisión {revision})"));
        if (revision >= 0)
        {
            uint p = FPDF_GetDocPermissions(_document);
            entries.Add(new PropertyEntry("Restricciones declaradas",
                $"Imprimir: {Allowed(p, 1 << 2)} · Modificar: {Allowed(p, 1 << 3)} · Copiar: {Allowed(p, 1 << 4)} · Comentar: {Allowed(p, 1 << 5)} " +
                "(son restricciones de cortesía: otros programas pueden ignorarlas)"));
        }
        int attachments = FPDFDoc_GetAttachmentCount(_document);
        entries.Add(new PropertyEntry("Archivos adjuntos", attachments <= 0 ? "Ninguno" : $"{attachments} (no se abren ni ejecutan automáticamente)"));
        return new DocumentProperties(entries.ToArray());
    }

    private static string Allowed(uint permissions, int bit) => (permissions & (uint)bit) != 0 ? "permitido" : "no";

    /// <summary>Convierte "D:AAAAMMDDHHmmSS+HH'mm'" en "AAAA-MM-DD HH:mm:SS +HH:mm"; si no encaja, devuelve el texto original.</summary>
    private static string FormatPdfDate(string raw)
    {
        string s = raw.StartsWith("D:", StringComparison.Ordinal) ? raw[2..] : raw;
        if (s.Length < 8 || !s[..8].All(char.IsAsciiDigit)) return raw;
        string Part(int start, int len, string fallback) => s.Length >= start + len ? s.Substring(start, len) : fallback;
        string date = $"{s[..4]}-{s.Substring(4, 2)}-{s.Substring(6, 2)}";
        if (s.Length < 12) return date;
        string time = $"{Part(8, 2, "00")}:{Part(10, 2, "00")}:{Part(12, 2, "00")}";
        string zone = s.Length > 14 ? " " + s[14..].Replace("'", ":", StringComparison.Ordinal).TrimEnd(':') : "";
        return $"{date} {time}{zone}";
    }

    public unsafe SearchHits Search(SearchPageRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);

        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) return new SearchHits(0, []);
        IntPtr text = IntPtr.Zero, find = IntPtr.Zero;
        try
        {
            text = FPDFText_LoadPage(page);
            if (text == IntPtr.Zero) return new SearchHits(0, []);

            var rects = new List<HitRect>();
            var excerpts = new List<SearchExcerpt>();
            uint[]? chars = null;
            int matches = 0;
            foreach (var (start, count) in FindIn(text, request, ref find, ref chars))
            {
                if (matches >= Limits.MaxSearchRectsPerPage || rects.Count >= Limits.MaxSearchRectsPerPage) break;
                if (excerpts.Count < request.Excerpts)
                {
                    var (around, at, length) = SearchText.Excerpt(chars ??= CodePoints(text), start, count);
                    excerpts.Add(new SearchExcerpt(around, at, length));
                }
                int n = FPDFText_CountRects(text, start, count);
                for (int i = 0; i < n && rects.Count < Limits.MaxSearchRectsPerPage; i++)
                {
                    if (FPDFText_GetRect(text, i, out double l, out double t, out double r, out double b) == 0) continue;
                    rects.Add(Normalize(page, l, t, r, b, matches));
                }
                matches++;
            }
            return new SearchHits(matches, rects.ToArray(), excerpts.ToArray());
        }
        finally
        {
            if (find != IntPtr.Zero) FPDFText_FindClose(find);
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
    }

    /// <summary>
    /// Dónde está lo buscado, en caracteres de la página. Con las tildes tal cual lo busca PDFium; sin distinguirlas, THOR, porque PDFium
    /// no sabe hacerlo.
    /// </summary>
    private static unsafe List<(int Start, int Count)> FindIn(IntPtr text, SearchPageRequest request, ref IntPtr find, ref uint[]? chars)
    {
        if (request.IgnoreAccents && SearchText.Query(request.Query, request.MatchCase, matchAccents: false) is { Length: > 0 } plain)
        {
            chars = CodePoints(text);
            return SearchText.From(chars, request.MatchCase, matchAccents: false).Find(plain, request.WholeWord, Limits.MaxSearchRectsPerPage);
        }
        var found = new List<(int, int)>();
        uint flags = (request.MatchCase ? FPDF_MATCHCASE : 0) | (request.WholeWord ? FPDF_MATCHWHOLEWORD : 0);
        fixed (char* q = request.Query + "\0") find = FPDFText_FindStart(text, q, flags, 0);
        if (find == IntPtr.Zero) return found;
        while (FPDFText_FindNext(find) != 0 && found.Count < Limits.MaxSearchRectsPerPage) found.Add((FPDFText_GetSchResultIndex(find), FPDFText_GetSchCount(find)));
        return found;
    }

    /// <summary>Los caracteres de la página, uno por índice de PDFium: con ellos se vuelve de una coincidencia a su lugar.</summary>
    private static uint[] CodePoints(IntPtr text)
    {
        var chars = new uint[Math.Max(0, FPDFText_CountChars(text))];
        for (int i = 0; i < chars.Length; i++) chars[i] = FPDFText_GetUnicode(text, i);
        return chars;
    }

    private const int NormScale = 100_000;

    /// <summary>Convierte un rectángulo en coordenadas de página PDF a uno normalizado (0..1, arriba-izquierda, sin rotar).</summary>
    private static HitRect Normalize(IntPtr page, double l, double t, double r, double b, int match)
    {
        FPDF_PageToDevice(page, 0, 0, NormScale, NormScale, 0, l, t, out int x1, out int y1);
        FPDF_PageToDevice(page, 0, 0, NormScale, NormScale, 0, r, b, out int x2, out int y2);
        float x = Math.Clamp(Math.Min(x1, x2) / (float)NormScale, 0f, 1f);
        float y = Math.Clamp(Math.Min(y1, y2) / (float)NormScale, 0f, 1f);
        float w = Math.Clamp(Math.Abs(x2 - x1) / (float)NormScale, 0f, 1f - x);
        float h = Math.Clamp(Math.Abs(y2 - y1) / (float)NormScale, 0f, 1f - y);
        return new HitRect(match, x, y, w, h);
    }

    /// <summary>
    /// Selección por arrastre: toma el carácter más cercano a cada punto y devuelve el texto
    /// entre ambos en orden de lectura, con sus rectángulos.
    /// </summary>
    public unsafe TextSelection SelectText(SelectTextRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) return new TextSelection(string.Empty, []);
        IntPtr text = IntPtr.Zero;
        try
        {
            text = FPDFText_LoadPage(page);
            if (text == IntPtr.Zero) return new TextSelection(string.Empty, []);
            int n = Math.Min(FPDFText_CountChars(text), Limits.MaxPageTextChars);
            if (n <= 0) return new TextSelection(string.Empty, []);

            if (FindRange(page, text, n, request.X1, request.Y1, request.X2, request.Y2) is not { } range)
            {
                return new TextSelection(string.Empty, []);
            }
            var (start, count) = range;

            // El texto se arma carácter a carácter con los mismos índices que los rectángulos,
            // para que lo copiado coincida siempre con lo resaltado.
            var sb = new System.Text.StringBuilder(count);
            for (int i = start; i < start + count; i++)
            {
                uint cp = FPDFText_GetUnicode(text, i);
                if (cp == 0 || cp == 0xFFFE || cp == 0xFFFF) continue;
                if (cp is >= 0xD800 and <= 0xDFFF) sb.Append((char)cp);          // mitad de un par sustituto
                else if (cp <= 0x10FFFF) sb.Append(char.ConvertFromUtf32((int)cp));
            }
            string selected = sb.ToString();

            var rects = LineBoxes(text, start, count, tight: false).Select(x => Normalize(page, x.L, x.T, x.R, x.B, 0)).ToArray();
            return new TextSelection(selected, rects);
        }
        finally
        {
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
    }

    /// <summary>Caracteres entre los dos puntos relativos (el más cercano a cada uno), en orden de lectura.</summary>
    private static (int Start, int Count)? FindRange(IntPtr page, IntPtr text, int n, float x1, float y1, float x2, float y2)
    {
        FPDF_DeviceToPage(page, 0, 0, NormScale, NormScale, 0, (int)(x1 * NormScale), (int)(y1 * NormScale), out double px1, out double py1);
        FPDF_DeviceToPage(page, 0, 0, NormScale, NormScale, 0, (int)(x2 * NormScale), (int)(y2 * NormScale), out double px2, out double py2);

        int i1 = -1, i2 = -1;
        double d1 = double.MaxValue, d2 = double.MaxValue;
        for (int i = 0; i < n; i++)
        {
            if (FPDFText_GetCharBox(text, i, out double l, out double r, out double b, out double t) == 0) continue;
            if (r <= l && t <= b) continue; // espacios y caracteres sin caja
            double a = BoxDistance(px1, py1, l, r, b, t);
            if (a < d1) { d1 = a; i1 = i; }
            double c = BoxDistance(px2, py2, l, r, b, t);
            if (c < d2) { d2 = c; i2 = i; }
        }
        if (i1 < 0 || i2 < 0) return null;
        int start = Math.Min(i1, i2);
        return (start, Math.Max(i1, i2) - start + 1);
    }

    /// <summary>
    /// Rectángulos por línea (coordenadas PDF) de los caracteres indicados. Con <paramref name="tight"/> se usan
    /// las cajas ajustadas de cada glifo, con un pequeño margen vertical: así un resaltado no invade las líneas
    /// vecinas. Sin él, las cajas holgadas de la fuente, más cómodas para la selección en pantalla.
    /// (No se usa FPDFText_CountRects, que en algunos PDF numera distinto y desalineaba lo resaltado de lo copiado.)
    /// </summary>
    private static List<(double L, double T, double R, double B)> LineBoxes(IntPtr text, int start, int count, bool tight)
    {
        var lines = new List<(double L, double T, double R, double B)>();
        for (int i = start; i < start + count && lines.Count < Limits.MaxSearchRectsPerPage; i++)
        {
            double l, t, r, b;
            if (!tight && FPDFText_GetLooseCharBox(text, i, out FS_RECTF rc) != 0)
            {
                (l, t, r, b) = (rc.Left, rc.Top, rc.Right, rc.Bottom);
            }
            else if (FPDFText_GetCharBox(text, i, out l, out r, out b, out t) == 0)
            {
                continue;
            }
            if (r <= l || t <= b) continue;

            if (lines.Count > 0)
            {
                var (L, T, R, B) = lines[^1];
                double h = Math.Max(T - B, t - b);
                bool sameLine = Math.Abs((t + b) / 2 - (T + B) / 2) < h * 0.6 && l >= L - h;
                if (sameLine)
                {
                    lines[^1] = (Math.Min(L, l), Math.Max(T, t), Math.Max(R, r), Math.Min(B, b));
                    continue;
                }
            }
            lines.Add((l, t, r, b));
        }
        if (tight)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                var (L, T, R, B) = lines[i];
                double pad = (T - B) * 0.12;
                lines[i] = (L - pad * 0.5, T + pad, R + pad * 0.5, B - pad);
            }
        }
        return lines;
    }

    private static double BoxDistance(double x, double y, double l, double r, double b, double t)
    {
        double dx = x < l ? l - x : x > r ? x - r : 0;
        double dy = y < b ? b - y : y > t ? y - t : 0;
        return dx * dx + dy * dy;
    }

    /// <summary>
    /// Enlaces de una página. Solo se leen: los internos dan su página destino, las URI su dirección,
    /// y las acciones de lanzamiento o a otros documentos se marcan como bloqueadas.
    /// </summary>
    public PageLinks GetLinks(int pageIndex)
    {
        RequireDocument();
        RequirePage(pageIndex);
        IntPtr page = FPDF_LoadPage(_document, pageIndex);
        if (page == IntPtr.Zero) return new PageLinks([]);
        try
        {
            var links = new List<PageLink>();
            int pos = 0;
            while (links.Count < Limits.MaxLinksPerPage && FPDFLink_Enumerate(page, ref pos, out IntPtr link) != 0)
            {
                if (link == IntPtr.Zero || FPDFLink_GetAnnotRect(link, out FS_RECTF rc) == 0) continue;
                var rect = Normalize(page, rc.Left, rc.Top, rc.Right, rc.Bottom, 0);
                if (rect.Width <= 0 || rect.Height <= 0) continue;

                IntPtr dest = FPDFLink_GetDest(_document, link);
                if (dest != IntPtr.Zero)
                {
                    AddInternal(links, rect, FPDFDest_GetDestPageIndex(_document, dest));
                    continue;
                }
                IntPtr action = FPDFLink_GetAction(link);
                if (action == IntPtr.Zero) continue;
                switch (FPDFAction_GetType(action))
                {
                    case PDFACTION_GOTO:
                        IntPtr d = FPDFAction_GetDest(_document, action);
                        if (d != IntPtr.Zero) AddInternal(links, rect, FPDFDest_GetDestPageIndex(_document, d));
                        break;
                    case PDFACTION_URI:
                        string uri = ReadAscii((buf, len) => FPDFAction_GetURIPath(_document, action, buf, len));
                        if (uri.Length > 0) links.Add(new PageLink(LinkKind.Uri, rect, -1, uri));
                        break;
                    case PDFACTION_LAUNCH:
                        links.Add(new PageLink(LinkKind.Blocked, rect, -1, "abrir un archivo o programa del equipo"));
                        break;
                    case PDFACTION_REMOTEGOTO:
                    case PDFACTION_EMBEDDEDGOTO:
                        links.Add(new PageLink(LinkKind.Blocked, rect, -1, "abrir otro documento PDF"));
                        break;
                }
            }
            return new PageLinks(links.ToArray());
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    private void AddInternal(List<PageLink> links, HitRect rect, int target)
    {
        if (target >= 0 && target < _pageCount) links.Add(new PageLink(LinkKind.Internal, rect, target, string.Empty));
    }

    private static string ReadAscii(Func<IntPtr, uint, uint> call)
    {
        uint bytes = call(IntPtr.Zero, 0);
        if (bytes <= 1 || bytes > Limits.MaxUriChars + 1) return string.Empty;
        IntPtr buffer = Marshal.AllocHGlobal((int)bytes);
        try
        {
            call(buffer, bytes);
            string s = Marshal.PtrToStringAnsi(buffer, (int)bytes - 1) ?? string.Empty;
            // Solo caracteres imprimibles de 7 bits, como exige la especificación PDF para URI.
            return s.All(ch => ch >= 0x21 && ch < 0x7F) ? s : string.Empty;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public AttachmentList ListAttachments()
    {
        RequireDocument();
        int count = Math.Min(FPDFDoc_GetAttachmentCount(_document), Limits.MaxAttachments);
        var items = new List<AttachmentInfo>();
        for (int i = 0; i < count; i++)
        {
            IntPtr att = FPDFDoc_GetAttachment(_document, i);
            if (att == IntPtr.Zero) continue;
            string name = ReadUtf16((buf, len) => FPDFAttachment_GetName(att, buf, len));
            long size = FPDFAttachment_GetFile(att, IntPtr.Zero, 0, out uint len) != 0 ? len : -1;
            items.Add(new AttachmentInfo(i, string.IsNullOrWhiteSpace(name) ? $"adjunto-{i + 1}" : name, size));
        }
        return new AttachmentList(items.ToArray());
    }

    /// <summary>Devuelve el contenido de un adjunto. Nunca se abre ni se interpreta aquí.</summary>
    public byte[] GetAttachment(int index)
    {
        RequireDocument();
        IntPtr att = FPDFDoc_GetAttachment(_document, index);
        if (att == IntPtr.Zero) throw new EngineException(WorkerErrorCode.InvalidRequest, "Adjunto inexistente.");
        if (FPDFAttachment_GetFile(att, IntPtr.Zero, 0, out uint len) == 0)
            throw new EngineException(WorkerErrorCode.FileCorrupt, "No se pudo leer el adjunto.");
        if (len > Limits.MaxAttachmentBytes)
            throw new EngineException(WorkerErrorCode.InvalidRequest, "El adjunto supera el tamaño máximo admitido.");
        var data = new byte[len];
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            if (len > 0)
            {
                bool ok = FPDFAttachment_GetFile(att, handle.AddrOfPinnedObject(), len, out uint written) != 0;
                if (!ok || written != len) throw new EngineException(WorkerErrorCode.FileCorrupt, "No se pudo leer el adjunto.");
            }
        }
        finally
        {
            handle.Free();
        }
        return data;
    }

    /// <summary>Lee una cadena UTF-16LE con el patrón de PDFium: primero la longitud en bytes, luego el contenido.</summary>
    private static string ReadUtf16(Func<IntPtr, uint, uint> call)
    {
        uint bytes = call(IntPtr.Zero, 0);
        if (bytes <= 2) return string.Empty;
        // PDFium no escribe nada si el búfer es menor que lo requerido: no se puede truncar.
        if (bytes > (uint)Limits.MaxMessageChars * 2 + 2) return "(texto demasiado largo)";
        IntPtr buffer = Marshal.AllocHGlobal((int)bytes);
        try
        {
            uint written = call(buffer, bytes);
            int chars = (int)Math.Min(written, bytes) / 2 - 1; // sin el terminador
            return chars > 0 ? Marshal.PtrToStringUni(buffer, chars) : string.Empty;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>
    /// Abre con contraseña pasándola en un búfer propio (UTF-8 terminado en cero) que se borra justo después:
    /// el paso automático de cadenas de .NET deja una copia en memoria sin borrar.
    /// </summary>
    private static IntPtr LoadWithPassword(IntPtr buffer, nuint length, string? password) =>
        WithPassword(password, bytes => FPDF_LoadMemDocument64(buffer, length, bytes));

    private static unsafe IntPtr LoadWithPassword(FPDF_FILEACCESS* access, string? password) =>
        WithPassword(password, bytes => FPDF_LoadCustomDocument(access, bytes));

    /// <summary>La contraseña va en UTF-8 terminada en cero y se borra de la memoria al terminar.</summary>
    private static IntPtr WithPassword(string? password, Func<byte[]?, IntPtr> load)
    {
        if (password is null) return load(null);
        byte[] bytes = new byte[System.Text.Encoding.UTF8.GetMaxByteCount(password.Length) + 1];
        try
        {
            System.Text.Encoding.UTF8.GetBytes(password, bytes);
            return load(bytes);
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>Vuelve a abrir el archivo actual (desde memoria o desde disco) con otra contraseña, para comprobarla.</summary>
    private unsafe IntPtr LoadCurrentWithPassword(string password) =>
        _buffer != IntPtr.Zero ? LoadWithPassword(_buffer, _bufferLength, password)
        : _fileAccess != null ? LoadWithPassword(_fileAccess, password)
        : IntPtr.Zero;

    private static EngineException LoadError()
    {
        uint err = FPDF_GetLastError();
        return err switch
        {
            FPDF_ERR_PASSWORD => new EngineException(WorkerErrorCode.PasswordRequired, "El documento está protegido con contraseña."),
            FPDF_ERR_SECURITY => new EngineException(WorkerErrorCode.UnsupportedSecurity, "El esquema de seguridad del documento no es compatible."),
            FPDF_ERR_FORMAT or FPDF_ERR_FILE => new EngineException(WorkerErrorCode.FileCorrupt, "El archivo no es un PDF válido o está dañado."),
            _ => new EngineException(WorkerErrorCode.Unknown, $"PDFium no pudo abrir el documento (código {err})."),
        };
    }

    // ---------------------------------------------------------------- Abrir leyendo del disco

    /// <summary>Archivo del documento abierto (solo lectura), si se abrió desde disco.</summary>
    private static Microsoft.Win32.SafeHandles.SafeFileHandle? s_file;
    private unsafe FPDF_FILEACCESS* _fileAccess;

    /// <summary>
    /// Abre el documento leyéndolo del disco por partes con el identificador de solo lectura que duplicó la ventana:
    /// el PDF no se copia entero a la memoria del motor.
    /// </summary>
    public unsafe DocumentInfo OpenFile(OpenFileHandleRequest request)
    {
        CloseDocument();
        var file = new Microsoft.Win32.SafeHandles.SafeFileHandle((IntPtr)request.Handle, ownsHandle: true);
        try
        {
            if (file.IsInvalid) throw new EngineException(WorkerErrorCode.InvalidRequest, "Identificador de archivo inválido.");
            long length = RandomAccess.GetLength(file);
            if (length != request.Length || length <= 0 || length > Limits.MaxDocumentBytes || length > uint.MaxValue)
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, "El archivo cambió mientras se abría.");
            }
            var access = (FPDF_FILEACCESS*)Marshal.AllocHGlobal(sizeof(FPDF_FILEACCESS));
            *access = new FPDF_FILEACCESS { FileLength = (uint)length, GetBlock = &ReadFileBlock, Param = null };
            s_file = file;
            _fileAccess = access;
            IntPtr document = LoadWithPassword(access, request.Password);
            if (document == IntPtr.Zero)
            {
                var error = LoadError();
                CloseFileSource();
                throw error;
            }
            _document = document;
            _bufferLength = (nuint)length;
            _openedWithPassword = request.Password is not null;
        }
        catch
        {
            if (s_file != file) file.Dispose();
            throw;
        }
        return AfterOpen();
    }

    [UnmanagedCallersOnly]
    private static unsafe int ReadFileBlock(void* param, uint position, byte* buffer, uint size) => ReadBlock(s_file, position, buffer, size);

    private static unsafe int ReadBlock(Microsoft.Win32.SafeHandles.SafeFileHandle? file, uint position, byte* buffer, uint size) =>
        file is { IsClosed: false } && size <= int.MaxValue && ReadAt(file, new Span<byte>(buffer, (int)size), position) ? 1 : 0;

    /// <summary>Llena el búfer desde esa posición. Falso si no se pudo o el archivo se acortó: PDFium lo trata como dañado.</summary>
    private static bool ReadAt(Microsoft.Win32.SafeHandles.SafeFileHandle file, Span<byte> buffer, long position)
    {
        try
        {
            for (int total = 0; total < buffer.Length;)
            {
                int n = RandomAccess.Read(file, buffer[total..], position + total);
                if (n <= 0) return false;
                total += n;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            return false;
        }
    }

    private unsafe void CloseFileSource()
    {
        if (_fileAccess != null)
        {
            Marshal.FreeHGlobal((IntPtr)_fileAccess);
            _fileAccess = null;
        }
        s_file?.Dispose();
        s_file = null;
    }

    private static (IntPtr Buffer, IntPtr Document) Load(OpenDocumentRequest request)
    {
        IntPtr buffer = Marshal.AllocHGlobal(request.Data.Length);
        Marshal.Copy(request.Data, 0, buffer, request.Data.Length);
        IntPtr document = LoadWithPassword(buffer, (nuint)request.Data.Length, request.Password);
        if (document != IntPtr.Zero) return (buffer, document);

        var error = LoadError();
        Marshal.FreeHGlobal(buffer);
        throw error;
    }

    // ---------------------------------------------------------------- Organizar páginas

    private readonly List<(IntPtr Buffer, IntPtr Document, int PageCount)> _sources = [];

    /// <summary>Carga otro PDF (para combinar). Se libera al generar el documento nuevo o al cerrar.</summary>
    public SourceInfo LoadSource(OpenDocumentRequest request)
    {
        RequireDocument();
        if (_sources.Count >= Limits.MaxSources)
        {
            throw new EngineException(WorkerErrorCode.InvalidRequest, $"No se pueden combinar más de {Limits.MaxSources} documentos a la vez.");
        }
        var (buffer, document) = Load(request);
        int count = FPDF_GetPageCount(document);
        if (count <= 0 || count > Limits.MaxPages)
        {
            FPDF_CloseDocument(document);
            Marshal.FreeHGlobal(buffer);
            throw new EngineException(WorkerErrorCode.FileCorrupt, $"Número de páginas no admitido: {count}.");
        }
        _sources.Add((buffer, document, count));
        try
        {
            RequireAssemblyAllowed(document);
        }
        catch
        {
            ReleaseSources();
            throw;
        }
        return new SourceInfo(_sources.Count, count, PageSizes(document, count),
            FPDF_GetSecurityHandlerRevision(document) != -1, HasSignature(document), FPDF_GetFormType(document) != 0);
    }

    /// <summary>
    /// Genera un PDF nuevo con las páginas indicadas, en ese orden y con el giro pedido, y lo devuelve en memoria.
    /// El trabajador no escribe en disco: el broker guarda el resultado.
    /// </summary>
    public byte[] BuildDocument(BuildDocumentRequest request)
    {
        using var built = BuildDocumentNative(request);
        return built.Memory.ToArray();
    }

    /// <summary>
    /// Como <see cref="BuildDocument"/>, pero el resultado queda en memoria nativa y se envía tal cual: con un PDF de
    /// cientos de MB, las copias intermedias (guardar, agregar el índice, verificar) superaban la memoria del motor.
    /// </summary>
    public unsafe NativeBuffer BuildDocumentNative(BuildDocumentRequest request)
    {
        // Los documentos cargados para combinar se liberan solo si el resultado sale bien: así un error
        // (por ejemplo, al guardar) permite reintentar sin volver a cargarlos.
        {
            RequireDocument();
            RequireAssemblyAllowed(_document);
            PurgeAnnotations();
            OwnObjects();
            foreach (var pick in request.Pages)
            {
                int pages = pick.Source == 0 ? _pageCount
                    : pick.Source <= _sources.Count ? _sources[pick.Source - 1].PageCount
                    : throw new EngineException(WorkerErrorCode.InvalidRequest, "Documento de origen no cargado.");
                if (pick.PageIndex >= pages)
                {
                    throw new EngineException(WorkerErrorCode.InvalidRequest, "Página fuera de rango.");
                }
            }

            IntPtr dest = FPDF_CreateNewDocument();
            if (dest == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear el documento nuevo.");
            try
            {
                // Se importan tramos consecutivos del mismo origen en una sola llamada: así los recursos
                // compartidos (fuentes, imágenes) se copian una vez y el archivo no crece de más.
                var pages = request.Pages;
                int start = 0;
                while (start < pages.Length)
                {
                    int end = start;
                    while (end + 1 < pages.Length && pages[end + 1].Source == pages[start].Source) end++;
                    int[] indices = new int[end - start + 1];
                    for (int i = 0; i < indices.Length; i++) indices[i] = pages[start + i].PageIndex;
                    IntPtr src = pages[start].Source == 0 ? _document : _sources[pages[start].Source - 1].Document;
                    fixed (int* p = indices)
                    {
                        if (FPDF_ImportPagesByIndex(dest, src, p, (uint)indices.Length, start) == 0)
                        {
                            throw new EngineException(WorkerErrorCode.PageError, "PDFium no pudo copiar las páginas.");
                        }
                    }
                    start = end + 1;
                }

                for (int i = 0; i < pages.Length; i++)
                {
                    if (pages[i].QuarterTurns == 0) continue;
                    IntPtr page = FPDF_LoadPage(dest, i);
                    if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo girar la página {i + 1}.");
                    FPDFPage_SetRotation(page, (FPDFPage_GetRotation(page) + pages[i].QuarterTurns) % 4);
                    FPDF_ClosePage(page);
                }

                var (buffer, length) = SaveNative(dest, FPDF_NO_INCREMENTAL, (long)_bufferLength + Math.Max(8L * 1024 * 1024, (long)_bufferLength / 10));
                FPDF_CloseDocument(dest); // antes de agregar el índice: lo importado ya no hace falta en memoria
                dest = IntPtr.Zero;
                var result = WithOutlineAndInfoNative(buffer, length, pages);
                ReleaseSources();
                ExpectCopy(pages.Length);
                return result;
            }
            finally
            {
                if (dest != IntPtr.Zero) FPDF_CloseDocument(dest);
            }
        }
    }

    /// <summary>
    /// Copia al documento nuevo el índice y la información (título, autor…) del documento abierto, apuntando a
    /// las páginas en su nueva posición. Si algo falla, devuelve el PDF tal cual: es una mejora, no un requisito.
    /// </summary>
    /// <summary>
    /// Igual que <see cref="WithOutlineAndInfo"/> sobre un PDF en memoria nativa: se agrega solo la cola (índice e
    /// información) al final del mismo bloque y se verifica sin copiar el documento.
    /// </summary>
    private unsafe NativeBuffer WithOutlineAndInfoNative(IntPtr buffer, nuint length, PagePick[] picks)
    {
        try
        {
            if (OutlineAndInfo(picks) is not { } extra) return new NativeBuffer(buffer, length);
            var (outline, info) = extra;
            byte[]? tail;
            try
            {
                tail = PdfAppendix.AppendTail(new ReadOnlySpan<byte>((void*)buffer, checked((int)length)), outline, info);
            }
            catch (FormatException)
            {
                tail = null;
            }
            if (tail is null) return new NativeBuffer(buffer, length);

            IntPtr grown = Marshal.ReAllocHGlobal(buffer, (nint)(length + (nuint)tail.Length));
            buffer = grown;
            Marshal.Copy(tail, 0, (IntPtr)((byte*)grown + length), tail.Length);
            nuint total = length + (nuint)tail.Length;
            // Si el resultado no se abre bien, se entrega sin el índice (la cola agregada se ignora).
            return new NativeBuffer(buffer, VerifiesAsPdf(buffer, total, picks.Length) ? total : length);
        }
        catch (OutOfMemoryException)
        {
            return new NativeBuffer(buffer, length); // sin índice antes que fallar
        }
    }

    private static bool VerifiesAsPdf(IntPtr buffer, nuint length, int expectedPages)
    {
        IntPtr doc = FPDF_LoadMemDocument64(buffer, length, (byte[]?)null);
        if (doc == IntPtr.Zero) return false;
        try
        {
            return FPDF_GetPageCount(doc) == expectedPages;
        }
        finally
        {
            FPDF_CloseDocument(doc);
        }
    }

    /// <summary>Índice e información del documento abierto, apuntando a las páginas en su nueva posición (null si no queda ninguna).</summary>
    private (List<OutlineNode> Outline, List<KeyValuePair<string, string>> Info)? OutlineAndInfo(PagePick[] picks)
    {
        var newPosition = new int[_pageCount];
        Array.Fill(newPosition, -1);
        for (int i = 0; i < picks.Length; i++)
        {
            if (picks[i].Source == 0 && newPosition[picks[i].PageIndex] < 0) newPosition[picks[i].PageIndex] = i;
        }
        if (newPosition.All(p => p < 0)) return null;
        var outline = GetOutline().Items
            .Select(o => new OutlineNode(o.Title, o.Level, o.PageIndex >= 0 ? newPosition[o.PageIndex] : -1))
            .ToList();
        var info = new List<KeyValuePair<string, string>>();
        foreach (string tag in (string[])["Title", "Author", "Subject", "Keywords", "Creator", "CreationDate"])
        {
            string value = ReadUtf16((buf, len) => FPDF_GetMetaText(_document, tag, buf, len));
            if (!string.IsNullOrWhiteSpace(value)) info.Add(new(tag, value));
        }
        info.Add(new("Producer", "THOR PDF"));
        info.Add(new("ModDate", DateTime.UtcNow.ToString("'D:'yyyyMMddHHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture)));
        return (outline, info);
    }

    private byte[] WithOutlineAndInfo(byte[] pdf, PagePick[] picks)
    {
        var newPosition = new int[_pageCount];
        Array.Fill(newPosition, -1);
        for (int i = 0; i < picks.Length; i++)
        {
            if (picks[i].Source == 0 && newPosition[picks[i].PageIndex] < 0) newPosition[picks[i].PageIndex] = i;
        }
        if (newPosition.All(p => p < 0)) return pdf; // no queda ninguna página del original

        try
        {
            var outline = GetOutline().Items
                .Select(o => new OutlineNode(o.Title, o.Level, o.PageIndex >= 0 ? newPosition[o.PageIndex] : -1))
                .ToList();
            var info = new List<KeyValuePair<string, string>>();
            foreach (string tag in (string[])["Title", "Author", "Subject", "Keywords", "Creator", "CreationDate"])
            {
                string value = ReadUtf16((buf, len) => FPDF_GetMetaText(_document, tag, buf, len));
                if (!string.IsNullOrWhiteSpace(value)) info.Add(new(tag, value));
            }
            info.Add(new("Producer", "THOR PDF"));
            info.Add(new("ModDate", DateTime.UtcNow.ToString("'D:'yyyyMMddHHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture)));

            byte[] result = PdfAppendix.Append(pdf, outline, info);
            return VerifiesAsPdf(result, picks.Length) ? result : pdf;
        }
        catch (FormatException)
        {
            return pdf;
        }
    }

    /// <summary>Comprueba que PDFium abre el resultado y que tiene las páginas esperadas.</summary>
    private static bool VerifiesAsPdf(byte[] pdf, int expectedPages)
    {
        IntPtr buffer = Marshal.AllocHGlobal(pdf.Length);
        try
        {
            Marshal.Copy(pdf, 0, buffer, pdf.Length);
            IntPtr doc = FPDF_LoadMemDocument64(buffer, (nuint)pdf.Length, (byte[]?)null);
            if (doc == IntPtr.Zero) return false;
            try
            {
                return FPDF_GetPageCount(doc) == expectedPages;
            }
            finally
            {
                FPDF_CloseDocument(doc);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Respeta la restricción del autor: un PDF cifrado sin permiso de modificar ni de ensamblar no se reorganiza.</summary>
    private static bool AssemblyAllowed(IntPtr document)
    {
        if (FPDF_GetSecurityHandlerRevision(document) == -1) return true; // sin cifrar
        const uint Modify = 1 << 3, Assemble = 1 << 10;
        return (FPDF_GetDocPermissions(document) & (Modify | Assemble)) != 0;
    }

    private static bool AnnotationsAllowed(IntPtr document)
    {
        if (FPDF_GetSecurityHandlerRevision(document) == -1) return true;
        const uint Annotate = 1 << 5;
        return (FPDF_GetDocPermissions(document) & Annotate) != 0;
    }

    private static void RequireAssemblyAllowed(IntPtr document)
    {
        if (!AssemblyAllowed(document))
        {
            throw new EngineException(WorkerErrorCode.AssemblyNotAllowed,
                "El autor de este PDF no permite modificarlo ni reorganizar sus páginas.");
        }
    }

    private static MemoryStream? s_saveTarget;
    private static bool s_saveOverflow;

    // Máximo del guardado en curso: el del documento o, en el incremental, uno menor (IncrementalLimit).
    private static long s_saveLimit = Limits.MaxDocumentBytes;

    // Guardado directo a memoria nativa (copias para deshacer): sin pasar por el montón administrado ni duplicar el
    // búfer al final, que con PDF de cientos de MB superaba la memoria del motor.
    private static IntPtr s_nativeTarget;
    private static long s_nativeLength;
    private static long s_nativeCapacity;
    private static bool s_nativeFailed;

    private static unsafe (IntPtr Buffer, nuint Length) SaveNative(IntPtr document, uint flags, long capacityHint, long limit = Limits.MaxDocumentBytes)
    {
        s_saveLimit = limit;
        long capacity = Math.Clamp(capacityHint, 1024 * 1024, Limits.MaxDocumentBytes);
        s_nativeTarget = Marshal.AllocHGlobal((nint)capacity);
        s_nativeLength = 0;
        s_nativeCapacity = capacity;
        s_nativeFailed = s_saveOverflow = false;
        try
        {
            var writer = new FPDF_FILEWRITE { Version = 1, WriteBlock = &NativeWriteBlock };
            if (FPDF_SaveAsCopy(document, &writer, flags) == 0 || s_nativeFailed)
            {
                throw new EngineException(WorkerErrorCode.OutOfMemory, s_saveOverflow
                    ? "El documento resultante supera el tamaño máximo admitido."
                    : "No hay memoria suficiente para generar el documento.");
            }
            WriteLinks(new Span<byte>((void*)s_nativeTarget, checked((int)s_nativeLength)));
            var result = (s_nativeTarget, (nuint)s_nativeLength);
            s_nativeTarget = IntPtr.Zero;
            return result;
        }
        finally
        {
            if (s_nativeTarget != IntPtr.Zero) Marshal.FreeHGlobal(s_nativeTarget);
            s_nativeTarget = IntPtr.Zero;
        }
    }

    [UnmanagedCallersOnly]
    private static unsafe int NativeWriteBlock(FPDF_FILEWRITE* self, void* data, uint size)
    {
        if (s_nativeTarget == IntPtr.Zero || s_nativeFailed) return 0;
        long needed = s_nativeLength + size;
        if (needed > s_saveLimit) { s_nativeFailed = s_saveOverflow = true; return 0; }
        if (needed > s_nativeCapacity)
        {
            long grown = Math.Min(Limits.MaxDocumentBytes, Math.Max(needed, s_nativeCapacity + s_nativeCapacity / 8));
            try
            {
                s_nativeTarget = Marshal.ReAllocHGlobal(s_nativeTarget, (nint)grown);
            }
            catch (OutOfMemoryException)
            {
                s_nativeFailed = true;
                return 0;
            }
            s_nativeCapacity = grown;
        }
        Buffer.MemoryCopy(data, (byte*)s_nativeTarget + s_nativeLength, s_nativeCapacity - s_nativeLength, size);
        s_nativeLength = needed;
        return 1;
    }

    private static unsafe byte[] Save(IntPtr document, uint flags = FPDF_NO_INCREMENTAL, long capacityHint = 0, long limit = Limits.MaxDocumentBytes)
    {
        s_saveLimit = limit;
        // Con un tamaño previsto se evita que el búfer se duplique varias veces (con PDF de cientos de MB eso llegaba
        // al límite de memoria del motor y lo cerraba).
        int capacity = (int)Math.Clamp(capacityHint, 0, Limits.MaxDocumentBytes);
        s_saveTarget = new MemoryStream(capacity);
        s_saveOverflow = false;
        try
        {
            var writer = new FPDF_FILEWRITE { Version = 1, WriteBlock = &WriteBlock };
            if (FPDF_SaveAsCopy(document, &writer, flags) == 0)
            {
                throw s_saveOverflow
                    ? new EngineException(WorkerErrorCode.OutOfMemory, "El documento resultante supera el tamaño máximo admitido.")
                    : new EngineException(WorkerErrorCode.Unknown, "PDFium no pudo guardar el documento.");
            }
            var target = s_saveTarget;
            WriteLinks(target.GetBuffer().AsSpan(0, checked((int)target.Length)));
            // Si el tamaño previsto fue exacto, se entrega el mismo búfer sin copiarlo.
            return target.Length == target.Capacity && target.TryGetBuffer(out var whole) && whole.Offset == 0 && whole.Count == whole.Array!.Length
                ? whole.Array
                : target.ToArray();
        }
        finally
        {
            s_saveTarget = null;
        }
    }

    [UnmanagedCallersOnly]
    private static unsafe int WriteBlock(FPDF_FILEWRITE* self, void* data, uint size)
    {
        var target = s_saveTarget;
        if (target is null) return 0;
        if (target.Length + size > s_saveLimit)
        {
            s_saveOverflow = true;
            return 0;
        }
        target.Write(new ReadOnlySpan<byte>(data, checked((int)size)));
        return 1;
    }

    private void ReleaseSources()
    {
        foreach (var (buffer, document, _) in _sources)
        {
            FPDF_CloseDocument(document);
            Marshal.FreeHGlobal(buffer);
        }
        _sources.Clear();
    }

    public void CloseDocument()
    {
        ReleaseSources();
        ExitForms();
        ResetEditJournal(); // antes que las fuentes: los objetos guardados para deshacer pueden usarlas
        CloseEditFonts();
        if (_document != IntPtr.Zero)
        {
            FPDF_CloseDocument(_document);
            _document = IntPtr.Zero;
        }
        if (_buffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
        }
        CloseFileSource(); // después de cerrar el documento: PDFium lee del archivo hasta el final
        _bufferLength = 0;
        _ownerUnlocked = false;
        _pageCount = 0;
        _openedWithPassword = false;
        _changedPages.Clear();
        _expected = null;
        ForgetNotes();
    }

    public void Dispose()
    {
        CloseTesseract();
        CloseDocument();
        FPDF_DestroyLibrary();
    }

    private void RequireDocument()
    {
        if (_document == IntPtr.Zero) throw new EngineException(WorkerErrorCode.NoDocument, "No hay documento abierto.");
    }

    private void RequirePage(int index)
    {
        if (index < 0 || index >= _pageCount) throw new EngineException(WorkerErrorCode.InvalidRequest, "Página fuera de rango.");
    }
}
