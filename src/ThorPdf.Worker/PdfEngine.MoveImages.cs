using ThorPdf.Core;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Editar → Imágenes: mover y cambiar el tamaño de las imágenes de una página. Solo las que están directamente en la
/// página (no las de un formulario XObject) y no las que la cubren casi entera (una página escaneada es una sola imagen
/// de fondo). El cambio queda pendiente hasta Guardar y se deshace como las ediciones de texto.
/// </summary>
internal sealed partial class PdfEngine
{
    public PageImageInfo[] GetImages(int pageIndex)
    {
        RequireDocument();
        RequirePage(pageIndex);
        var (page, owned) = ReadPage(pageIndex);
        try
        {
            return [.. MovableImages(page).Select(x => x.Info)];
        }
        finally
        {
            if (owned) FPDF_ClosePage(page);
        }
    }

    private List<(PageImageInfo Info, IntPtr Object)> MovableImages(IntPtr page)
    {
        var list = new List<(PageImageInfo, IntPtr)>();
        int count = Math.Min(FPDFPage_CountObjects(page), 200_000);
        for (int i = 0; i < count && list.Count < Limits.MaxTextBlocks; i++)
        {
            IntPtr obj = FPDFPage_GetObject(page, i);
            if (obj == IntPtr.Zero || FPDFPageObj_GetType(obj) != FPDF_PAGEOBJ_IMAGE) continue;
            if (FPDFPageObj_GetBounds(obj, out float l, out float b, out float r, out float t) == 0) continue;
            var n = VisibleBox(page, l, t, r, b);
            if (n.Width <= 0.002f || n.Height <= 0.002f) continue;
            if (n.Width * n.Height > 0.9f) continue; // fondo o página escaneada
            list.Add((new PageImageInfo(list.Count, n.X, n.Y, n.Width, n.Height, SeenAngle(page, obj), Opacity(page, obj)), obj));
        }
        return list;
    }

    /// <summary>La parte de un recuadro que queda dentro de la página, relativa a ella tal como se ve.</summary>
    private static (float X, float Y, float Width, float Height) VisibleBox(IntPtr page, double l, double t, double r, double b)
    {
        FPDF_PageToDevice(page, 0, 0, NormScale, NormScale, 0, l, t, out int x1, out int y1);
        FPDF_PageToDevice(page, 0, 0, NormScale, NormScale, 0, r, b, out int x2, out int y2);
        float left = Unit(Math.Min(x1, x2)), top = Unit(Math.Min(y1, y2));
        return (left, top, Unit(Math.Max(x1, x2)) - left, Unit(Math.Max(y1, y2)) - top);

        static float Unit(int at) => Math.Clamp(at / (float)NormScale, 0f, 1f);
    }

    public PlaceResult MoveImage(MoveImageRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        if (IsEncrypted) throw new EngineException(WorkerErrorCode.InvalidRequest, "Quite primero la protección del documento para modificarlo.");
        IntPtr page = EditPage(request.PageIndex);
        BeginStep(request.PageIndex);
        try
        {
            var images = MovableImages(page);
            if (request.Id >= images.Count || !Same(images[request.Id].Info, request.From))
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, "La página cambió mientras se movía la imagen. Vuelva a seleccionarla.");
            }
            IntPtr obj = images[request.Id].Object;
            if (FPDFPageObj_GetBounds(obj, out float l, out float b, out float r, out float t) == 0 || r - l <= 0 || t - b <= 0)
            {
                throw new EngineException(WorkerErrorCode.PageError, "No se pudo medir la imagen.");
            }

