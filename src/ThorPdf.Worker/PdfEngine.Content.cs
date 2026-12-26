using System.Text;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Lo que se ve en una página, para convertirla: palabras con su fuente y color, líneas, fondos, dibujos, imágenes y vínculos. Lo tapado por algo opaco, lo
/// recortado y lo que cae fuera de la página no se entrega; las imágenes no se extraen del archivo, sino que se dibuja la zona, así que tampoco se recupera de
/// ellas nada que no se viera.
/// </summary>
internal sealed partial class PdfEngine
{
    /// <summary>Rectángulo en puntos, desde la esquina superior izquierda de la página como se ve.</summary>
    private readonly record struct Zone(float X0, float Y0, float X1, float Y1)
    {
        public float Width => X1 - X0;
        public float Height => Y1 - Y0;
        public bool IsEmpty => X1 <= X0 || Y1 <= Y0;
        public Zone Cut(Zone other) => new(Math.Max(X0, other.X0), Math.Max(Y0, other.Y0), Math.Min(X1, other.X1), Math.Min(Y1, other.Y1));
        public bool Has(float x, float y) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1;
    }

    /// <summary>De las coordenadas del PDF a las de la página como se ve. Sin redondear, y sin límites: lo que queda fuera tiene que notarse.</summary>
    private readonly struct PageView
    {
        private readonly double _ax, _bx, _cx, _ay, _by, _cy;

        public PageView(IntPtr page, float width, float height)
        {
            // PDFium solo da enteros: con tres puntos lejanos la escala queda exacta de sobra.
            const int Scale = 1_000_000, Far = 1_000;
            (double X, double Y) At(double x, double y)
            {
                FPDF_PageToDevice(page, 0, 0, Scale, Scale, 0, x, y, out int dx, out int dy);
                return (dx / (double)Scale, dy / (double)Scale);
            }
            var (o, r, u) = (At(0, 0), At(Far, 0), At(0, Far));
            (_ax, _bx, _cx) = ((r.X - o.X) / Far * width, (u.X - o.X) / Far * width, o.X * width);
            (_ay, _by, _cy) = ((r.Y - o.Y) / Far * height, (u.Y - o.Y) / Far * height, o.Y * height);
        }

        public (float X, float Y) Point(double x, double y) => ((float)(_ax * x + _bx * y + _cx), (float)(_ay * x + _by * y + _cy));

        public Zone Box(double l, double b, double r, double t)
        {
            var (p, q) = (Point(l, b), Point(r, t));
            return new Zone(Math.Min(p.X, q.X), Math.Min(p.Y, q.Y), Math.Max(p.X, q.X), Math.Max(p.Y, q.Y));
        }

        /// <summary>Hacia dónde corre un texto, en grados antihorarios como se ve.</summary>
        public int Angle(double a, double b)
        {
            double dx = _ax * a + _bx * b, dy = _ay * a + _by * b;
            int angle = (int)Math.Round(Math.Atan2(-dy, dx) * 180 / Math.PI);
            return angle <= -180 ? 180 : angle;
        }
    }

    private sealed class ContentReader(PageView view, Zone paper)
    {
        /// <summary>Lo opaco que puede tapar a lo dibujado antes: su orden y su rectángulo. Las imágenes se marcan aparte: detrás de una suele ir el texto del OCR.</summary>
        public readonly List<(int Order, Zone Box, bool IsImage)> Covers = [];
        public readonly Dictionary<IntPtr, (int Order, Zone Clip)> Texts = [];
        public readonly List<ContentShape> Shapes = [];
        public bool Truncated;
        private int _order;

        public void Read(IntPtr page)
        {
            int count = FPDFPage_CountObjects(page);
            for (int i = 0; i < count; i++) Visit(FPDFPage_GetObject(page, i), Identity, paper, page, 0);
        }

        private static readonly FS_MATRIX Identity = new() { A = 1, D = 1 };

