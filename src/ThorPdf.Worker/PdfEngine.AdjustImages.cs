using System.IO.Compression;
using ThorPdf.Core;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Editar → Imágenes: girar, recortar, hacer transparente y copiar una imagen a otro documento. Lo demás de la página no se mueve, y cada cambio se
/// deshace como los de <see cref="PdfEngine.MoveImage"/>.
/// </summary>
internal sealed partial class PdfEngine
{
    /// <summary>Calidad del JPEG al recortar: la imagen ya tenía pérdida, y guardarla sin ella multiplicaría el tamaño del archivo.</summary>
    private const int CroppedQuality = 95;

    /// <summary>
    /// PDFium solo dice la transparencia de una imagen si se la puso THOR en esta sesión. La que ya venía en el archivo se averigua dibujándola: es la de
    /// su punto menos transparente.
    /// </summary>
    private unsafe float Opacity(IntPtr page, IntPtr obj)
    {
        if (FPDFPageObj_GetFillColor(obj, out _, out _, out _, out uint alpha) != 0) return Math.Min(alpha, 255) / 255f;
        if (FPDFPageObj_HasTransparency(obj) == 0) return 1;
        IntPtr bitmap = FPDFImageObj_GetRenderedBitmap(_document, page, obj);
        if (bitmap == IntPtr.Zero) return 1;
        try
        {
            if (FPDFBitmap_GetFormat(bitmap) != FPDFBitmap_BGRA) return 1;
            int width = FPDFBitmap_GetWidth(bitmap), height = FPDFBitmap_GetHeight(bitmap), stride = FPDFBitmap_GetStride(bitmap), most = 0;
            byte* pixels = (byte*)FPDFBitmap_GetBuffer(bitmap);
            for (int y = 0; y < height && most < 255; y++)
            {
                for (int x = 0; x < width; x++) most = Math.Max(most, pixels[(long)y * stride + x * 4 + 3]);
            }
            return most / 255f;
        }
        finally
        {
            FPDFBitmap_Destroy(bitmap);
        }
    }