            // Destino en coordenadas de la página (las relativas son de la página tal como se ve).
            var (x1, y1) = ToPage(page, request.X, request.Y);
            var (x2, y2) = ToPage(page, request.X + request.W, request.Y + request.H);
            double L = Math.Min(x1, x2), R = Math.Max(x1, x2), B = Math.Min(y1, y2), T = Math.Max(y1, y2);
            // Desde su recuadro visible: si la imagen sale de la página, crece o se achica en la misma proporción que él.
            var (fx1, fy1) = ToPage(page, request.From.X, request.From.Y);
            var (fx2, fy2) = ToPage(page, request.From.X + request.From.W, request.From.Y + request.From.H);
            double fl = Math.Min(fx1, fx2), fb = Math.Min(fy1, fy2);
            double sx = (R - L) / Math.Abs(fx2 - fx1), sy = (T - B) / Math.Abs(fy2 - fy1);
            if (!double.IsFinite(sx) || !double.IsFinite(sy) || sx <= 0 || sy <= 0 || sx > 50 || sy > 50)
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, "Tamaño de imagen inválido.");
            }

            // Escalar desde su esquina y llevarla al destino: la imagen conserva su giro o inclinación propios.
            if (Math.Abs(request.W - request.From.W) < 1e-6f && Math.Abs(request.H - request.From.H) < 1e-6f)
            {
                // Solo se mueve: conserva su tamaño exacto, también si una parte queda fuera de la página (ahí el recuadro visible es más chico).
                TransformRecorded(obj, 1, 0, 0, 1, x1 - fx1, y1 - fy1);
            }
            else TransformRecorded(obj, sx, 0, 0, sy, L - fl * sx, B - fb * sy);

            // Lo que sigue debajo se acomoda: si solo cambió el tamaño (el borde de arriba quedó igual), sube o baja
            // lo mismo que cambió el borde de abajo; si se movió, se corre solo si quedaría encimado.
            int moved = 0;
            bool noRoom = false;
            if (request.PushBelow)
            {
                var exclude = new HashSet<IntPtr> { obj };
                if (Math.Abs(T - t) < 1.5)
                {
                    double delta = b - B; // > 0: creció hacia abajo
                    var below = ColumnBelow(page, Math.Min(l, L), Math.Max(r, R), b, exclude);
                    if (below.Count > 0 && Math.Abs(delta) > 0.5)
                    {
                        if (delta > 0 && below.Min(o => o.Bottom) - delta < ColumnBottomLimit(page, Math.Min(l, L), Math.Max(r, R), exclude)) noRoom = true;
                        else
                        {
                            foreach (var o in below) TransformRecorded(o.Object, 1, 0, 0, 1, 0, -delta);
                            moved = below.Count;
                        }
                    }
                }
                else
                {
                    (moved, noRoom) = MakeRoom(page, L, R, T, B, ImageSpacing(page), exclude);
                }
            }
            WriteStep(page);
            return new PlaceResult(true, moved, noRoom, UndoDepth: CommitStep());
        }
        catch
        {
            RollbackStep();
            throw;
        }
    }

    /// <summary>Quita una imagen de la página (pendiente hasta Guardar; se deshace como las demás ediciones).</summary>
    public bool DeleteImage(int pageIndex, PageImageInfo from)
    {
        RequireDocument();
        RequirePage(pageIndex);
        if (IsEncrypted) throw new EngineException(WorkerErrorCode.InvalidRequest, "Quite primero la protección del documento para modificarlo.");
        IntPtr page = EditPage(pageIndex);
        BeginStep(pageIndex);
        try
        {
            RemoveRecorded(page, FindImage(page, from));
            WriteStep(page);
            CommitStep();
            return true;
        }
        catch
        {
            RollbackStep();
            throw;
        }
    }

    /// <summary>
    /// Reemplaza una imagen por otra (JPEG tal cual; PNG, TIFF, WebP… con los códecs de Windows, aquí en el motor
    /// aislado). La nueva se ajusta sin deformarse y centrada en el recuadro de la anterior.
    /// </summary>
    public bool ReplaceImage(ReplaceImageRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        if (IsEncrypted) throw new EngineException(WorkerErrorCode.InvalidRequest, "Quite primero la protección del documento para modificarlo.");
        IntPtr page = EditPage(request.PageIndex);
        IntPtr image = IntPtr.Zero;
        BeginStep(request.PageIndex);
        try
        {
            IntPtr old = FindImage(page, request.From);
            if (FPDFPageObj_GetBounds(old, out float l, out float b, out float r, out float t) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo medir la imagen.");

            (image, double imageW, double imageH, int orientation, _) = NewImage(page, request.Data);

            // Sin deformar: la mayor que quepa en el recuadro anterior, centrada.
            double boxW = r - l, boxH = t - b;
            double scale = Math.Min(boxW / imageW, boxH / imageH);
            double w = imageW * scale, h = imageH * scale, x = l + (boxW - w) / 2, y = b + (boxH - h) / 2;
            var (ma, mb, mc, md, me, mf) = ImagePlacement.Matrix(orientation, x, y, w, h);

            _ = FPDFImageObj_SetMatrix(image, ma, mb, mc, md, me, mf);
            int index = RemoveRecorded(page, old);
            InsertRecorded(page, image, index); // en el mismo lugar del orden: lo que estaba encima sigue encima
            image = IntPtr.Zero; // ahora pertenece a la página
            WriteStep(page);
            CommitStep();
            return true;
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

    /// <summary>
    /// Crea (sin ponerlo en la página) el objeto de una imagen: un JPEG tal cual, sin volver a comprimirlo; PNG, TIFF,
    /// WebP… con los códecs de Windows. Devuelve su tamaño en píxeles ya girado según el EXIF, la orientación y los
    /// puntos por pulgada (0 si no los indica).
    /// </summary>
    private unsafe (IntPtr Image, double Width, double Height, int Orientation, double Dpi) NewImage(IntPtr page, byte[] data)
    {
        IntPtr image = FPDFPageObj_NewImageObj(_document);
        if (image == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear la imagen.");
        IntPtr bitmap = IntPtr.Zero;
        try
        {
            IntPtr p = page;
            if (JpegInfo.TryParse(data, out var jpeg) && jpeg.Components != 4)
            {
                s_jpeg = data;
                try
                {
                    var access = new FPDF_FILEACCESS { FileLength = (uint)data.Length, GetBlock = &ReadJpegBlock, Param = null };
                    if (FPDFImageObj_LoadJpegFileInline(&p, 1, image, &access) == 0) throw new EngineException(WorkerErrorCode.InvalidRequest, "La imagen no es un JPEG válido.");
                }
                finally
                {
                    s_jpeg = null;
                }
                var (w, h) = ImagePlacement.SwapsAxes(jpeg.Orientation) ? (jpeg.Height, jpeg.Width) : (jpeg.Width, jpeg.Height);
                return (image, w, h, jpeg.Orientation, 0);
            }
            var frame = DecodeFrames(data, 0)[0];
            fixed (byte* pixels = frame.Bgrx)
            {
                bitmap = FPDFBitmap_CreateEx(frame.Width, frame.Height, FPDFBitmap_BGRx, (IntPtr)pixels, frame.Width * 4);
                if (bitmap == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "Memoria insuficiente para la imagen.");
                if (FPDFImageObj_SetBitmap(&p, 1, image, bitmap) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo poner la imagen en la página.");
            }
            return (image, frame.Width, frame.Height, 1, frame.DpiX);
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

    private IntPtr FindImage(IntPtr page, PageImageInfo from)
    {
        var images = MovableImages(page);
        if (from.Id >= images.Count || !Same(images[from.Id].Info, from))
        {
            throw new EngineException(WorkerErrorCode.InvalidRequest, "La página cambió. Vuelva a seleccionar la imagen.");
        }
        return images[from.Id].Object;
    }


    private static bool Same(PageImageInfo a, PageImageInfo b) =>
        Math.Abs(a.X - b.X) < 0.002f && Math.Abs(a.Y - b.Y) < 0.002f && Math.Abs(a.W - b.W) < 0.002f && Math.Abs(a.H - b.H) < 0.002f;
}
