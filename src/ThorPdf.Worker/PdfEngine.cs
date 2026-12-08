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
