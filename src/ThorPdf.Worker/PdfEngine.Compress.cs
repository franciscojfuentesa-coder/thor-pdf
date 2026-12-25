using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ThorPdf.Core;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Compresión: arma el documento de nuevo y achica sus fotos, y solo ellas. Cada imagen se prueba con todos los valores permitidos y queda la más pequeña. Después
/// se compara cada página con la original: si una imagen se nota distinta, vuelve atrás esa imagen y no la página entera.
/// </summary>
internal sealed partial class PdfEngine
{
    /// <summary>Imágenes con menos datos que esto no compensan el riesgo de tocarlas.</summary>
    private const int MinImageBytes = 16 * 1024;

    /// <summary>Una máscara ocupa mucho menos que su imagen.</summary>
    private const int MinMaskBytes = 4 * 1024;

    /// <summary>Diferencia media máxima (0–255) aceptada en cualquier zona de 32×32 píxeles de la vista previa.</summary>
    private const double MaxTileDifference = 28;

    /// <summary>
    /// Lo mismo, pero sin valor absoluto: comprimir deja puntos más claros y más oscuros que se compensan. Si toda una zona se aclara o se oscurece, se
    /// perdió otra cosa, como una transparencia o un perfil de color.
    /// </summary>
    private const double MaxTileShift = 6;

    /// <summary>Imágenes que se comprimen de verdad para estimar.</summary>
    private const int MaxSamples = 4;

    /// <summary>Lo que se guarda de los intentos para no repetirlos al armar el archivo. Pasado eso, se vuelven a hacer.</summary>
    private const long MaxKeptAttempts = 256L * 1024 * 1024;

    private const int MaxFormDepth = 12;

    private CompressJob? _compressing;

    /// <summary>Todo de una vez (la ventana lo hace por trozos, para mostrar el avance).</summary>
    public CompressResult Compress(CompressRequest request)
    {
        StartCompression(request);
        while (true)
        {
            if (ContinueCompression(int.MaxValue).Result is { } result) return result;
        }
    }

    public CompressProgress StartCompression(CompressRequest request)
    {
        RequireDocument();
        RequireAssemblyAllowed(_document);
        CancelCompression();
        PurgeAnnotations();
        OwnObjects();
        _compressing = new CompressJob(this, request);
        return _compressing.Progress;
    }

    /// <summary>Trabaja un rato y dice por dónde va, o entrega el resultado.</summary>
    public (CompressProgress Progress, CompressResult? Result) ContinueCompression(int milliseconds = 150)
    {
        var job = _compressing ?? throw new EngineException(WorkerErrorCode.InvalidRequest, "No hay una compresión en curso.");
        try
        {
            for (long until = Environment.TickCount64 + milliseconds; ;)
            {
                bool done = !job.Step();
                if (done) break;
                if (Environment.TickCount64 >= until) return (job.Progress, null);
            }
            var result = job.Finish();
            CancelCompression();
            return (job.Progress, result);
        }
        catch
        {
            CancelCompression();
            throw;
        }
    }

    public void CancelCompression()
    {
        _compressing?.Dispose();
        _compressing = null;
    }

    /// <summary>Una imagen del documento, esté en una página o en cien.</summary>
    private sealed class CompressImage(ImageStream stream)
    {
        public ImageStream Stream { get; } = stream;

        /// <summary>Los objetos con exactamente los mismos datos.</summary>
        public List<ImageStream> Objects { get; } = [stream];

        /// <summary>Dónde se ve: la página, el camino hasta ella y su recuadro.</summary>
        public List<(int Page, int[] Path, FS_RECTF Box)> Uses { get; } = [];

        /// <summary>Puntos por pulgada donde más grande se ve: es donde más se notaría.</summary>
        public double Dpi { get; set; } = double.PositiveInfinity;

        /// <summary>Las imágenes a las que hace transparentes, si es una máscara.</summary>
        public List<CompressImage> MaskOf { get; } = [];

        public List<CompressAttempt> Attempts { get; } = [];
        public CompressAttempt? Chosen { get; set; }

        /// <summary>Se probó, se notaba y quedó como estaba.</summary>
        public bool GaveUp { get; set; }

        public int Bytes => Stream.Data.End.Value - Stream.Data.Start.Value;
        public IEnumerable<(int Page, int[] Path, FS_RECTF Box)> Places => MaskOf.Count == 0 ? Uses : MaskOf.SelectMany(i => i.Uses);
    }