        private static FS_MATRIX Join(FS_MATRIX m, FS_MATRIX outer) => new()
        {
            A = m.A * outer.A + m.B * outer.C, B = m.A * outer.B + m.B * outer.D,
            C = m.C * outer.A + m.D * outer.C, D = m.C * outer.B + m.D * outer.D,
            E = m.E * outer.A + m.F * outer.C + outer.E, F = m.E * outer.B + m.F * outer.D + outer.F,
        };

        private (float X, float Y) Point(FS_MATRIX m, float x, float y) => view.Point((double)x * m.A + (double)y * m.C + m.E, (double)x * m.B + (double)y * m.D + m.F);

        private Zone Bounds(IntPtr obj, FS_MATRIX m)
        {
            if (FPDFPageObj_GetBounds(obj, out float l, out float b, out float r, out float t) == 0) return default;
            return Around([Point(m, l, b), Point(m, r, b), Point(m, l, t), Point(m, r, t)]);
        }

        private static Zone Around(ReadOnlySpan<(float X, float Y)> points)
        {
            var z = new Zone(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
            foreach (var (x, y) in points) z = new Zone(Math.Min(z.X0, x), Math.Min(z.Y0, y), Math.Max(z.X1, x), Math.Max(z.Y1, y));
            return z;
        }

        /// <summary>Lo que deja ver el recorte del objeto. Un recorte que no es un rectángulo se aproxima por el que lo contiene.</summary>
        private Zone Clip(IntPtr obj, FS_MATRIX m, Zone outer)
        {
            IntPtr clip = FPDFPageObj_GetClipPath(obj);
            int paths = clip == IntPtr.Zero ? 0 : Math.Min(FPDFClipPath_CountPaths(clip), 64);
            for (int p = 0; p < paths; p++)
            {
                int n = Math.Min(FPDFClipPath_CountPathSegments(clip, p), 1_000);
                if (n <= 0) continue;
                var points = new List<(float, float)>(n);
                for (int i = 0; i < n; i++)
                {
                    if (FPDFPathSegment_GetPoint(FPDFClipPath_GetPathSegment(clip, p, i), out float x, out float y) != 0) points.Add(Point(m, x, y));
                }
                if (points.Count > 0) outer = outer.Cut(Around(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(points)));
            }
            return outer;
        }

        private void Visit(IntPtr obj, FS_MATRIX m, Zone clip, IntPtr page, int depth)
        {
            if (obj == IntPtr.Zero || _order++ > 500_000) return;
            int order = _order;
            clip = Clip(obj, m, clip);
            switch (FPDFPageObj_GetType(obj))
            {
                case FPDF_PAGEOBJ_FORM when depth < 12:
                    if (FPDFPageObj_GetMatrix(obj, out var inner) == 0) inner = Identity;
                    int count = FPDFFormObj_CountObjects(obj);
                    for (int i = 0; i < count; i++) Visit(FPDFFormObj_GetObject(obj, (uint)i), Join(inner, m), clip, page, depth + 1);
                    break;
                case FPDF_PAGEOBJ_TEXT:
                    Texts[obj] = (order, clip);
                    break;
                case FPDF_PAGEOBJ_IMAGE:
                    var box = Bounds(obj, m).Cut(clip);
                    if (box.IsEmpty) break;
                    float dpi = 0;
                    if (FPDFPageObj_GetMatrix(obj, out var im) != 0 && FPDFImageObj_GetImageMetadata(obj, page, out var meta) != 0)
                    {
                        im = Join(im, m);
                        double shown = Math.Sqrt((double)im.A * im.A + (double)im.B * im.B);
                        if (shown > 0.01) dpi = (float)Math.Clamp(meta.Width / shown * 72, 0, 10_000);
                    }
                    Add(new ContentShape(ContentShapeKind.Image, 0, 0, 0, 0, 0, dpi), box);
                    if (FPDFPageObj_HasTransparency(obj) == 0) Covers.Add((order, box, true));
                    break;
                case FPDF_PAGEOBJ_PATH:
                    ReadPath(obj, m, clip, order);
                    break;
                case FPDF_PAGEOBJ_SHADING:
                    Add(new ContentShape(ContentShapeKind.Drawing, 0, 0, 0, 0), Bounds(obj, m).Cut(clip));
                    break;
            }
        }

        private void Add(ContentShape shape, Zone box)
        {
            // Una línea no tiene alto (o ancho): se deja si está dentro de lo que se ve.
            if (box.X1 < box.X0 || box.Y1 < box.Y0 || !(box.Width > 0 || box.Height > 0)) return;
            if (Shapes.Count >= Limits.MaxContentShapes)
            {
                Truncated = true;
                return;
            }
            Shapes.Add(shape with { X0 = box.X0, Y0 = box.Y0, X1 = box.X1, Y1 = box.Y1 });
        }

        private void ReadPath(IntPtr obj, FS_MATRIX m, Zone clip, int order)
        {
            if (FPDFPath_GetDrawMode(obj, out int fillMode, out int stroke) == 0) return;
            uint r = 0, g = 0, b = 0, a = 255;
            bool filled = fillMode != 0 && FPDFPageObj_GetFillColor(obj, out r, out g, out b, out a) != 0 && a > 0;
            int fill = (int)((r << 16) | (g << 8) | b);
            bool opaque = a == 255 && FPDFPageObj_HasTransparency(obj) == 0;
            uint sr = 0, sg = 0, sb = 0, sa = 0;
            bool drawn = stroke != 0 && FPDFPageObj_GetStrokeColor(obj, out sr, out sg, out sb, out sa) != 0 && sa > 0;
            int line = (int)((sr << 16) | (sg << 8) | sb);
            if (!filled && !drawn) return;

            // Los puntos vienen sin la transformación propia del trazo; los del recorte, en cambio, ya la traen.
            var own = FPDFPageObj_GetMatrix(obj, out var pm) == 0 ? m : Join(pm, m);
            int n = FPDFPath_CountSegments(obj);
            var parts = new List<List<(float X, float Y)>>();
            bool straight = n is > 0 and <= 20_000;
            for (int i = 0; i < n && straight; i++)
            {
                IntPtr s = FPDFPath_GetPathSegment(obj, i);
                if (FPDFPathSegment_GetPoint(s, out float x, out float y) == 0) continue;
                int type = FPDFPathSegment_GetType(s);
                var at = Point(own, x, y);
                if (type == FPDF_SEGMENT_MOVETO || parts.Count == 0) parts.Add([at]);
                else if (type == FPDF_SEGMENT_BEZIERTO) straight = false;
                else
                {
                    var last = parts[^1][^1];
                    if (Math.Abs(last.X - at.X) > 0.3f && Math.Abs(last.Y - at.Y) > 0.3f) straight = false;
                    parts[^1].Add(at);
                }
                if (FPDFPathSegment_GetClose(s) != 0 && parts[^1][^1] != parts[^1][0]) parts[^1].Add(parts[^1][0]);
            }
            if (!straight || (filled && parts.Exists(p => p.Count > 6)))
            {
                Add(new ContentShape(ContentShapeKind.Drawing, 0, 0, 0, 0, filled ? fill : line), Bounds(obj, m).Cut(clip));
                return;
            }
            foreach (var part in parts.Where(p => p.Count > 1))
            {
                var box = Around(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(part)).Cut(clip);
                if (box.X1 < box.X0 || box.Y1 < box.Y0) continue;
                if (filled && !box.IsEmpty)
                {
                    bool thin = Math.Min(box.Width, box.Height) <= 3 && Math.Max(box.Width, box.Height) >= 4;
                    Add(new ContentShape(thin ? ContentShapeKind.Rule : ContentShapeKind.Fill, 0, 0, 0, 0, fill), box);
                    if (opaque && !thin && Covers.Count < 5_000) Covers.Add((order, box, false));
                }
                if (!drawn) continue;
                for (int i = 1; i < part.Count; i++)
                {
                    var side = Around([part[i - 1], part[i]]).Cut(clip);
                    if (side.Width >= 2 || side.Height >= 2) Add(new ContentShape(ContentShapeKind.Rule, 0, 0, 0, 0, line), side);
                }
            }
        }
    }

