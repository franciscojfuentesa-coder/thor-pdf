using System.Runtime.InteropServices;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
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
internal sealed class PdfEngine : IDisposable
{
    private IntPtr _buffer;
    private IntPtr _document;
    private int _pageCount;

    public PdfEngine() => FPDF_InitLibrary();

    public DocumentInfo Open(OpenDocumentRequest request)
    {
        CloseDocument();

        // PDFium exige que el búfer siga vivo mientras el documento esté abierto.
        _buffer = Marshal.AllocHGlobal(request.Data.Length);
        Marshal.Copy(request.Data, 0, _buffer, request.Data.Length);

        _document = FPDF_LoadMemDocument64(_buffer, (nuint)request.Data.Length, request.Password);
        if (_document == IntPtr.Zero)
        {
            uint err = FPDF_GetLastError();
            CloseDocument();
            throw err switch
            {
                FPDF_ERR_PASSWORD => new EngineException(WorkerErrorCode.PasswordRequired, "El documento está protegido con contraseña."),
                FPDF_ERR_SECURITY => new EngineException(WorkerErrorCode.UnsupportedSecurity, "El esquema de seguridad del documento no es compatible."),
                FPDF_ERR_FORMAT or FPDF_ERR_FILE => new EngineException(WorkerErrorCode.FileCorrupt, "El archivo no es un PDF válido o está dañado."),
                _ => new EngineException(WorkerErrorCode.Unknown, $"PDFium no pudo abrir el documento (código {err})."),
            };
        }

        int count = FPDF_GetPageCount(_document);
        if (count <= 0 || count > Limits.MaxPages)
        {
            CloseDocument();
            throw new EngineException(WorkerErrorCode.FileCorrupt, $"Número de páginas no admitido: {count}.");
        }
        _pageCount = count;

        var pages = new PageSize[count];
        for (int i = 0; i < count; i++)
        {
            if (FPDF_GetPageSizeByIndex(_document, i, out double w, out double h) == 0 ||
                !double.IsFinite(w) || !double.IsFinite(h) || w <= 0 || h <= 0)
            {
                // Página con tamaño ilegible: se usa A4 para no bloquear el resto del documento.
                w = 595; h = 842;
            }
            pages[i] = new PageSize(
                (float)Math.Min(w, Limits.MaxPageSizePoints),
                (float)Math.Min(h, Limits.MaxPageSizePoints));
        }
        return new DocumentInfo(count, pages);
    }

    public PageBitmap Render(RenderPageRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);

        // Con 90/270 grados el resultado tiene ancho y alto intercambiados.
        bool swapped = request.Rotation % 2 == 1;
        int width = swapped ? request.PixelHeight : request.PixelWidth;
        int height = swapped ? request.PixelWidth : request.PixelHeight;

        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero)
        {
            throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        }

        IntPtr bitmap = IntPtr.Zero;
        try
        {
            bitmap = FPDFBitmap_Create(width, height, 0); // BGRx, 4 bytes por píxel
            if (bitmap == IntPtr.Zero)
            {
                throw new EngineException(WorkerErrorCode.OutOfMemory, "Memoria insuficiente para renderizar la página.");
            }
            FPDFBitmap_FillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);
            FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, request.Rotation, FPDF_ANNOT);

            int stride = FPDFBitmap_GetStride(bitmap);
            IntPtr src = FPDFBitmap_GetBuffer(bitmap);
            int rowBytes = width * 4;
            if (src == IntPtr.Zero || stride < rowBytes)
            {
                throw new EngineException(WorkerErrorCode.PageError, "PDFium devolvió un mapa de bits inválido.");
            }

            var pixels = new byte[(long)rowBytes * height];
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(src + (nint)((long)y * stride), pixels, y * rowBytes, rowBytes);
            }
            return new PageBitmap(width, height, pixels);
        }
        finally
        {
            if (bitmap != IntPtr.Zero) FPDFBitmap_Destroy(bitmap);
            FPDF_ClosePage(page);
        }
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

            uint flags = (request.MatchCase ? FPDF_MATCHCASE : 0) | (request.WholeWord ? FPDF_MATCHWHOLEWORD : 0);
            string query = request.Query + "\0";
            fixed (char* q = query)
            {
                find = FPDFText_FindStart(text, q, flags, 0);
            }
            if (find == IntPtr.Zero) return new SearchHits(0, []);

            // Rectángulos en coordenadas de página -> normalizados (0..1) con FPDF_PageToDevice.
            const int Scale = 100_000;
            var rects = new List<HitRect>();
            int matches = 0;
            while (FPDFText_FindNext(find) != 0 && matches < Limits.MaxSearchRectsPerPage && rects.Count < Limits.MaxSearchRectsPerPage)
            {
                int start = FPDFText_GetSchResultIndex(find);
                int count = FPDFText_GetSchCount(find);
                int n = FPDFText_CountRects(text, start, count);
                for (int i = 0; i < n && rects.Count < Limits.MaxSearchRectsPerPage; i++)
                {
                    if (FPDFText_GetRect(text, i, out double l, out double t, out double r, out double b) == 0) continue;
                    FPDF_PageToDevice(page, 0, 0, Scale, Scale, 0, l, t, out int x1, out int y1);
                    FPDF_PageToDevice(page, 0, 0, Scale, Scale, 0, r, b, out int x2, out int y2);
                    float x = Math.Clamp(Math.Min(x1, x2) / (float)Scale, 0f, 1f);
                    float y = Math.Clamp(Math.Min(y1, y2) / (float)Scale, 0f, 1f);
                    float w = Math.Clamp(Math.Abs(x2 - x1) / (float)Scale, 0f, 1f - x);
                    float h = Math.Clamp(Math.Abs(y2 - y1) / (float)Scale, 0f, 1f - y);
                    rects.Add(new HitRect(matches, x, y, w, h));
                }
                matches++;
            }
            return new SearchHits(matches, rects.ToArray());
        }
        finally
        {
            if (find != IntPtr.Zero) FPDFText_FindClose(find);
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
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

    public void CloseDocument()
    {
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
        _pageCount = 0;
    }

    public void Dispose()
    {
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