    /// <summary>La imagen con unos valores: cuánto pesa y, si cupo, sus datos.</summary>
    private sealed record CompressAttempt(int Step, int Width, int Height, string Colors, string Filter, int Bytes)
    {
        public byte[]? Data { get; set; }
        public bool Rejected { get; set; }
    }

    private sealed unsafe class CompressJob : IDisposable
    {
        private readonly PdfEngine _engine;
        private readonly CompressRequest[] _ladder;
        private readonly long _maxBytes;
        private readonly IEnumerator<bool> _work;
        private readonly NativeBuffer _base;
        private IntPtr _source;
        private NativeBuffer? _built;
        private readonly Dictionary<string, CompressImage> _images = new(StringComparer.Ordinal);
        private long _keptBytes;
        private int _worstPage = -1;

        public CompressProgress Progress { get; private set; }

        public CompressJob(PdfEngine engine, CompressRequest request)
        {
            _engine = engine;
            _ladder = CompressPlan.Ladder(request);
            _maxBytes = request.MaxBytes;
            Progress = new(CompressPhase.Reading, 0, engine._pageCount);
            // PDFium guarda también lo que quedó sin uso: copiar las páginas a un documento limpio deja solo lo que se usa.
            IntPtr dest = FPDF_CreateNewDocument();
            if (dest == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear el documento nuevo.");
            try
            {
                int[] all = [.. Enumerable.Range(0, engine._pageCount)];
                fixed (int* p = all)
                {
                    if (FPDF_ImportPagesByIndex(dest, engine._document, p, (uint)all.Length, 0) == 0) throw new EngineException(WorkerErrorCode.PageError, "PDFium no pudo copiar las páginas.");
                }
                var (buffer, length) = SaveNative(dest, FPDF_NO_INCREMENTAL, (long)engine._bufferLength + Math.Max(1024 * 1024, (long)engine._bufferLength / 20));
                _base = new NativeBuffer(buffer, length);
            }
            finally
            {
                FPDF_CloseDocument(dest);
            }
            _work = Work().GetEnumerator();
        }

        public bool Step() => _work.MoveNext();

        private ReadOnlySpan<byte> Base => _base.GetSpan();

        private IEnumerable<bool> Work()
        {
            Dictionary<int, ImageStream> streams;
            try
            {
                streams = ImageStreams.Find(Base, MinMaskBytes);
            }
            catch (FormatException)
            {
                yield break; // no se entiende: se entrega sin comprimir
            }
            _source = FPDF_LoadMemDocument64(_base.Pointer, _base.Length, (byte[]?)null);
            if (_source == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "PDFium no pudo abrir la copia.");

            var known = Group(streams);
            for (int i = 0; i < _engine._pageCount; i++)
            {
                Read(i, known);
                Progress = new(CompressPhase.Reading, i + 1, _engine._pageCount);
                yield return true;
            }

            var images = _images.Values.ToList();
            var masks = new Dictionary<int, CompressImage>();
            foreach (var image in images)
            {
                foreach (int number in image.Objects.Select(o => o.Mask).OfType<int>().Distinct())
                {
                    if (!streams.TryGetValue(number, out var stream)) continue;
                    if (!masks.TryGetValue(number, out var mask)) masks[number] = mask = new CompressImage(stream);
                    mask.MaskOf.Add(image);
                }
            }
            for (int i = 0; i < images.Count; i++)
            {
                Try(images[i], streams);
                Progress = new(CompressPhase.Images, i + 1, images.Count + masks.Count);
                yield return true;
            }
            foreach (var mask in masks.Values)
            {
                TryMask(mask);
                Progress = new(CompressPhase.Images, Progress.Done + 1, Progress.Total);
                yield return true;
            }

            // Lo que no logró achicarse no participa. Se arma, se mira y, si algo se nota, se vuelve atrás solo eso.
            var useful = images.Concat(masks.Values).Where(i => i.Attempts.Count > 0).ToList();
            if (useful.Count == 0) yield break;
            var seen = new Dictionary<int, double>();
            int step = Choose(useful, 0);
            for (bool again = true; again;)
            {
                Build(useful);
                again = false;
                if (_maxBytes > 0 && step < _ladder.Length - 1 && (long)_built!.Length > _maxBytes)
                {
                    step = Choose(useful, step + 1, seen);
                    again = true;
                    continue;
                }
                var pages = useful.Where(i => i.Chosen is not null).SelectMany(i => i.Places).Select(u => u.Page).Distinct().Where(p => !seen.ContainsKey(p)).Order().ToList();
                IntPtr built = FPDF_LoadMemDocument64(_built!.Pointer, _built.Length, (byte[]?)null);
                if (built == IntPtr.Zero || FPDF_GetPageCount(built) != _engine._pageCount)
                {
                    if (built != IntPtr.Zero) FPDF_CloseDocument(built);
                    throw new EngineException(WorkerErrorCode.PageError, "La copia comprimida no se pudo abrir.");
                }
                var blamed = new HashSet<CompressImage>();
                try
                {
                    for (int i = 0; i < pages.Count; i++)
                    {
                        var (change, zones) = VisibleChange(_engine._document, built, pages[i]);
                        if (change <= 1) seen[pages[i]] = change;
                        else blamed.UnionWith(Blame(built, pages[i], zones, useful));
                        Progress = new(CompressPhase.Checking, i + 1, pages.Count);
                        yield return true;
                    }
                }
                finally
                {
                    FPDF_CloseDocument(built);
                }
                if (blamed.Count == 0) break;
                foreach (var image in blamed)
                {
                    // Primero otros valores, por si solo era demasiado; si tampoco, el problema es la imagen y se deja como estaba.
                    bool second = image.Attempts.Any(a => a.Rejected);
                    image.Chosen!.Rejected = true;
                    if (!second) continue;
                    foreach (var attempt in image.Attempts) attempt.Rejected = true;
                }
                step = Choose(useful, _maxBytes > 0 ? step : 0, seen);
                again = true;
            }
            if (seen.Count > 0) _worstPage = seen.MaxBy(p => p.Value).Key;
        }

        /// <summary>Las imágenes por sus datos. Con los mismos datos pero otros colores no son la misma: esas no se tocan.</summary>
        private Dictionary<string, CompressImage?> Group(Dictionary<int, ImageStream> streams)
        {
            var known = new Dictionary<string, CompressImage?>(StringComparer.Ordinal);
            foreach (var stream in streams.Values)
            {
                var data = Base[stream.Data];
                if (data.Length < MinImageBytes) continue;
                string key = KeyOf(data);
                if (!known.TryGetValue(key, out var image)) known[key] = CanChange(stream, streams) ? new CompressImage(stream) : null;
                else if (image is not null && image.Stream.Meaning == stream.Meaning && CanChange(stream, streams)) image.Objects.Add(stream);
                else known[key] = null;
            }
            return known;

            // Un color que hace de transparente no sobrevive a un JPEG, y con «Matte» los colores ya vienen mezclados con el fondo.
            static bool CanChange(ImageStream image, Dictionary<int, ImageStream> streams) =>
                image["ImageMask"] != "true" && image["Mask"]?.StartsWith('[') != true && image["SMaskInData"] is null or "0" &&
                (image.Mask is not { } mask || !streams.TryGetValue(mask, out var stream) || stream["Matte"] is null);
        }

        private void Read(int index, Dictionary<string, CompressImage?> known)
        {
            IntPtr page = FPDF_LoadPage(_source, index);
            if (page == IntPtr.Zero) return;
            try
            {
                for (int i = 0, n = FPDFPage_CountObjects(page); i < n; i++) Visit(FPDFPage_GetObject(page, i), [i], Identity);
            }
            finally
            {
                FPDF_ClosePage(page);
            }

            void Visit(IntPtr obj, int[] path, FS_MATRIX outer)
            {
                if (obj == IntPtr.Zero) return;
                int type = FPDFPageObj_GetType(obj);
                if (type is not (FPDF_PAGEOBJ_IMAGE or FPDF_PAGEOBJ_FORM) || FPDFPageObj_GetMatrix(obj, out var own) == 0) return;
                var m = Joined(own, outer);
                if (type == FPDF_PAGEOBJ_FORM)
                {
                    if (path.Length > MaxFormDepth) return;
                    for (int i = 0, n = FPDFFormObj_CountObjects(obj); i < n; i++) Visit(FPDFFormObj_GetObject(obj, (uint)i), [.. path, i], m);
                    return;
                }
                if (ImageKey(obj) is not { } key || known.GetValueOrDefault(key) is not { } image) return;
                if (FPDFImageObj_GetImageMetadata(obj, page, out var meta) == 0 || IsTooPlain(meta)) return;
                double wide = Math.Sqrt(m.A * m.A + m.B * m.B) / 72, tall = Math.Sqrt(m.C * m.C + m.D * m.D) / 72;
                if (!(wide > 0) || !(tall > 0)) return;
                image.Dpi = Math.Min(image.Dpi, Math.Max(meta.Width / wide, meta.Height / tall));
                float[] x = [m.E, m.E + m.A, m.E + m.C, m.E + m.A + m.C], y = [m.F, m.F + m.B, m.F + m.D, m.F + m.B + m.D];
                _images[key] = image;
                image.Uses.Add((index, path, new FS_RECTF { Left = x.Min(), Right = x.Max(), Bottom = y.Min(), Top = y.Max() }));
            }
        }

        /// <summary>Prueba la imagen con cada valor permitido. Lo que no achica al menos un 10 % no compensa lo que se pierde.</summary>
        private void Try(CompressImage image, Dictionary<int, ImageStream> streams)
        {
            if (image.Uses.Count == 0) return;
            var steps = Enumerable.Range(0, _ladder.Length).Select(i => (Step: i, Scale: ScaleFor(image, _ladder[i]))).Where(s => s.Scale is not null).ToList();
            if (steps.Count == 0) return;
            if (Pixels(image) is not { } pixels) return;
            (byte[] Values, int Width, int Height)? opacity = null;
            if (image.Objects.Count == 1 && image.Stream.Mask is { } number && streams.TryGetValue(number, out var mask) &&
                ImageStreams.Opacity(Base, mask, out int mw, out int mh) is { } values) opacity = (values, mw, mh);

            var made = new CompressAttempt?[steps.Count];
            Parallel.For(0, steps.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 1, 1, 4) }, i => made[i] = Encode(pixels, opacity, steps[i].Step, steps[i].Scale!.Value));
            foreach (var attempt in made) Keep(image, attempt!);
        }