    /// <summary>
    /// La página dibujada con su texto y sin él. Donde las dos son iguales, el texto no se ve: está en una capa apagada, tiene el color del fondo, o lo tapa una forma
    /// que no es un rectángulo. Mirar el resultado responde por todos los casos, también los que nadie previó.
    /// </summary>
    private sealed class InkMap
    {
        private const double MaxPixels = 2_500_000;
        private readonly uint[] _with, _without;
        private readonly int _width, _height;
        private readonly float _scale;

        public unsafe InkMap(IntPtr page, float width, float height)
        {
            _scale = (float)Math.Min(1.5, Math.Sqrt(MaxPixels / ((double)width * height)));
            (_width, _height) = (Math.Max(1, (int)(width * _scale)), Math.Max(1, (int)(height * _scale)));
            _with = Draw();
            SetTextActive(page, false);
            _without = Draw();
            SetTextActive(page, true);

            uint[] Draw()
            {
                var pixels = new uint[_width * _height];
                Array.Fill(pixels, 0xFFFFFFFF);
                fixed (uint* p = pixels)
                {
                    IntPtr bitmap = FPDFBitmap_CreateEx(_width, _height, FPDFBitmap_BGRx, (IntPtr)p, _width * 4);
                    if (bitmap == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "Memoria insuficiente para renderizar la página.");
                    FPDF_RenderPageBitmap(bitmap, page, 0, 0, _width, _height, 0, 0);
                    FPDFBitmap_Destroy(bitmap);
                }
                return pixels;
            }
        }