    private static void SetAlpha(IntPtr obj, uint alpha)
    {
        // Solo cuenta la transparencia: una imagen no usa el color, salvo las de un solo color, que conservan el suyo.
        if (FPDFPageObj_GetFillColor(obj, out uint r, out uint g, out uint b, out _) == 0) (r, g, b) = (0, 0, 0);
        if (FPDFPageObj_SetFillColor(obj, r, g, b, alpha) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo cambiar la transparencia de la imagen.");
    }

    /// <summary>Giro propio de la imagen tal como se ve, contando el de la página: grados, como las agujas del reloj, de −180 a 180.</summary>
    private static float SeenAngle(IntPtr page, IntPtr obj)
    {
        if (FPDFPageObj_GetMatrix(obj, out var m) == 0) return 0;
        double degrees = -Math.Atan2(m.B, m.A) * 180 / Math.PI + FPDFPage_GetRotation(page) * 90;
        degrees -= 360 * Math.Round(degrees / 360);
        return double.IsFinite(degrees) ? (float)Math.Clamp(Math.Round(degrees, 2), -180, 180) : 0;
    }

    public PlaceResult AdjustImage(AdjustImageRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        if (IsEncrypted) throw new EngineException(WorkerErrorCode.InvalidRequest, "Quite primero la protección del documento para modificarlo.");
        IntPtr page = EditPage(request.PageIndex);
        BeginStep(request.PageIndex);
        try
        {
            IntPtr obj = FindImage(page, request.From);
            if (request.Left + request.Top + request.Right + request.Bottom > 0) obj = Crop(page, obj, request);
            if (request.Opacity >= 0)
            {
                if (!_step!.Inserted.Contains(obj)) _step.Opacities.Add((obj, (uint)Math.Round(Opacity(page, obj) * 255)));
                SetAlpha(obj, (uint)Math.Round(request.Opacity * 255));
            }
            if (request.Turn != 0)
            {
                if (FPDFPageObj_GetBounds(obj, out float l, out float b, out float r, out float t) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo medir la imagen.");
                // Exacto en los giros de 90°: el seno y el coseno calculados dejarían una inclinación mínima.
                double radians = -request.Turn * Math.PI / 180, cos = Math.Round(Math.Cos(radians), 9), sin = Math.Round(Math.Sin(radians), 9), x = (l + r) / 2, y = (b + t) / 2;
                TransformRecorded(obj, cos, sin, -sin, cos, x - x * cos + y * sin, y - x * sin - y * cos);
            }
            WriteStep(page);
            return new PlaceResult(true, UndoDepth: CommitStep());
        }
        catch
        {
            RollbackStep();
            throw;
        }
    }

    /// <summary>
    /// Pone en su lugar otra imagen con solo la parte elegida, sin moverla ni cambiarle la escala. El corte va por píxeles enteros. La original puede
    /// seguir dentro del archivo hasta que se escriba de nuevo: no sirve para ocultar información.
    /// </summary>
    private unsafe IntPtr Crop(IntPtr page, IntPtr old, AdjustImageRequest request)
    {
        if (FPDFPageObj_GetMatrix(old, out var m) == 0 || FPDFPageObj_GetBounds(old, out float l, out float b, out float r, out float t) == 0)
        {
            throw new EngineException(WorkerErrorCode.PageError, "No se pudo medir la imagen.");
        }
        double size = Math.Abs(m.A) + Math.Abs(m.B) + Math.Abs(m.C) + Math.Abs(m.D);
        bool upright = Math.Abs(m.B) + Math.Abs(m.C) < size * 1e-3, turned = Math.Abs(m.A) + Math.Abs(m.D) < size * 1e-3;
        if (!upright && !turned) throw new EngineException(WorkerErrorCode.InvalidRequest, "La imagen está inclinada. Enderécela (giro 0) para recortarla.");

        // El recorte tal como se ve → la página → el cuadrado de la imagen (0 a 1, con el eje Y hacia arriba).
        var box = request.From;
        var (px1, py1) = ToPage(page, box.X + box.W * request.Left, box.Y + box.H * request.Top);
        var (px2, py2) = ToPage(page, box.X + box.W * (1 - request.Right), box.Y + box.H * (1 - request.Bottom));
        double det = (double)m.A * m.D - (double)m.B * m.C;
        (double U, double V) Inside(double x, double y) => (((x - m.E) * m.D - (y - m.F) * m.C) / det, ((y - m.F) * m.A - (x - m.E) * m.B) / det);
        var (u1, v1) = Inside(px1, py1);
        var (u2, v2) = Inside(px2, py2);

        var (width, height, pixels, opaque) = ReadPixels(page, old);
        int left = Edge(Math.Min(u1, u2), width), right = Edge(Math.Max(u1, u2), width), top = Edge(1 - Math.Max(v1, v2), height), bottom = Edge(1 - Math.Min(v1, v2), height);
        int w = right - left, h = bottom - top;
        if (w < 1 || h < 1) throw new EngineException(WorkerErrorCode.InvalidRequest, "Ese recorte no deja nada de la imagen.");
        var part = GC.AllocateUninitializedArray<byte>(checked(w * h * 4));
        for (int y = 0; y < h; y++) pixels.AsSpan(((top + y) * width + left) * 4, w * 4).CopyTo(part.AsSpan(y * w * 4));

        IntPtr image = NewFromPixels(page, part, w, h, opaque, opaque && LastFilter(old) is "DCTDecode" or "JPXDecode");
        try
        {
            // La matriz de la original aplicada a la parte que queda.
            double u = (double)left / width, v = 1 - (double)bottom / height, su = (double)w / width, sv = (double)h / height;
            _ = FPDFImageObj_SetMatrix(image, m.A * su, m.B * su, m.C * sv, m.D * sv, m.A * u + m.C * v + m.E, m.B * u + m.D * v + m.F);
            if (Opacity(page, old) is < 1 and var opacity) SetAlpha(image, (uint)Math.Round(opacity * 255));
            InsertRecorded(page, image, RemoveRecorded(page, old));
            return image;
        }
        catch when (_step?.Inserted.Contains(image) != true)
        {
            FPDFPageObj_Destroy(image);
            throw;
        }

        static int Edge(double at, int pixels) => (int)Math.Round(Math.Clamp(at, 0, 1) * pixels);
    }

    /// <summary>Los píxeles de una imagen, BGRA y a su tamaño real, ya con su máscara de transparencia. No incluye la transparencia puesta en la página.</summary>
    private unsafe (int Width, int Height, byte[] Pixels, bool Opaque) ReadPixels(IntPtr page, IntPtr obj)
    {
        if (FPDFImageObj_GetImagePixelSize(obj, out uint width, out uint height) == 0 || width == 0 || height == 0) throw Unreadable();
        if (width > Limits.MaxImageSide || height > Limits.MaxImageSide || (long)width * height > Limits.MaxBitmapPixels)
        {
            throw new EngineException(WorkerErrorCode.InvalidRequest, "La imagen es demasiado grande para esto.");
        }
        if (FPDFPageObj_GetMatrix(obj, out var matrix) == 0) throw Unreadable();
        uint alpha = (uint)Math.Round(Opacity(page, obj) * 255);
        IntPtr bitmap;
        try
        {
            // PDFium la dibuja del tamaño que diga su matriz: se le pone un momento la de un punto por píxel.
            _ = FPDFPageObj_SetMatrix(obj, new FS_MATRIX { A = width, D = height });
            if (alpha != 255) SetAlpha(obj, 255);
            bitmap = FPDFImageObj_GetRenderedBitmap(_document, page, obj);
        }
        finally
        {
            _ = FPDFPageObj_SetMatrix(obj, matrix);
            if (alpha != 255) SetAlpha(obj, alpha);
        }
        if (bitmap == IntPtr.Zero) throw Unreadable();
        try
        {
            int w = FPDFBitmap_GetWidth(bitmap), h = FPDFBitmap_GetHeight(bitmap), stride = FPDFBitmap_GetStride(bitmap), format = FPDFBitmap_GetFormat(bitmap);
            byte* from = (byte*)FPDFBitmap_GetBuffer(bitmap);
            if (w != width || h != height || from == null || stride < w * 4 || format is not (FPDFBitmap_BGRA or FPDFBitmap_BGRx)) throw Unreadable();
            var pixels = GC.AllocateUninitializedArray<byte>(checked(w * h * 4));
            bool opaque = true;
            for (int y = 0; y < h; y++)
            {
                var row = pixels.AsSpan(y * w * 4, w * 4);
                new ReadOnlySpan<byte>(from + (long)y * stride, w * 4).CopyTo(row);
                for (int x = 3; x < row.Length; x += 4)
                {
                    if (format == FPDFBitmap_BGRx) row[x] = 255;
                    else if (row[x] != 255) opaque = false;
                }
            }
            return (w, h, pixels, opaque);
        }
        finally
        {
            FPDFBitmap_Destroy(bitmap);
        }

        static EngineException Unreadable() => new(WorkerErrorCode.PageError, "No se pudo leer la imagen.");
    }

    /// <summary>Crea la imagen (sin ponerla en la página) desde sus píxeles BGRA: sin pérdida o, si <paramref name="lossy"/>, en JPEG.</summary>
    private unsafe IntPtr NewFromPixels(IntPtr page, byte[] pixels, int width, int height, bool opaque, bool lossy)
    {
        IntPtr image = FPDFPageObj_NewImageObj(_document), bitmap = IntPtr.Zero;
        if (image == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear la imagen.");
        try
        {
            if (lossy)
            {
                var rgb = GC.AllocateUninitializedArray<byte>(checked(width * height * 3));
                for (int i = 0, o = 0; o < rgb.Length; i += 4, o += 3) (rgb[o], rgb[o + 1], rgb[o + 2]) = (pixels[i + 2], pixels[i + 1], pixels[i]);
                LoadJpeg(page, image, JpegEncoder.Encode(rgb, width, height, 3, CroppedQuality));
                return image;
            }
            fixed (byte* p = pixels)
            {
                bitmap = FPDFBitmap_CreateEx(width, height, opaque ? FPDFBitmap_BGRx : FPDFBitmap_BGRA, (IntPtr)p, width * 4);
                if (bitmap == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "Memoria insuficiente para la imagen.");
                if (FPDFImageObj_SetBitmap(&page, 1, image, bitmap) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo poner la imagen en la página.");
            }
            return image;
        }
        catch
        {
            FPDFPageObj_Destroy(image);
            throw;
        }
        finally
        {
            if (bitmap != IntPtr.Zero) FPDFBitmap_Destroy(bitmap);
        }
    }

    private static unsafe void LoadJpeg(IntPtr page, IntPtr image, byte[] data)
    {
        s_jpeg = data;
        try
        {
            var access = new FPDF_FILEACCESS { FileLength = (uint)data.Length, GetBlock = &ReadJpegBlock, Param = null };
            if (FPDFImageObj_LoadJpegFileInline(&page, 1, image, &access) == 0) throw new EngineException(WorkerErrorCode.InvalidRequest, "La imagen no es un JPEG válido.");
        }
        finally
        {
            s_jpeg = null;
        }
    }

    // ---------------------------------------------------------------- Copiar entre documentos

    /// <summary>
    /// Los datos de una imagen, sin nada que apunte al documento de origen. Un JPEG común va tal cual, sin perder calidad; las demás, como píxeles.
    /// </summary>
    public ImageContent GetImageContent(int pageIndex, PageImageInfo from)
    {
        RequireDocument();
        RequirePage(pageIndex);
        const uint Copy = 1 << 4;
        if ((FPDF_GetDocPermissions(_document) & Copy) == 0) throw new EngineException(WorkerErrorCode.InvalidRequest, "El autor de este PDF no permite copiar su contenido.");
        var (page, owned) = ReadPage(pageIndex);
        try
        {
            IntPtr obj = FindImage(page, from);
            if (FPDFPageObj_GetMatrix(obj, out var m) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo medir la imagen.");
            var (cos, sin) = Seen(page);
            var (width, height, pixels, opaque) = ReadPixels(page, obj);
            byte[]? data = opaque ? PlainJpeg(page, obj, pixels) : null;
            bool jpeg = data is not null;
            if (data is null)
            {
                using var packed = new MemoryStream();
                using (var zlib = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true)) zlib.Write(pixels);
                data = packed.ToArray();
            }
            if (data.Length > Limits.MaxImageBytes) throw new EngineException(WorkerErrorCode.InvalidRequest, "La imagen es demasiado grande para esto.");
            return new ImageContent(jpeg, width, height, data,
                (float)(m.A * cos + m.B * sin), (float)(m.B * cos - m.A * sin), (float)(m.C * cos + m.D * sin), (float)(m.D * cos - m.C * sin), Opacity(page, obj));
        }
        finally
        {
            if (owned) FPDF_ClosePage(page);
        }
    }

    /// <summary>Coseno y seno del giro de la página: lleva una dirección del PDF a como se ve, girando a favor de las agujas del reloj.</summary>
    private static (int Cos, int Sin) Seen(IntPtr page) => (FPDFPage_GetRotation(page) & 3) switch { 1 => (0, 1), 2 => (-1, 0), 3 => (0, -1), _ => (1, 0) };

    /// <summary>
    /// El JPEG original, solo si por sí mismo se ve como la imagen del documento: el PDF puede agregarle por fuera otros colores, y se perderían.
    /// </summary>
    private byte[]? PlainJpeg(IntPtr page, IntPtr obj, byte[] pixels)
    {
        if (FPDFImageObj_GetImageFilterCount(obj) != 1 || LastFilter(obj) != "DCTDecode") return null;
        uint length = FPDFImageObj_GetImageDataRaw(obj, IntPtr.Zero, 0);
        if (length == 0 || length > Limits.MaxImageBytes) return null;
        var data = new byte[length];
        unsafe
        {
            fixed (byte* p = data) { if (FPDFImageObj_GetImageDataRaw(obj, (IntPtr)p, length) != length) return null; }
        }
        if (!JpegInfo.TryParse(data, out var info) || info.Components is not (1 or 3) || info.Orientation > 1) return null;
        IntPtr alone = FPDFPageObj_NewImageObj(_document);
        if (alone == IntPtr.Zero) return null;
        try
        {
            LoadJpeg(page, alone, data);
            var (_, _, same, _) = ReadPixels(page, alone);
            if (same.Length != pixels.Length) return null;
            long difference = 0;
            for (int i = 0; i < same.Length; i++) difference += Math.Abs(same[i] - pixels[i]);
            return difference <= same.Length / 2 ? data : null; // medio punto de 255 en promedio
        }
        catch (EngineException)
        {
            return null;
        }
        finally
        {
            FPDFPageObj_Destroy(alone);
        }
    }

    /// <summary>Pone una imagen copiada, encima de todo y sin correr nada, con el tamaño y el giro con que se veía.</summary>
    public PlaceResult PasteImage(PasteImageRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        if (IsEncrypted) throw new EngineException(WorkerErrorCode.InvalidRequest, "Quite primero la protección del documento para modificarlo.");
        IntPtr page = EditPage(request.PageIndex), image = IntPtr.Zero;
        BeginStep(request.PageIndex);
        try
        {
            var copied = request.Image;
            if (copied.IsJpeg)
            {
                if (!JpegInfo.TryParse(copied.Data, out var info) || info.Components is not (1 or 3)) throw new EngineException(WorkerErrorCode.InvalidRequest, "La imagen no es un JPEG válido.");
                image = FPDFPageObj_NewImageObj(_document);
                if (image == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear la imagen.");
                LoadJpeg(page, image, copied.Data);
            }
            else
            {
                var pixels = Unpack(copied);
                bool opaque = true;
                for (int i = 3; i < pixels.Length && opaque; i += 4) opaque = pixels[i] == 255;
                image = NewFromPixels(page, pixels, copied.Width, copied.Height, opaque, lossy: false);
            }

            // Como se veía allá → como corresponde en esta página, que puede estar girada.
            var (cos, sin) = Seen(page);
            double a = copied.A * cos - copied.B * sin, b = copied.B * cos + copied.A * sin, c = copied.C * cos - copied.D * sin, d = copied.D * cos + copied.C * sin;
            var (x1, y1) = ToPage(page, 0, 0);
            var (x2, y2) = ToPage(page, 1, 1);
            double w = Math.Abs(a) + Math.Abs(c), h = Math.Abs(b) + Math.Abs(d);
            double pageW = Math.Abs(x2 - x1), pageH = Math.Abs(y2 - y1), scale = Math.Min(1, 0.9 * Math.Min(pageW / w, pageH / h));
            bool shrunk = scale < 1;
            (a, b, c, d, w, h) = (a * scale, b * scale, c * scale, d * scale, w * scale, h * scale);
            var (x, y) = ToPage(page, request.X, request.Y);
            double centerX = Math.Clamp(x, Math.Min(x1, x2) + w / 2, Math.Max(x1, x2) - w / 2), centerY = Math.Clamp(y, Math.Min(y1, y2) + h / 2, Math.Max(y1, y2) - h / 2);
            _ = FPDFImageObj_SetMatrix(image, a, b, c, d, centerX - (a + c) / 2, centerY - (b + d) / 2);
            if (copied.Opacity < 1) SetAlpha(image, (uint)Math.Round(copied.Opacity * 255));
            InsertRecorded(page, image);
            image = IntPtr.Zero; // ahora pertenece a la página
            WriteStep(page);
            return new PlaceResult(true, Shrunk: shrunk, UndoDepth: CommitStep());
        }
        catch
        {
            RollbackStep();
            throw;
        }
        finally
        {
            if (image != IntPtr.Zero) FPDFPageObj_Destroy(image);
        }
    }

    /// <summary>Los píxeles de una imagen copiada: tienen que ser exactamente los que dice medir.</summary>
    private static byte[] Unpack(ImageContent image)
    {
        var pixels = GC.AllocateUninitializedArray<byte>(checked(image.Width * image.Height * 4));
        try
        {
            using var zlib = new ZLibStream(new MemoryStream(image.Data), CompressionMode.Decompress);
            zlib.ReadExactly(pixels);
            if (zlib.ReadByte() == -1) return pixels;
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            // se informa abajo
        }
        throw new EngineException(WorkerErrorCode.InvalidRequest, "La imagen copiada está dañada.");
    }
}