        /// <summary>De los intentos solo sirven los que pesan menos que todos los de mejor calidad.</summary>
        private void Keep(CompressImage image, CompressAttempt attempt)
        {
            if (attempt.Bytes > image.Bytes * 0.9 || image.Attempts.Any(a => a.Bytes <= attempt.Bytes)) return;
            image.Attempts.Add(attempt);
            if (_keptBytes + attempt.Bytes > MaxKeptAttempts) attempt.Data = null;
            else _keptBytes += attempt.Bytes;
        }

        private CompressAttempt Encode((byte[] Values, int Width, int Height, int Channels) image, (byte[] Values, int Width, int Height)? opacity, int step, double scale)
        {
            int width = Math.Max(1, (int)Math.Round(image.Width * scale)), height = Math.Max(1, (int)Math.Round(image.Height * scale));
            byte[] values = opacity is { } seen
                ? Resample.Downscale(image.Values, image.Width, image.Height, image.Channels, width, height, seen.Values, seen.Width, seen.Height)
                : width < image.Width || height < image.Height ? Resample.Downscale(image.Values, image.Width, image.Height, image.Channels, width, height) : image.Values;
            byte[] jpeg = JpegEncoder.Encode(values, width, height, image.Channels, _ladder[step].Quality);
            return new CompressAttempt(step, width, height, image.Channels == 1 ? "DeviceGray" : "DeviceRGB", "/DCTDecode", jpeg.Length) { Data = jpeg };
        }

