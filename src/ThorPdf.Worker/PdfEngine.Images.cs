using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ThorPdf.Core;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Crear un PDF a partir de imágenes. Todo ocurre dentro del motor aislado, porque los archivos de imagen también
/// pueden venir manipulados: los JPEG se incrustan tal cual (sin recomprimir, con su orientación EXIF) y el resto
/// de formatos (PNG, BMP, GIF, TIFF, WebP…) se decodifican con los códecs de Windows y se guardan sin pérdida.
/// </summary>
internal sealed partial class PdfEngine
{
    private const double A4W = 595.28, A4H = 841.89, LetterW = 612, LetterH = 792;

    public static unsafe byte[] CreatePdfFromImages(ImagesToPdfRequest request)
    {
        IntPtr doc = FPDF_CreateNewDocument();
        if (doc == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear el documento.");
        try
        {
            int pageIndex = 0;
            for (int i = 0; i < request.Images.Length; i++)
            {
                byte[] data = request.Images[i];
                if (JpegInfo.TryParse(data, out var jpeg) && jpeg.Components != 4) // CMYK: mejor por los códecs de Windows
                {
                    AddJpegPage(doc, pageIndex++, data, jpeg, request);
                    continue;
                }
                foreach (var frame in DecodeFrames(data, i))
                {
                    if (pageIndex >= Limits.MaxPages) break;
                    AddBitmapPage(doc, pageIndex++, frame, request);
                }
            }
            if (pageIndex == 0) throw new EngineException(WorkerErrorCode.InvalidRequest, "Ninguna de las imágenes se pudo leer.");
            return Save(doc);
        }
        finally
        {
            FPDF_CloseDocument(doc);
        }
    }

    /// <summary>Página y rectángulo de la imagen (medidas tal como se ve), centrada dentro de los márgenes.</summary>
    private static (double PageW, double PageH, double X, double Y, double W, double H) Layout(double imageW, double imageH, ImagesToPdfRequest request)
    {
        bool landscape = imageW > imageH;
        double pageW, pageH, margin = request.MarginPt;
        switch (request.PageSize)
        {
            case ImagePageSize.Letter:
                (pageW, pageH) = landscape ? (LetterH, LetterW) : (LetterW, LetterH);
                break;
            case ImagePageSize.Image:
            {
                // Tamaño real según su resolución, sin pasar de un A4 (las fotos de teléfono dirían 1,4 m de ancho).
                double maxW = landscape ? A4H : A4W, maxH = landscape ? A4W : A4H;
                double s = Math.Min(1, Math.Min(maxW / imageW, maxH / imageH));
                return (imageW * s + 2 * margin, imageH * s + 2 * margin, margin, margin, imageW * s, imageH * s);
            }
            default:
                (pageW, pageH) = landscape ? (A4H, A4W) : (A4W, A4H);
                break;
        }
        double availW = Math.Max(10, pageW - 2 * margin), availH = Math.Max(10, pageH - 2 * margin);
        double scale = Math.Min(availW / imageW, availH / imageH);
        double w = imageW * scale, h = imageH * scale;
        return (pageW, pageH, (pageW - w) / 2, (pageH - h) / 2, w, h);
    }

    private static double PointsPerPixel(double dpi) => 72 / (dpi is >= 30 and <= 2400 ? dpi : 96);

    private static unsafe void AddJpegPage(IntPtr doc, int index, byte[] data, JpegInfo jpeg, ImagesToPdfRequest request)
    {
        bool swap = ImagePlacement.SwapsAxes(jpeg.Orientation);
        double w = jpeg.Width * PointsPerPixel(jpeg.DpiX), h = jpeg.Height * PointsPerPixel(jpeg.DpiY);
        if (swap) (w, h) = (h, w);
        var (pageW, pageH, x, y, dw, dh) = Layout(w, h, request);

        IntPtr page = FPDFPage_New(doc, index, pageW, pageH);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear la página.");
        try
        {
            IntPtr image = FPDFPageObj_NewImageObj(doc);
            if (image == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear la imagen.");
            s_jpeg = data;
            try
            {
                var access = new FPDF_FILEACCESS { FileLength = (uint)data.Length, GetBlock = &ReadJpegBlock, Param = null };
                IntPtr p = page;
                if (FPDFImageObj_LoadJpegFileInline(&p, 1, image, &access) == 0)
                {
                    FPDFPageObj_Destroy(image);
                    throw new EngineException(WorkerErrorCode.InvalidRequest, $"La imagen {index + 1} no es un JPEG válido.");
                }
            }
            finally
            {
                s_jpeg = null;
            }
            var (a, b, c, d, e, f) = ImagePlacement.Matrix(jpeg.Orientation, x, y, dw, dh);
            _ = FPDFImageObj_SetMatrix(image, a, b, c, d, e, f);
            FPDFPage_InsertObject(page, image);
            if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo escribir la página.");
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    private sealed record DecodedFrame(int Width, int Height, byte[] Bgrx, double DpiX, double DpiY);

    /// <summary>Decodifica con los códecs de Windows (WIC); un TIFF de varias páginas da varios cuadros.</summary>
    private static List<DecodedFrame> DecodeFrames(byte[] data, int number)
    {
        var frames = new List<DecodedFrame>();
        try
        {
            using var stream = new MemoryStream(data, writable: false);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            bool multiPage = decoder is TiffBitmapDecoder;
            foreach (BitmapFrame frame in decoder.Frames)
            {
                long pixels = (long)frame.PixelWidth * frame.PixelHeight;
                if (frame.PixelWidth <= 0 || frame.PixelHeight <= 0 || pixels > Limits.MaxImagePixels)
                {
                    throw new EngineException(WorkerErrorCode.InvalidRequest, $"La imagen {number + 1} es demasiado grande.");
                }
                var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                int stride = frame.PixelWidth * 4;
                var buffer = new byte[stride * frame.PixelHeight];
                bgra.CopyPixels(buffer, stride, 0);
                // Transparencia sobre fondo blanco (el PDF no la necesita y así se ve igual en todos los lectores).
                for (int i = 0; i < buffer.Length; i += 4)
                {
                    int alpha = buffer[i + 3];
                    if (alpha == 255) continue;
                    for (int k = 0; k < 3; k++) buffer[i + k] = (byte)((buffer[i + k] * alpha + 255 * (255 - alpha)) / 255);
                    buffer[i + 3] = 255;
                }
                frames.Add(new DecodedFrame(frame.PixelWidth, frame.PixelHeight, buffer, frame.DpiX, frame.DpiY));
                if (!multiPage || frames.Count >= Limits.MaxImagesPerPdf) break; // GIF animado: solo el primer cuadro
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or COMException or InvalidOperationException or OverflowException)
        {
            throw new EngineException(WorkerErrorCode.InvalidRequest, $"La imagen {number + 1} no se pudo leer (formato no admitido o archivo dañado).");
        }
        return frames;
    }

    private static unsafe void AddBitmapPage(IntPtr doc, int index, DecodedFrame frame, ImagesToPdfRequest request)
    {
        double w = frame.Width * PointsPerPixel(frame.DpiX), h = frame.Height * PointsPerPixel(frame.DpiY);
        var (pageW, pageH, x, y, dw, dh) = Layout(w, h, request);
        IntPtr page = FPDFPage_New(doc, index, pageW, pageH);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear la página.");
        IntPtr bitmap = IntPtr.Zero;
        try
        {
            fixed (byte* pixels = frame.Bgrx)
            {
                bitmap = FPDFBitmap_CreateEx(frame.Width, frame.Height, FPDFBitmap_BGRx, (IntPtr)pixels, frame.Width * 4);
                if (bitmap == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "Memoria insuficiente para la imagen.");
                IntPtr image = FPDFPageObj_NewImageObj(doc);
                if (image == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear la imagen.");
                IntPtr p = page;
                if (FPDFImageObj_SetBitmap(&p, 1, image, bitmap) == 0)
                {
                    FPDFPageObj_Destroy(image);
                    throw new EngineException(WorkerErrorCode.PageError, "No se pudo poner la imagen en la página.");
                }
                _ = FPDFImageObj_SetMatrix(image, dw, 0, 0, dh, x, y);
                FPDFPage_InsertObject(page, image);
            }
            if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo escribir la página.");
        }
        finally
        {
            if (bitmap != IntPtr.Zero) FPDFBitmap_Destroy(bitmap);
            FPDF_ClosePage(page);
        }
    }
}
