using System.Runtime.InteropServices;

namespace ThorPdf.Worker;

/// <summary>
/// Declaraciones mínimas de la API pública de PDFium (fpdfview.h, fpdf_text.h).
/// No se inicializa FPDF_FORMFILLINFO: sin entorno de formularios no se ejecuta
/// JavaScript ni acciones del documento, y además se usa la compilación sin V8.
/// </summary>
internal static class PdfiumNative
{
    private const string Lib = "pdfium.dll";

    public const int FPDF_ERR_SUCCESS = 0;
    public const int FPDF_ERR_UNKNOWN = 1;
    public const int FPDF_ERR_FILE = 2;
    public const int FPDF_ERR_FORMAT = 3;
    public const int FPDF_ERR_PASSWORD = 4;
    public const int FPDF_ERR_SECURITY = 5;
    public const int FPDF_ERR_PAGE = 6;

    /// <summary>Dibuja la apariencia de las anotaciones.</summary>
    public const int FPDF_ANNOT = 0x01;

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDF_InitLibrary();

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDF_DestroyLibrary();

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDF_GetLastError();

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDF_LoadMemDocument64(IntPtr dataBuf, nuint size, [MarshalAs(UnmanagedType.LPUTF8Str)] string? password);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDF_CloseDocument(IntPtr document);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_GetPageCount(IntPtr document);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_GetPageSizeByIndex(IntPtr document, int pageIndex, out double width, out double height);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDF_LoadPage(IntPtr document, int pageIndex);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDF_ClosePage(IntPtr page);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFBitmap_Create(int width, int height, int alpha);

    /// <summary>Formato BGRx de 32 bits (fpdfview.h: FPDFBitmap_BGRx).</summary>
    public const int FPDFBitmap_BGRx = 2;

    /// <summary>Crea un mapa de bits sobre un búfer externo: PDFium dibuja directamente en él y no lo libera.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFBitmap_CreateEx(int width, int height, int format, IntPtr firstScan, int stride);

    // En versiones recientes devuelve FPDF_BOOL; en antiguas, void. El valor no se usa.
    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFBitmap_GetBuffer(IntPtr bitmap);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFBitmap_GetStride(IntPtr bitmap);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFBitmap_Destroy(IntPtr bitmap);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFText_LoadPage(IntPtr page);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFText_ClosePage(IntPtr textPage);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_CountChars(IntPtr textPage);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe int FPDFText_GetText(IntPtr textPage, int startIndex, int count, char* result);

    // ---- Búsqueda (fpdf_text.h) ----

    public const uint FPDF_MATCHCASE = 0x00000001;
    public const uint FPDF_MATCHWHOLEWORD = 0x00000002;

    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe IntPtr FPDFText_FindStart(IntPtr textPage, char* findWhat, uint flags, int startIndex);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_FindNext(IntPtr handle);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_GetSchResultIndex(IntPtr handle);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_GetSchCount(IntPtr handle);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFText_FindClose(IntPtr handle);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_CountRects(IntPtr textPage, int startIndex, int count);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_GetRect(IntPtr textPage, int rectIndex, out double left, out double top, out double right, out double bottom);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_PageToDevice(IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate,
        double pageX, double pageY, out int deviceX, out int deviceY);

    // ---- Índice (fpdf_doc.h) ----

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFBookmark_GetFirstChild(IntPtr document, IntPtr bookmark);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFBookmark_GetNextSibling(IntPtr document, IntPtr bookmark);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFBookmark_GetTitle(IntPtr bookmark, IntPtr buffer, uint bufferLength);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFBookmark_GetDest(IntPtr document, IntPtr bookmark);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFBookmark_GetAction(IntPtr bookmark);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFAction_GetDest(IntPtr document, IntPtr action);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFDest_GetDestPageIndex(IntPtr document, IntPtr dest);

    // ---- Metadatos ----

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDF_GetMetaText(IntPtr document, [MarshalAs(UnmanagedType.LPStr)] string tag, IntPtr buffer, uint bufferLength);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_GetFileVersion(IntPtr document, out int fileVersion);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_GetSecurityHandlerRevision(IntPtr document);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDF_GetDocPermissions(IntPtr document);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFDoc_GetAttachmentCount(IntPtr document);
}