        /// <summary>La máscara se achica igual que su imagen, pero sin pérdida: un JPEG ensuciaría los bordes.</summary>
        private void TryMask(CompressImage mask)
        {
            if (mask.MaskOf.All(i => i.Uses.Count == 0) || mask.MaskOf.Any(i => i.Uses.Count == 0) || mask.Bytes < MinMaskBytes) return;
            if (ImageStreams.Opacity(Base, mask.Stream, out int width, out int height) is not { } values) return;
            // La máscara puede tener otra resolución que la imagen: se mide sobre el mismo recuadro.
            mask.Dpi = mask.MaskOf.Min(i => i.Dpi * Math.Max((double)width / int.Parse(i.Stream["Width"]!, System.Globalization.CultureInfo.InvariantCulture),
                (double)height / int.Parse(i.Stream["Height"]!, System.Globalization.CultureInfo.InvariantCulture)));
            for (int step = 0; step < _ladder.Length; step++)
            {
                double scale = _ladder[step].MaxDpi / mask.Dpi;
                if (scale > 0.9) continue;
                int w = Math.Max(1, (int)Math.Round(width * scale)), h = Math.Max(1, (int)Math.Round(height * scale));
                var (data, filter) = ImageStreams.Pack(Resample.Downscale(values, width, height, 1, w, h), w, h);
                Keep(mask, new CompressAttempt(step, w, h, "DeviceGray", filter, data.Length) { Data = data });
            }
        }