        /// <summary>Si las letras de ese tamaño se dibujaron con bastante detalle para juzgarlas de a una.</summary>
        public bool IsSharp(float size) => size * _scale >= 6;

        public bool Shows(Zone box)
        {
            int x0 = Math.Clamp((int)MathF.Floor(box.X0 * _scale) - 1, 0, _width), x1 = Math.Clamp((int)MathF.Ceiling(box.X1 * _scale) + 1, 0, _width);
            int y0 = Math.Clamp((int)MathF.Floor(box.Y0 * _scale) - 1, 0, _height), y1 = Math.Clamp((int)MathF.Ceiling(box.Y1 * _scale) + 1, 0, _height);
            for (int y = y0; y < y1 && x1 > x0; y++)
            {
                if (!_with.AsSpan(y * _width + x0, x1 - x0).SequenceEqual(_without.AsSpan(y * _width + x0, x1 - x0))) return true;
            }
            return false;
        }
    }

    private static void SetTextActive(IntPtr page, bool active)
    {
        int count = FPDFPage_CountObjects(page), seen = 0;
        for (int i = 0; i < count; i++) Set(FPDFPage_GetObject(page, i), 0, active, ref seen);

        static void Set(IntPtr obj, int depth, bool active, ref int seen)
        {
            if (obj == IntPtr.Zero || depth > 12 || seen++ > 500_000) return;
            int type = FPDFPageObj_GetType(obj);
            if (type == FPDF_PAGEOBJ_TEXT) _ = FPDFPageObj_SetIsActive(obj, active ? 1 : 0);
            else if (type == FPDF_PAGEOBJ_FORM)
            {
                int count = FPDFFormObj_CountObjects(obj);
                for (int i = 0; i < count; i++) Set(FPDFFormObj_GetObject(obj, (uint)i), depth + 1, active, ref seen);
            }
        }
    }

