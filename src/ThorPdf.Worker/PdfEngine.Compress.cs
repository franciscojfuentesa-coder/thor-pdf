using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ThorPdf.Core;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Compresión: reconstruye el documento y recomprime las imágenes grandes a JPEG con la resolución y la
/// calidad pedidas. Cada página modificada se compara visualmente con la original; si difiere más de lo
/// que explica la recompresión (p. ej. una imagen con transparencia), esa página vuelve a su versión original.
/// </summary>
internal sealed partial class PdfEngine
{
    /// <summary>Imágenes con menos datos que esto no compensan el riesgo de tocarlas.</summary>
    private const int MinImageBytes = 16 * 1024;

    /// <summary>Diferencia media máxima (0–255) aceptada en cualquier zona de 32×32 píxeles de la vista previa.</summary>
    private const double MaxTileDifference = 28;

    /// <summary>
    /// Lo mismo, pero sin valor absoluto: comprimir deja puntos más claros y más oscuros que se compensan. Si toda una zona se aclara o se oscurece, se
    /// perdió otra cosa, como una transparencia o un perfil de color.
    /// </summary>
    private const double MaxTileShift = 6;

    public unsafe CompressResult Compress(CompressRequest request)
    {
        RequireDocument();
        RequireAssemblyAllowed(_document);
        PurgeAnnotations();
        OwnObjects();

        IntPtr dest = FPDF_CreateNewDocument();
        if (dest == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear el documento nuevo.");
        try
        {
            int[] all = Enumerable.Range(0, _pageCount).ToArray();
            fixed (int* p = all)
            {
                if (FPDF_ImportPagesByIndex(dest, _document, p, (uint)all.Length, 0) == 0)
                {
                    throw new EngineException(WorkerErrorCode.PageError, "PDFium no pudo copiar las páginas.");
                }
            }

            // 1.ª pasada: imágenes compartidas entre páginas (logos, fondos). Reemplazarlas en cada página
            // crearía una copia por página, así que se dejan como están.
            var uses = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < _pageCount; i++)
            {
                foreach (var key in ForEachImage(dest, i, (page, obj) => ImageKey(obj)).Distinct())
                {
                    if (key is not null) uses[key] = uses.GetValueOrDefault(key) + 1;
                }
            }

            // 2.ª pasada: recomprimir.
            int images = 0;
            var modified = new List<int>();
            for (int i = 0; i < _pageCount; i++)
            {
                IntPtr page = FPDF_LoadPage(dest, i);
                if (page == IntPtr.Zero) continue;
                int changedHere = 0;
                try
                {
                    int count = FPDFPage_CountObjects(page);
                    for (int k = 0; k < count; k++)
                    {
                        IntPtr obj = FPDFPage_GetObject(page, k);
                        if (obj == IntPtr.Zero || FPDFPageObj_GetType(obj) != FPDF_PAGEOBJ_IMAGE) continue;
                        string? key = ImageKey(obj);
                        if (key is null || uses.GetValueOrDefault(key) > 1) continue;
                        if (TryRecompress(dest, page, obj, request)) changedHere++;
                    }
                    if (changedHere > 0 && FPDFPage_GenerateContent(page) != 0)
                    {
                        images += changedHere;
                        modified.Add(i);
                    }
                }
                finally
                {
                    FPDF_ClosePage(page);
                }
            }

            // Verificación visual de las páginas modificadas.
            int reverted = 0;
            foreach (int i in modified)
            {
                if (LooksDifferent(_document, dest, i))
                {
                    FPDFPage_Delete(dest, i);
                    int index = i;
                    if (FPDF_ImportPagesByIndex(dest, _document, &index, 1, i) == 0)
                    {
                        throw new EngineException(WorkerErrorCode.PageError, $"No se pudo restaurar la página {i + 1}.");
                    }
                    reverted++;
                }
            }

            // PDFium guarda también los objetos que quedaron sin uso (las imágenes reemplazadas). Copiar las
            // páginas a un documento limpio deja solo lo que se usa; sin este paso el archivo no se reduce.
            IntPtr clean = FPDF_CreateNewDocument();
            if (clean == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear el documento nuevo.");
            try
            {
                fixed (int* p = all)
                {
                    if (FPDF_ImportPagesByIndex(clean, dest, p, (uint)all.Length, 0) == 0)
                    {
                        throw new EngineException(WorkerErrorCode.PageError, "PDFium no pudo copiar las páginas.");
                    }
                }
                var picks = all.Select(i => new PagePick(0, i, 0)).ToArray();
                byte[] pdf = WithOutlineAndInfo(Save(clean), picks);
                return new CompressResult(images, reverted, pdf);
            }
            finally
            {
                FPDF_CloseDocument(clean);
            }
        }
        finally
        {
            FPDF_CloseDocument(dest);
        }
    }

    private static List<T> ForEachImage<T>(IntPtr document, int pageIndex, Func<IntPtr, IntPtr, T> action)
    {
        var results = new List<T>();
        IntPtr page = FPDF_LoadPage(document, pageIndex);
        if (page == IntPtr.Zero) return results;
        try
        {
            int count = FPDFPage_CountObjects(page);
            for (int k = 0; k < count; k++)
            {
                IntPtr obj = FPDFPage_GetObject(page, k);
                if (obj != IntPtr.Zero && FPDFPageObj_GetType(obj) == FPDF_PAGEOBJ_IMAGE) results.Add(action(page, obj));
            }
        }
        finally
        {
            FPDF_ClosePage(page);
        }
        return results;
    }

    /// <summary>Huella de los datos de la imagen (para detectar la misma imagen en varias páginas); null si es pequeña.</summary>
    private static string? ImageKey(IntPtr obj)
    {
        uint length = FPDFImageObj_GetImageDataRaw(obj, IntPtr.Zero, 0);
        if (length < MinImageBytes || length > Limits.MaxDocumentBytes) return null;
        byte[] data = new byte[length];
        unsafe
        {
            fixed (byte* p = data)
            {
                if (FPDFImageObj_GetImageDataRaw(obj, (IntPtr)p, length) != length) return null;
            }
        }
        return $"{length}:{Convert.ToHexString(SHA256.HashData(data))}";
    }

    private static string LastFilter(IntPtr obj)
    {
        int count = FPDFImageObj_GetImageFilterCount(obj);
        if (count <= 0) return "";
        return ReadAscii((buf, len) => FPDFImageObj_GetImageFilter(obj, count - 1, buf, len));
    }

    /// <summary>
    /// La imagen lleva su propia máscara de transparencia. PDFium no lo dice, y al reemplazar los datos la máscara se pierde. Se dibuja sola y se mira
    /// si queda algún punto transparente lejos del borde. Inclinada no se puede saber así: queda la comparación de la página.
    /// </summary>
    private static unsafe bool HasMask(IntPtr document, IntPtr page, IntPtr obj)
    {
        if (FPDFPageObj_GetMatrix(obj, out var m) == 0) return true;
        if (Math.Min(Math.Abs(m.A) + Math.Abs(m.D), Math.Abs(m.B) + Math.Abs(m.C)) > 0.01) return false;
        if (FPDFPageObj_HasTransparency(obj) != 0) return false; // la transparencia general es del objeto, no de los datos: se conserva
        IntPtr bitmap = FPDFImageObj_GetRenderedBitmap(document, page, obj);
        if (bitmap == IntPtr.Zero) return false;
        try
        {
            if (FPDFBitmap_GetFormat(bitmap) != FPDFBitmap_BGRA) return false;
            const int Edge = 2;
            int width = FPDFBitmap_GetWidth(bitmap), height = FPDFBitmap_GetHeight(bitmap), stride = FPDFBitmap_GetStride(bitmap);
            byte* pixels = (byte*)FPDFBitmap_GetBuffer(bitmap);
            for (int y = Edge; y < height - Edge; y++)
            {
                for (int x = Edge; x < width - Edge; x++)
                {
                    if (pixels[(long)y * stride + x * 4 + 3] < 250) return true;
                }
            }
            return false;
        }
        finally
        {
            FPDFBitmap_Destroy(bitmap);
        }
    }

    private static unsafe bool TryRecompress(IntPtr document, IntPtr page, IntPtr obj, CompressRequest request)
    {
        if (FPDFImageObj_GetImageMetadata(obj, page, out var meta) == 0) return false;
        if (meta.BitsPerPixel < 8 || meta.Width < 64 || meta.Height < 64) return false; // blanco y negro o diminuta
        float dpi = Math.Max(meta.HorizontalDpi, meta.VerticalDpi);
        if (!float.IsFinite(dpi) || dpi <= 0) return false;

        string filter = LastFilter(obj);
        if (filter is "JBIG2Decode" or "CCITTFaxDecode") return false;
        double scale = Math.Min(1.0, request.MaxDpi / dpi);
        bool alreadyLossy = filter is "DCTDecode" or "JPXDecode";
        if (alreadyLossy && scale > 0.9) return false; // ya es JPEG con resolución razonable

        uint rawLength = FPDFImageObj_GetImageDataRaw(obj, IntPtr.Zero, 0);
        if (rawLength < MinImageBytes || HasMask(document, page, obj)) return false;

        IntPtr bitmap = FPDFImageObj_GetBitmap(obj);
        if (bitmap == IntPtr.Zero) return false;
        byte[] pixels;
        int width, height, channels;
        try
        {
            int format = FPDFBitmap_GetFormat(bitmap);
            if (format == FPDFBitmap_BGRA) return false; // con transparencia
            width = FPDFBitmap_GetWidth(bitmap);
            height = FPDFBitmap_GetHeight(bitmap);
            int stride = FPDFBitmap_GetStride(bitmap);
            byte* src = (byte*)FPDFBitmap_GetBuffer(bitmap);
            if (width < 1 || height < 1 || src == null || (long)width * height > Limits.MaxBitmapPixels) return false;
            int bytesPerPixel = format switch { FPDFBitmap_Gray => 1, FPDFBitmap_BGR => 3, FPDFBitmap_BGRx => 4, _ => 0 };
            if (bytesPerPixel == 0 || stride < width * bytesPerPixel) return false;

            channels = bytesPerPixel == 1 ? 1 : 3;
            pixels = new byte[width * height * channels];
            for (int y = 0; y < height; y++)
            {
                byte* row = src + (long)y * stride;
                int o = y * width * channels;
                if (channels == 1)
                {
                    new ReadOnlySpan<byte>(row, width).CopyTo(pixels.AsSpan(o));
                }
                else
                {
                    for (int x = 0; x < width; x++)
                    {
                        byte* px = row + x * bytesPerPixel;
                        pixels[o++] = px[2];
                        pixels[o++] = px[1];
                        pixels[o++] = px[0];
                    }
                }
            }
        }
        finally
        {
            FPDFBitmap_Destroy(bitmap);
        }

        int newWidth = Math.Max(1, (int)Math.Round(width * scale));
        int newHeight = Math.Max(1, (int)Math.Round(height * scale));
        if (newWidth < width || newHeight < height)
        {
            pixels = Resample.Downscale(pixels, width, height, channels, newWidth, newHeight);
            width = newWidth;
            height = newHeight;
        }

        byte[] jpeg = JpegEncoder.Encode(pixels, width, height, channels, request.Quality);
        if (jpeg.Length > rawLength * 0.9) return false; // no compensa

        s_jpeg = jpeg;
        try
        {
            var access = new FPDF_FILEACCESS { FileLength = (uint)jpeg.Length, GetBlock = &ReadJpegBlock, Param = null };
            IntPtr p = page;
            return FPDFImageObj_LoadJpegFileInline(&p, 1, obj, &access) != 0;
        }
        finally
        {
            s_jpeg = null;
        }
    }

    private static byte[]? s_jpeg;

    [UnmanagedCallersOnly]
    private static unsafe int ReadJpegBlock(void* param, uint position, byte* buffer, uint size)
    {
        var data = s_jpeg;
        if (data is null || (ulong)position + size > (ulong)data.Length) return 0;
        new ReadOnlySpan<byte>(data, (int)position, (int)size).CopyTo(new Span<byte>(buffer, (int)size));
        return 1;
    }

    /// <summary>Compara la página original y la nueva en una vista previa pequeña, por zonas de 32×32.</summary>
    private static bool LooksDifferent(IntPtr original, IntPtr result, int pageIndex)
    {
        if (FPDF_GetPageSizeByIndex(original, pageIndex, out double w, out double h) == 0 || w <= 0 || h <= 0) return true;
        double s = 400 / Math.Max(w, h);
        int pw = Math.Max(8, (int)(w * s)), ph = Math.Max(8, (int)(h * s));
        var request = new RenderPageRequest(pageIndex, pw, ph, 0);
        byte[] a = Render(original, request);
        byte[] b = Render(result, request);
        int offset = MessageCodec.PageBitmapHeaderSize;
        const int Tile = 32;
        for (int ty = 0; ty < ph; ty += Tile)
        {
            for (int tx = 0; tx < pw; tx += Tile)
            {
                long sum = 0, red = 0, green = 0, blue = 0;
                int n = 0;
                for (int y = ty; y < Math.Min(ph, ty + Tile); y++)
                {
                    int row = offset + y * pw * 4;
                    for (int x = tx; x < Math.Min(pw, tx + Tile); x++)
                    {
                        int i = row + x * 4;
                        int db = a[i] - b[i], dg = a[i + 1] - b[i + 1], dr = a[i + 2] - b[i + 2];
                        sum += Math.Abs(db) + Math.Abs(dg) + Math.Abs(dr);
                        (blue, green, red) = (blue + db, green + dg, red + dr);
                        n++;
                    }
                }
                if (n == 0) continue;
                double shift = (double)Math.Max(Math.Abs(red), Math.Max(Math.Abs(green), Math.Abs(blue))) / n;
                if ((double)sum / n / 3 > MaxTileDifference || shift > MaxTileShift) return true;
            }
        }
        return false;
    }
}