        private (byte[] Values, int Width, int Height, int Channels)? Pixels(CompressImage image)
        {
            var (index, path, _) = image.Uses[0];
            IntPtr page = FPDF_LoadPage(_source, index);
            if (page == IntPtr.Zero) return null;
            try
            {
                IntPtr obj = FPDFPage_GetObject(page, path[0]);
                foreach (int i in path.Skip(1)) obj = obj == IntPtr.Zero ? obj : FPDFFormObj_GetObject(obj, (uint)i);
                return obj == IntPtr.Zero ? null : PixelsOf(obj);
            }
            finally
            {
                FPDF_ClosePage(page);
            }
        }

        private static double? ScaleFor(CompressImage image, CompressRequest request) =>
            ScaleOf(image.Dpi, image.Stream["Filter"]?.TrimEnd(']') is { } f && (f.EndsWith("/DCTDecode", StringComparison.Ordinal) || f.EndsWith("/JPXDecode", StringComparison.Ordinal)), request);

        /// <summary>
        /// Elige para cada imagen lo más pequeño que permiten los valores. Con un tamaño máximo se usan los mejores con que cabe; si con ninguno, los más bajos
        /// permitidos. Las páginas donde algo cambia se vuelven a mirar.
        /// </summary>
        /// <returns>Hasta qué valores se bajó.</returns>
        private int Choose(List<CompressImage> images, int from, Dictionary<int, double>? seen = null)
        {
            CompressAttempt? Best(CompressImage image, int step) => image.Attempts.Where(a => a.Step <= step && !a.Rejected).MinBy(a => a.Bytes);
            int last = _ladder.Length - 1, chosen = last;
            if (_maxBytes > 0)
            {
                for (int step = from; step < last; step++)
                {
                    long size = (long)_base.Length + images.Sum(i => Best(i, step) is { } best ? ((long)best.Bytes - i.Bytes) * i.Objects.Count : 0);
                    if (size > _maxBytes) continue;
                    chosen = step;
                    break;
                }
            }
            foreach (var image in images)
            {
                var best = Best(image, chosen);
                if (ReferenceEquals(best, image.Chosen)) continue;
                image.Chosen = best;
                image.GaveUp = best is null && image.Attempts.All(a => a.Rejected);
                foreach (var place in image.Places) seen?.Remove(place.Page);
            }
            return chosen;
        }

        private void Build(List<CompressImage> images)
        {
            ((IDisposable?)_built)?.Dispose();
            _built = null;
            var changes = new Dictionary<int, (byte[] Head, byte[] Data)>();
            foreach (var image in images)
            {
                if (image.Chosen is not { } chosen) continue;
                byte[] data = chosen.Data ?? Again(image, chosen);
                foreach (var stream in image.Objects) changes[stream.Number] = stream.With(data, chosen.Width, chosen.Height, chosen.Colors, chosen.Filter);
            }
            long room = ImageStreams.Room((int)_base.Length, changes.Values);
            if (room > Limits.MaxDocumentBytes + 1024L * 1024) throw new EngineException(WorkerErrorCode.OutOfMemory, "El documento resultante supera el tamaño máximo admitido.");
            IntPtr target = Marshal.AllocHGlobal((nint)room);
            try
            {
                int length = ImageStreams.Write(Base, changes, new Span<byte>((void*)target, (int)room));
                _built = new NativeBuffer(target, (nuint)length);
                target = IntPtr.Zero;
            }
            catch (FormatException ex)
            {
                throw new EngineException(WorkerErrorCode.PageError, "No se pudo armar la copia comprimida: " + ex.Message);
            }
            finally
            {
                if (target != IntPtr.Zero) Marshal.FreeHGlobal(target);
            }

            byte[] Again(CompressImage image, CompressAttempt chosen)
            {
                if (image.MaskOf.Count > 0)
                {
                    byte[] values = ImageStreams.Opacity(Base, image.Stream, out int width, out int height)!;
                    return ImageStreams.Pack(Resample.Downscale(values, width, height, 1, chosen.Width, chosen.Height), chosen.Width, chosen.Height).Data;
                }
                var pixels = Pixels(image) ?? throw new EngineException(WorkerErrorCode.PageError, "No se pudo leer una imagen.");
                (byte[] Values, int Width, int Height)? opacity = null;
                if (image.Objects.Count == 1 && image.Stream.Mask is { } number && ImageStreams.Find(Base, MinMaskBytes).TryGetValue(number, out var mask) &&
                    ImageStreams.Opacity(Base, mask, out int mw, out int mh) is { } seen) opacity = (seen, mw, mh);
                return Encode(pixels, opacity, chosen.Step, ScaleFor(image, _ladder[chosen.Step])!.Value).Data!;
            }
        }

