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
        IntPtr page = FPDF_LoadPage(_document, pageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {pageIndex + 1}.");
        try
        {
            return [.. MovableImages(page).Select(x => x.Info)];
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    private static List<(PageImageInfo Info, IntPtr Object)> MovableImages(IntPtr page)
    {
        var list = new List<(PageImageInfo, IntPtr)>();
        int count = Math.Min(FPDFPage_CountObjects(page), 200_000);
        for (int i = 0; i < count && list.Count < Limits.MaxTextBlocks; i++)
        {
            IntPtr obj = FPDFPage_GetObject(page, i);
            if (obj == IntPtr.Zero || FPDFPageObj_GetType(obj) != FPDF_PAGEOBJ_IMAGE) continue;
            if (FPDFPageObj_GetBounds(obj, out float l, out float b, out float r, out float t) == 0) continue;
            var n = Normalize(page, l, t, r, b, 0);
            if (n.Width <= 0.002f || n.Height <= 0.002f) continue;
            if (n.Width * n.Height > 0.9f) continue; // fondo o página escaneada
            list.Add((new PageImageInfo(list.Count, n.X, n.Y, n.Width, n.Height), obj));
        }
        return list;
    }

    public PlaceResult MoveImage(MoveImageRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        if (IsEncrypted) throw new EngineException(WorkerErrorCode.InvalidRequest, "Quite primero la protección del documento para modificarlo.");
        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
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
            double sx = (R - L) / (r - l), sy = (T - B) / (t - b);
            if (!double.IsFinite(sx) || !double.IsFinite(sy) || sx <= 0 || sy <= 0 || sx > 50 || sy > 50)
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, "Tamaño de imagen inválido.");
            }

            bool undoable = SnapshotIfSmall();

            // Escalar desde su esquina y llevarla al destino: la imagen conserva su giro o inclinación propios.
            FPDFPageObj_Transform(obj, sx, 0, 0, sy, L - l * sx, B - b * sy);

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
                        if (delta > 0 && below.Min(o => o.Bottom) - delta < PageBottomLimit(page)) noRoom = true;
                        else
                        {
                            foreach (var o in below) FPDFPageObj_Transform(o.Object, 1, 0, 0, 1, 0, -delta);
                            moved = below.Count;
                        }
                    }
                }
                else
                {
                    (moved, noRoom) = MakeRoom(page, L, R, T, B, ImageSpacing(page), exclude);
                }
            }
            if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo guardar el cambio en la página.");
            return new PlaceResult(undoable, moved, noRoom, UndoDepth: UndoDepth);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    /// <summary>Quita una imagen de la página (pendiente hasta Guardar; se deshace como las demás ediciones).</summary>
    public bool DeleteImage(int pageIndex, PageImageInfo from)
    {
        RequireDocument();
        RequirePage(pageIndex);
        if (IsEncrypted) throw new EngineException(WorkerErrorCode.InvalidRequest, "Quite primero la protección del documento para modificarlo.");
        IntPtr page = FPDF_LoadPage(_document, pageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {pageIndex + 1}.");
        try
        {
            IntPtr obj = FindImage(page, from);
            bool undoable = SnapshotIfSmall();
            if (FPDFPage_RemoveObject(page, obj) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo quitar la imagen.");
            FPDFPageObj_Destroy(obj);
            if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo guardar el cambio en la página.");
            return undoable;
        }
        finally
        {
            FPDF_ClosePage(page);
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
        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        IntPtr image = IntPtr.Zero;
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

            bool undoable = SnapshotIfSmall();
            _ = FPDFImageObj_SetMatrix(image, ma, mb, mc, md, me, mf);
            if (FPDFPage_RemoveObject(page, old) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo quitar la imagen anterior.");
            FPDFPageObj_Destroy(old);
            FPDFPage_InsertObject(page, image);
            image = IntPtr.Zero; // ahora pertenece a la página
            if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo guardar el cambio en la página.");
            return undoable;
        }
        finally
        {
            if (image != IntPtr.Zero) FPDFPageObj_Destroy(image);
            FPDF_ClosePage(page);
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

    private static IntPtr FindImage(IntPtr page, PageImageInfo from)
    {
        var images = MovableImages(page);
        if (from.Id >= images.Count || !Same(images[from.Id].Info, from))
        {
            throw new EngineException(WorkerErrorCode.InvalidRequest, "La página cambió. Vuelva a seleccionar la imagen.");
        }
        return images[from.Id].Object;
    }

    /// <summary>Memoria máxima del motor aislado (la pone la ventana al crearlo).</summary>
    private const long EngineMemoryLimit = 2048L * 1024 * 1024;

    /// <summary>
    /// Copia para deshacer antes de un cambio. En documentos normales se guardan varias; en los muy grandes (más de
    /// 64 MB) solo la del último cambio, y solo si cabe con holgura en la memoria del motor (si no, el cambio se hace
    /// igual, sin poder deshacerlo).
    /// </summary>
    private bool SnapshotIfSmall()
    {
        if ((long)_bufferLength > MaxUndoableDocumentBytes)
        {
            ClearTextSnapshots(); // en documentos grandes, solo la copia del último cambio
            MemoryReleaser.ReleaseNow();
            long used;
            using (var self = System.Diagnostics.Process.GetCurrentProcess()) used = self.PrivateMemorySize64;
            // La copia ocupa lo mismo que el archivo (algo más por los cambios); se deja holgura para dibujar páginas.
            long needed = (long)(_bufferLength * 1.12) + 32L * 1024 * 1024;
            if (used + needed > EngineMemoryLimit - 192L * 1024 * 1024) return false;
        }
        try
        {
            PushTextSnapshot(SaveNativeWithChanges());
            return true;
        }
        catch (Exception ex) when (ex is OutOfMemoryException || ex is EngineException { Code: WorkerErrorCode.OutOfMemory })
        {
            // Sin memoria para la copia: el cambio se hace igual, sin poder deshacerlo.
            ClearTextSnapshots();
            MemoryReleaser.ReleaseNow();
            return false;
        }
    }

    /// <summary>Cuántos cambios se pueden deshacer ahora.</summary>
    public int UndoDepth => _textSnapshots.Count;

    private static bool Same(PageImageInfo a, PageImageInfo b) =>
        Math.Abs(a.X - b.X) < 0.002f && Math.Abs(a.Y - b.Y) < 0.002f && Math.Abs(a.W - b.W) < 0.002f && Math.Abs(a.H - b.H) < 0.002f;
}