    public PageContent GetPageContent(ExtractTextRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        if (FPDF_GetPageSizeByIndex(_document, request.PageIndex, out double pageWidth, out double pageHeight) == 0 || pageWidth < 1 || pageHeight < 1)
        {
            throw new EngineException(WorkerErrorCode.PageError, $"No se pudo leer el tamaño de la página {request.PageIndex + 1}.");
        }
        float width = (float)pageWidth, height = (float)pageHeight;
        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        IntPtr text = IntPtr.Zero;
        try
        {
            var view = new PageView(page, width, height);
            var paper = new Zone(0, 0, width, height);
            var reader = new ContentReader(view, paper);
            reader.Read(page);
            ReadOverlays(page, view, paper, reader);
            text = FPDFText_LoadPage(page);
            var styles = new List<ContentStyle>();
            var words = new List<ContentWord>();
            int covered = 0;
            if (text != IntPtr.Zero && reader.Texts.Count > 0) covered = ReadWords(text, view, paper, reader, new InkMap(page, width, height), styles, words);
            var links = GetLinks(request.PageIndex).Links.Where(l => l.Kind == LinkKind.Uri)
                .Select(l => new ContentLink(l.Rect.X * width, l.Rect.Y * height, (l.Rect.X + l.Rect.Width) * width, (l.Rect.Y + l.Rect.Height) * height, l.Target)).ToArray();
            ReadFieldValues(page, request.PageIndex, width, height, styles, words);
            return new PageContent(width, height, [.. styles], [.. words], [.. reader.Shapes], links, covered,
                reader.Truncated || words.Count >= Limits.MaxLayoutWords || (text != IntPtr.Zero && FPDFText_CountChars(text) > Limits.MaxPageTextChars));
        }
        finally
        {
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
    }

    /// <summary>Lo que se puso sobre la página como comentario y se imprime con ella. Las notas, los resaltados y los campos no: no son parte de su dibujo.</summary>
    private static void ReadOverlays(IntPtr page, PageView view, Zone paper, ContentReader reader)
    {
        int count = Math.Min(FPDFPage_GetAnnotCount(page), Limits.MaxListedAnnotations);
        for (int i = 0; i < count && reader.Shapes.Count < Limits.MaxContentShapes; i++)
        {
            IntPtr annot = FPDFPage_GetAnnot(page, i);
            if (annot == IntPtr.Zero) continue;
            try
            {
                const int Hidden = 2, NoView = 32;
                if (FPDFAnnot_GetSubtype(annot) is not (FPDF_ANNOT_FREETEXT or 4 or 5 or 6 or 7 or 8 or 13 or 15) || (FPDFAnnot_GetFlags(annot) & (Hidden | NoView)) != 0 || FPDFAnnot_GetRect(annot, out var rc) == 0) continue;
                var box = view.Box(rc.Left, rc.Bottom, rc.Right, rc.Top).Cut(paper);
                if (box.IsEmpty) continue;
                reader.Shapes.Add(new ContentShape(ContentShapeKind.Overlay, box.X0, box.Y0, box.X1, box.Y1));
                // Un rectángulo relleno y opaco tapa lo que hay debajo, igual que si estuviera dibujado en la página.
                if (FPDFAnnot_GetSubtype(annot) == 5 && FPDFAnnot_HasKey(annot, "IC") != 0 && (FPDFAnnot_GetNumberValue(annot, "CA", out float opacity) == 0 || opacity >= 0.99f))
                {
                    reader.Covers.Add((int.MaxValue, box, false));
                }
            }
            finally
            {
                FPDFPage_CloseAnnot(annot);
            }
        }
    }

    private static int StyleOf(List<ContentStyle> styles, ContentStyle style)
    {
        int at = styles.LastIndexOf(style);
        if (at >= 0) return at;
        if (styles.Count >= Limits.MaxContentStyles) return 0;
        styles.Add(style);
        return styles.Count - 1;
    }

    /// <summary>Las palabras que se ven. Devuelve cuántas había que no se ven.</summary>
    private static int ReadWords(IntPtr text, PageView view, Zone paper, ContentReader reader, InkMap ink, List<ContentStyle> styles, List<ContentWord> words)
    {
        var fonts = new Dictionary<IntPtr, (string Name, bool Bold, bool Italic, bool Serif, bool Mono)>();
        var sb = new StringBuilder();
        Zone box = default;
        float baseline = 0, size = 0;
        int style = 0, angle = 0, covered = 0;
        var flags = ContentWordFlags.None;
        bool joined = false, wordHidden = false;

        void Flush(bool space)
        {
            if (sb.Length > 0 && words.Count < Limits.MaxLayoutWords)
            {
                var seen = box.Cut(paper);
                if (wordHidden || seen.X1 < seen.X0 || seen.Y1 < seen.Y0 || ((flags & ContentWordFlags.Unseen) == 0 && !ink.Shows(seen))) covered++;
                else
                {
                    words.Add(new ContentWord(sb.ToString(), seen.X0, seen.Y0, seen.X1, seen.Y1, baseline, Math.Clamp(size, 0.5f, 2000f), style, flags, angle));
                    joined = !space;
                }
            }
            if (space) joined = false;
            sb.Clear();
        }

        int n = Math.Min(FPDFText_CountChars(text), Limits.MaxPageTextChars);
        for (int i = 0; i < n && words.Count < Limits.MaxLayoutWords; i++)
        {
            uint cp = FPDFText_GetUnicode(text, i);
            if (cp == 2) cp = '-'; // guion de corte al final de la línea (PDFium lo marca con 0x02)
            if (cp < 0x20 || cp is 0xFFFE or 0xFFFF or 0xAD || cp > 0x10FFFF || (cp <= 0xFFFF && char.IsWhiteSpace((char)cp)))
            {
                Flush(space: true);
                continue;
            }
            if (FPDFText_GetCharBox(text, i, out double l, out double r, out double b, out double t) == 0) continue;
            if (FPDFText_GetLooseCharBox(text, i, out FS_RECTF loose) != 0 && loose.Top > loose.Bottom) (t, b) = (loose.Top, loose.Bottom);
            var at = view.Box(l, b, r, t);
            var glyph = at;
            float fs = VisibleFontSize(text, i);
            if (fs <= 0) fs = Math.Max(at.Height, 1);
            int turn = FPDFText_GetMatrix(text, i, out var m) != 0 ? view.Angle(m.A, m.B) : 0;
            if (Math.Abs(turn) <= 1) turn = 0;
            float line = FPDFText_GetCharOrigin(text, i, out double ox, out double oy) != 0 ? view.Point(ox, oy).Y : at.Y1;

            IntPtr obj = FPDFText_GetTextObject(text, i);
            var (order, clip) = reader.Texts.GetValueOrDefault(obj, (int.MaxValue, paper));
            float cx = (at.X0 + at.X1) / 2, cy = (at.Y0 + at.Y1) / 2;
            int mode = obj != IntPtr.Zero ? FPDFTextObj_GetTextRenderMode(obj) : 0;
            var here = mode is 3 or 7 ? ContentWordFlags.Unseen : ContentWordFlags.None;
            bool hidden = !paper.Has(cx, cy) || !clip.Has(cx, cy);
            foreach (var (over, area, isImage) in reader.Covers)
            {
                if (hidden) break;
                if (over <= order || !area.Has(cx, cy)) continue;
                // El texto de una página escaneada suele ir detrás de su imagen: no está oculto a propósito, sino que es lo que se lee en ella.
                if (here == ContentWordFlags.Unseen || (isImage && area.Width * area.Height > 0.5f * paper.Width * paper.Height)) here = ContentWordFlags.Unseen;
                else hidden = true;
            }

            if (!hidden && here == ContentWordFlags.None && ink.IsSharp(fs) && !ink.Shows(glyph)) hidden = true;

            IntPtr font = obj != IntPtr.Zero ? FPDFTextObj_GetFont(obj) : IntPtr.Zero;
            if (!fonts.TryGetValue(font, out var f))
            {
                string name = font == IntPtr.Zero ? "" : FontName(font);
                int plus = name.IndexOf('+', StringComparison.Ordinal);
                if (plus == 6) name = name[7..];
                if (name.Length > Limits.MaxFontNameChars) name = name[..Limits.MaxFontNameChars];
                int kind = font == IntPtr.Zero ? 0 : FPDFFont_GetFlags(font); // 1 = ancho fijo, 2 = con serifa, 64 = cursiva
                bool leaning = kind > 0 && (kind & 64) != 0;
                if (!leaning && font != IntPtr.Zero && FPDFFont_GetItalicAngle(font, out int lean) != 0) leaning = lean != 0;
                bool heavy = name.Contains("Bold", StringComparison.OrdinalIgnoreCase) || name.Contains("Black", StringComparison.OrdinalIgnoreCase) ||
                             name.Contains("Heavy", StringComparison.OrdinalIgnoreCase) || (font != IntPtr.Zero && FPDFFont_GetWeight(font) >= 600);
                f = (name, heavy, leaning || name.Contains("Italic", StringComparison.OrdinalIgnoreCase) || name.Contains("Oblique", StringComparison.OrdinalIgnoreCase),
                    kind > 0 && (kind & 2) != 0, kind > 0 && (kind & 1) != 0);
                fonts[font] = f;
            }
            uint cr = 0, cg = 0, cb = 0, ca = 255;
            if (mode == 1) _ = FPDFText_GetStrokeColor(text, i, out cr, out cg, out cb, out ca);
            else _ = FPDFText_GetFillColor(text, i, out cr, out cg, out cb, out ca);
            if (ca == 0 && here == ContentWordFlags.None) here = ContentWordFlags.Unseen;
            // Tinta corrida con trazo (relleno y contorno) es la negrita de muchos programas.
            int own = StyleOf(styles, new ContentStyle(f.Name, f.Bold || mode == 2, f.Italic, here == ContentWordFlags.Unseen ? 0 : (int)((cr & 255) << 16 | (cg & 255) << 8 | (cb & 255)), f.Serif, f.Mono));

            if (sb.Length > 0)
            {
                bool level = angle == 0 && turn == 0;
                float tall = Math.Max(box.Height, at.Height);
                bool otherLine = level && Math.Abs(line - baseline) > 0.5f * Math.Max(size, fs);
                bool farApart = level && (at.X0 - box.X1 > Math.Max(fs, size) || at.X1 < box.X0 - 0.1f * tall);
                if (otherLine || farApart || turn != angle || hidden != wordHidden) Flush(space: true);
                else if (own != style || here != (flags & ContentWordFlags.Unseen) || Math.Abs(fs - size) > 0.12f * size || Math.Abs(line - baseline) > 0.12f * size) Flush(space: false);
                else if (sb.Length >= Limits.MaxLayoutWordChars - 2) Flush(space: false);
            }
            if (sb.Length == 0)
            {
                (box, baseline, size, style, angle, wordHidden) = (at, line, fs, own, turn, hidden);
                flags = here | (joined && words.Count > 0 && words[^1].Angle == turn ? ContentWordFlags.Joined : ContentWordFlags.None);
            }
            else box = new Zone(Math.Min(box.X0, at.X0), Math.Min(box.Y0, at.Y0), Math.Max(box.X1, at.X1), Math.Max(box.Y1, at.Y1));
            if (cp is >= 0xD800 and <= 0xDFFF) sb.Append((char)cp);
            else sb.Append(char.ConvertFromUtf32((int)cp));
        }
        Flush(space: true);
        return covered;
    }

    /// <summary>Lo escrito en los campos del formulario: no es parte de la página, pero sí de lo que se ve. Las contraseñas no se entregan.</summary>
    private void ReadFieldValues(IntPtr page, int pageIndex, float width, float height, List<ContentStyle> styles, List<ContentWord> words)
    {
        if (_form == IntPtr.Zero) return;
        FORM_OnAfterLoadPage(page, _form);
        try
        {
            int count = Math.Min(FPDFPage_GetAnnotCount(page), 10_000);
            for (int i = 0; i < count && words.Count < Limits.MaxLayoutWords; i++)
            {
                IntPtr annot = FPDFPage_GetAnnot(page, i);
                if (annot == IntPtr.Zero) continue;
                try
                {
                    if (FPDFAnnot_GetSubtype(annot) != FPDF_ANNOT_WIDGET || (FPDFAnnot_GetFlags(annot) & FPDF_ANNOT_FLAG_HIDDEN) != 0) continue;
                    var type = (FormFieldType)FPDFAnnot_GetFormFieldType(_form, annot);
                    if (type is not (FormFieldType.Text or FormFieldType.ComboBox or FormFieldType.CheckBox or FormFieldType.RadioButton)) continue;
                    var field = ReadField(page, annot, pageIndex, i, type);
                    const int Password = 1 << 13;
                    if (type == FormFieldType.Text && (field.Flags & Password) != 0) continue;
                    string value = type switch
                    {
                        FormFieldType.CheckBox => field.IsChecked ? "☒" : "☐",
                        FormFieldType.RadioButton => field.IsChecked ? "◉" : "○",
                        _ => field.Value,
                    };
                    float x = field.Bounds.X * width, y = field.Bounds.Y * height, w = field.Bounds.Width * width, h = field.Bounds.Height * height;
                    if (value.Length == 0 || w < 2 || h < 2) continue;
                    string[] lines = value.ReplaceLineEndings("\n").Split('\n');
                    float size = Math.Clamp(h / lines.Length * 0.7f, 6, 12);
                    int style = StyleOf(styles, new ContentStyle("Helvetica", false, false, 0));
                    for (int k = 0; k < lines.Length; k++)
                    {
                        float at = x + 2, middle = y + h * (k + 0.5f) / lines.Length;
                        foreach (string word in lines[k].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        {
                            string shown = word.Length > Limits.MaxLayoutWordChars ? word[..Limits.MaxLayoutWordChars] : word;
                            float end = Math.Min(at + shown.Length * size * 0.5f, width);
                            if (at >= width) break;
                            words.Add(new ContentWord(shown, at, Math.Max(0, middle - size * 0.55f), Math.Max(end, at), Math.Min(height, middle + size * 0.45f), middle + size * 0.3f, size, style, ContentWordFlags.Field));
                            at = end + size * 0.28f;
                        }
                    }
                }
                finally
                {
                    FPDFPage_CloseAnnot(annot);
                }
            }
        }
        finally
        {
            FORM_OnBeforeClosePage(page, _form);
        }
    }

    /// <summary>Una zona de la página como se ve, con o sin su texto. Donde no hay nada dibujado queda transparente.</summary>
    public unsafe byte[] RenderPart(RenderPartRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        try
        {
            if (!request.WithText) SetTextActive(page, false);
            byte[] payload = MessageCodec.AllocatePageBitmap(request.PixelWidth, request.PixelHeight);
            payload.AsSpan(MessageCodec.PageBitmapHeaderSize).Clear();
            fixed (byte* p = payload)
            {
                IntPtr bitmap = FPDFBitmap_CreateEx(request.PixelWidth, request.PixelHeight, FPDFBitmap_BGRA, (IntPtr)(p + MessageCodec.PageBitmapHeaderSize), request.PixelWidth * 4);
                if (bitmap == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "Memoria insuficiente para renderizar la página.");
                double wide = request.PixelWidth / (double)(request.X1 - request.X0), tall = request.PixelHeight / (double)(request.Y1 - request.Y0);
                FPDF_RenderPageBitmap(bitmap, page, (int)Math.Round(-request.X0 * wide), (int)Math.Round(-request.Y0 * tall), (int)Math.Round(wide), (int)Math.Round(tall), 0,
                    request.WithText || !HasFieldIn(page, request) ? FPDF_ANNOT : 0);
                FPDFBitmap_Destroy(bitmap); // no libera el búfer externo
            }
            return payload;
        }
        finally
        {
            FPDF_ClosePage(page);
        }

        // Lo escrito en un campo ya se entregó como texto: dibujarlo además lo repetiría.
        static bool HasFieldIn(IntPtr page, RenderPartRequest request)
        {
            int count = Math.Min(FPDFPage_GetAnnotCount(page), Limits.MaxListedAnnotations);
            for (int i = 0; i < count; i++)
            {
                IntPtr annot = FPDFPage_GetAnnot(page, i);
                if (annot == IntPtr.Zero) continue;
                bool field = FPDFAnnot_GetSubtype(annot) == 20 && FPDFAnnot_GetRect(annot, out var rc) != 0 && Normalize(page, rc.Left, Math.Max(rc.Top, rc.Bottom), rc.Right, Math.Min(rc.Top, rc.Bottom), 0) is var b &&
                    b.X < request.X1 && b.X + b.Width > request.X0 && b.Y < request.Y1 && b.Y + b.Height > request.Y0;
                FPDFPage_CloseAnnot(annot);
                if (field) return true;
            }
            return false;
        }
    }
}