        /// <summary>Las imágenes que cambiaron y tocan las zonas donde se nota. Si ninguna las toca, todas las de la página.</summary>
        private static List<CompressImage> Blame(IntPtr built, int index, List<(int Left, int Top, int Right, int Bottom)> zones, List<CompressImage> images)
        {
            var here = images.Where(i => i.Chosen is not null && i.Places.Any(u => u.Page == index)).ToList();
            IntPtr page = FPDF_LoadPage(built, index);
            if (page == IntPtr.Zero) return here;
            try
            {
                var (width, height) = PreviewSize(built, index);
                var touching = here.Where(i => i.Places.Any(u => u.Page == index && Touches(u.Box))).ToList();
                return touching.Count > 0 ? touching : here;

                bool Touches(FS_RECTF box)
                {
                    if (FPDF_PageToDevice(page, 0, 0, width, height, 0, box.Left, box.Top, out int x1, out int y1) == 0 ||
                        FPDF_PageToDevice(page, 0, 0, width, height, 0, box.Right, box.Bottom, out int x2, out int y2) == 0) return true;
                    return zones.Any(z => z.Left < Math.Max(x1, x2) + 1 && z.Right > Math.Min(x1, x2) - 1 && z.Top < Math.Max(y1, y2) + 1 && z.Bottom > Math.Min(y1, y2) - 1);
                }
            }
            finally
            {
                FPDF_ClosePage(page);
            }
        }

        public CompressResult Finish()
        {
            var ready = _built ?? _base;
            var picks = Enumerable.Range(0, _engine._pageCount).Select(i => new PagePick(0, i, 0)).ToArray();
            nuint length = ready.Length;
            using var result = _engine.WithOutlineAndInfoNative(ready.Take(), length, picks);
            int changed = _images.Values.Count(i => i.Chosen is not null);
            int kept = _images.Values.Where(i => i.GaveUp).SelectMany(i => i.Uses).Select(u => u.Page).Distinct().Count();
            return new CompressResult(changed, kept, result.Memory.ToArray(), _worstPage);
        }

