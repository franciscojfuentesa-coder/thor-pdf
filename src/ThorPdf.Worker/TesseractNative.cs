using System.Runtime.InteropServices;

namespace ThorPdf.Worker;

/// <summary>
/// API en C de Tesseract (capi.h), cargada dentro del motor aislado desde la carpeta «ocr» del programa.
/// Sus dependencias (compiladas con mingw) se buscan solo en esa carpeta y en System32, para no mezclarse con las
/// de qpdf, que tienen los mismos nombres de archivo.
/// </summary>
internal static class TesseractNative
{
    private const string Lib = "tesseract";
    private const uint LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR = 0x100;
    private const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x800;

    public const int RIL_TEXTLINE = 2;
    public const int RIL_WORD = 3;
    public const int PSM_AUTO = 3;

    public static string Folder => Path.Combine(AppContext.BaseDirectory, "ocr");
    public static string DataFolder => Path.Combine(Folder, "tessdata");

    private static IntPtr s_handle;

    static TesseractNative() => NativeLibrary.SetDllImportResolver(typeof(TesseractNative).Assembly, Resolve);

    public static bool IsAvailable => File.Exists(Path.Combine(Folder, "libtesseract-5.dll"));

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr LoadLibraryExW(string fileName, IntPtr reserved, uint flags);

    private static IntPtr Resolve(string name, System.Reflection.Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Lib) return IntPtr.Zero;
        if (s_handle == IntPtr.Zero)
        {
            s_handle = LoadLibraryExW(Path.Combine(Folder, "libtesseract-5.dll"), IntPtr.Zero,
                LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
        }
        return s_handle;
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern IntPtr TessBaseAPICreate();

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void TessBaseAPIDelete(IntPtr handle);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void TessBaseAPIEnd(IntPtr handle);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int TessBaseAPIInit3(IntPtr handle, byte[] dataPath, byte[] language);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void TessBaseAPISetPageSegMode(IntPtr handle, int mode);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void TessBaseAPISetImage(IntPtr handle, byte[] imageData, int width, int height, int bytesPerPixel, int bytesPerLine);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void TessBaseAPISetSourceResolution(IntPtr handle, int ppi);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int TessBaseAPIRecognize(IntPtr handle, IntPtr monitor);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void TessBaseAPIClear(IntPtr handle);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern IntPtr TessBaseAPIGetIterator(IntPtr handle);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern IntPtr TessResultIteratorGetPageIterator(IntPtr iterator);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern IntPtr TessResultIteratorGetUTF8Text(IntPtr iterator, int level);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern float TessResultIteratorConfidence(IntPtr iterator, int level);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int TessResultIteratorNext(IntPtr iterator, int level);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void TessResultIteratorDelete(IntPtr iterator);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int TessPageIteratorBoundingBox(IntPtr iterator, int level, out int left, out int top, out int right, out int bottom);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void TessDeleteText(IntPtr text);
}