        public void Dispose()
        {
            _work.Dispose();
            if (_source != IntPtr.Zero) FPDF_CloseDocument(_source);
            _source = IntPtr.Zero;
            ((IDisposable)_base).Dispose();
            ((IDisposable?)_built)?.Dispose();
        }
    }

    private static readonly FS_MATRIX Identity = new() { A = 1, D = 1 };

    private static FS_MATRIX Joined(FS_MATRIX m, FS_MATRIX outer) => new()
    {
        A = m.A * outer.A + m.B * outer.C, B = m.A * outer.B + m.B * outer.D,
        C = m.C * outer.A + m.D * outer.C, D = m.C * outer.B + m.D * outer.D,
        E = m.E * outer.A + m.F * outer.C + outer.E, F = m.E * outer.B + m.F * outer.D + outer.F,
    };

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
        return KeyOf(data);
    }

    private static string KeyOf(ReadOnlySpan<byte> data) => $"{data.Length}:{Convert.ToHexString(SHA256.HashData(data))}";

    private static string LastFilter(IntPtr obj)
    {
        int count = FPDFImageObj_GetImageFilterCount(obj);
        if (count <= 0) return "";
        return ReadAscii((buf, len) => FPDFImageObj_GetImageFilter(obj, count - 1, buf, len));
    }

    /// <summary>Cuánto se ahorraría, sin cambiar nada: se comprimen de verdad unas pocas imágenes y las demás se calculan según ellas.</summary>
    public CompressEstimate EstimateCompression(CompressRequest request)
    {
        RequireDocument();
        var found = new List<(int Page, int Index, string Key, uint Bytes, double Pixels)>();
        for (int i = 0; i < _pageCount; i++)
        {
            int index = 0;
            foreach (var image in ForEachImage(_document, i, (page, obj) => (Index: index++, Key: ImageKey(obj), Scale: Scale(page, obj, request, out uint bytes, out var meta), Bytes: bytes, Meta: meta)))
            {
                if (image.Key is not null) found.Add((i, image.Index, image.Key, image.Bytes, image.Scale is { } s ? s * s * image.Meta.Width * image.Meta.Height : 0));
            }
        }
        // Las mismas que se comprimirían: cada una cuenta una vez, y vale donde más grande se ve.
        var candidates = found.GroupBy(f => f.Key).Select(g => g.MaxBy(f => f.Pixels)).Where(f => f.Pixels > 0).OrderByDescending(f => f.Bytes).ToList();
        if (candidates.Count == 0) return new CompressEstimate(0, 0);

        // La mitad de las muestras, las más pesadas, que son las que deciden; la otra mitad, repartidas.
        var samples = candidates.Take(MaxSamples / 2).Concat(Enumerable.Range(1, MaxSamples / 2).Select(k => candidates[(candidates.Count - 1) * k / (MaxSamples / 2)])).Distinct().ToList();
        double perPixel = 0, pixels = 0, saved = 0;
        int tried = 0, worked = 0;
        foreach (var sample in samples)
        {
            int at = 0;
            foreach (var (mine, jpeg) in ForEachImage(_document, sample.Page, (page, obj) => at++ == sample.Index ? (true, Shrink(page, obj, request)) : (false, null)))
            {
                if (!mine) continue;
                tried++;
                if (jpeg is null) continue;
                worked++;
                (perPixel, pixels) = (perPixel + jpeg.Length, pixels + sample.Pixels);
                saved += sample.Bytes - jpeg.Length;
            }
        }
        if (worked == 0) return new CompressEstimate(0, 0);
        double rate = perPixel / pixels, share = (double)worked / tried;
        double images = worked;
        foreach (var other in candidates.Except(samples))
        {
            double after = other.Pixels * rate;
            if (after > other.Bytes * 0.9) continue; // no compensaría
            images += share;
            saved += (other.Bytes - after) * share;
        }
        return new CompressEstimate((long)Math.Clamp(saved, 0, _bufferLength), (int)Math.Round(images));
    }

    /// <summary>En blanco y negro o diminuta: un JPEG no la mejora.</summary>
    private static bool IsTooPlain(in FPDF_IMAGEOBJ_METADATA meta) => meta.BitsPerPixel < 8 || meta.Width < 64 || meta.Height < 64;

    /// <summary>Cuánto se achicaría cada lado, o null si ya es un JPEG con resolución razonable y no se pidió comprimirlo otra vez.</summary>
    private static double? ScaleOf(double dpi, bool alreadyLossy, CompressRequest request)
    {
        if (!double.IsFinite(dpi) || dpi <= 0) return null;
        double scale = Math.Min(1.0, request.MaxDpi / dpi);
        return alreadyLossy && scale > 0.9 && !request.Again ? null : scale;
    }

    /// <summary>Lo mismo para una imagen suelta de la página, sin mirar si se repite.</summary>
    private static double? Scale(IntPtr page, IntPtr obj, CompressRequest request, out uint rawLength, out FPDF_IMAGEOBJ_METADATA meta)
    {
        rawLength = 0;
        if (FPDFImageObj_GetImageMetadata(obj, page, out meta) == 0 || IsTooPlain(meta)) return null;
        rawLength = FPDFImageObj_GetImageDataRaw(obj, IntPtr.Zero, 0);
        return rawLength < MinImageBytes ? null : ScaleOf(Math.Max(meta.HorizontalDpi, meta.VerticalDpi), LastFilter(obj) is "DCTDecode" or "JPXDecode", request);
    }

    /// <summary>La imagen como el JPEG más pequeño que permite lo pedido, o null si no se puede o no compensa. No cambia nada.</summary>
    private static byte[]? Shrink(IntPtr page, IntPtr obj, CompressRequest request)
    {
        if (Scale(page, obj, request, out uint rawLength, out _) is null || PixelsOf(obj) is not var (values, width, height, channels)) return null;
        byte[]? best = null;
        foreach (var step in CompressPlan.Ladder(request))
        {
            if (Scale(page, obj, step, out _, out _) is not { } scale) continue;
            int w = Math.Max(1, (int)Math.Round(width * scale)), h = Math.Max(1, (int)Math.Round(height * scale));
            byte[] jpeg = JpegEncoder.Encode(w < width || h < height ? Resample.Downscale(values, width, height, channels, w, h) : values, w, h, channels, step.Quality);
            if (jpeg.Length <= rawLength * 0.9 && (best is null || jpeg.Length < best.Length)) best = jpeg;
        }
        return best;
    }

    /// <summary>Los colores de la imagen como se ven, sin su transparencia; null si PDFium no los entrega.</summary>
    private static unsafe (byte[] Values, int Width, int Height, int Channels)? PixelsOf(IntPtr obj)
    {
        IntPtr bitmap = FPDFImageObj_GetBitmap(obj);
        if (bitmap == IntPtr.Zero) return null;
        try
        {
            int format = FPDFBitmap_GetFormat(bitmap), width = FPDFBitmap_GetWidth(bitmap), height = FPDFBitmap_GetHeight(bitmap), stride = FPDFBitmap_GetStride(bitmap);
            byte* src = (byte*)FPDFBitmap_GetBuffer(bitmap);
            if (width < 1 || height < 1 || src == null || (long)width * height > Limits.MaxBitmapPixels) return null;
            int bytesPerPixel = format switch { FPDFBitmap_Gray => 1, FPDFBitmap_BGR => 3, FPDFBitmap_BGRx => 4, _ => 0 }; // con transparencia, no
            if (bytesPerPixel == 0 || stride < width * bytesPerPixel) return null;

            int channels = bytesPerPixel == 1 ? 1 : 3;
            byte[] pixels = new byte[width * height * channels];
            for (int y = 0; y < height; y++)
            {
                byte* row = src + (long)y * stride;
                int o = y * width * channels;
                if (channels == 1)
                {
                    new ReadOnlySpan<byte>(row, width).CopyTo(pixels.AsSpan(o));
                    continue;
                }
                for (int x = 0; x < width; x++)
                {
                    byte* px = row + x * bytesPerPixel;
                    pixels[o++] = px[2];
                    pixels[o++] = px[1];
                    pixels[o++] = px[0];
                }
            }
            return (pixels, width, height, channels);
        }
        finally
        {
            FPDFBitmap_Destroy(bitmap);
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

    private static (int Width, int Height) PreviewSize(IntPtr document, int pageIndex)
    {
        if (FPDF_GetPageSizeByIndex(document, pageIndex, out double w, out double h) == 0 || w <= 0 || h <= 0) return (0, 0);
        double s = 400 / Math.Max(w, h);
        return (Math.Max(8, (int)(w * s)), Math.Max(8, (int)(h * s)));
    }

    /// <summary>Compara la página original y la nueva en una vista previa pequeña, por zonas de 32×32. Más de 1 es demasiado: entonces dice en qué zonas.</summary>
    private static (double Change, List<(int Left, int Top, int Right, int Bottom)> Zones) VisibleChange(IntPtr original, IntPtr result, int pageIndex)
    {
        var zones = new List<(int Left, int Top, int Right, int Bottom)>();
        var (pw, ph) = PreviewSize(original, pageIndex);
        if (pw == 0) return (double.MaxValue, zones);
        var request = new RenderPageRequest(pageIndex, pw, ph, 0);
        byte[] a = Render(original, request);
        byte[] b = Render(result, request);
        int offset = MessageCodec.PageBitmapHeaderSize;
        const int Tile = 32;
        double most = 0;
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
                double change = Math.Max((double)sum / n / 3 / MaxTileDifference, shift / MaxTileShift);
                if (change > 1) zones.Add((tx, ty, Math.Min(pw, tx + Tile), Math.Min(ph, ty + Tile)));
                most = Math.Max(most, change);
            }
        }
        return (most, zones);
    }
}
