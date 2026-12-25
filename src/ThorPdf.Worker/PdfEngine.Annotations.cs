using System.Runtime.InteropServices;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Comentarios: resaltar, subrayar, tachar y notas adhesivas. Se añaden al documento en memoria del motor
/// (el archivo original no se toca) y se guardan con una actualización incremental: los bytes originales
/// quedan intactos al principio del archivo nuevo y los comentarios se agregan al final.
/// </summary>
internal sealed partial class PdfEngine
{
    private const float NoteSize = 20;
    private const int MaxUndo = 200;

    /// <summary>Datos de un resaltado reemplazado, para poder restaurarlo al deshacer.</summary>
    private sealed record HighlightSnapshot(int Subtype, uint R, uint G, uint B, uint A, FS_QUADPOINTSF[] Quads, int Flags, string Contents,
        AnnotationMark? Mark = null, string Modified = "");

    /// <summary>Resaltado, subrayado, subrayado ondulado y tachado.</summary>
    private static bool IsTextMarkup(int subtype) => subtype is 9 or 10 or 11 or 12;

    /// <summary>
    /// Cada operación: página, cuántas anotaciones añadió (al final de la lista), cuáles quitó (con sus marcas anteriores), si fue
    /// un movimiento, qué anotación movió y su recuadro anterior, y si cambió un texto o un color, el que tenía. Una operación sobre varias
    /// páginas lleva en <c>Batch</c> la parte de cada una.
    /// </summary>
    private sealed record UndoEntry(int Page, int Added, List<(int Index, int Flags)> Removed, int MovedIndex = -1, int MovedSubtype = 0,
        FS_RECTF OldRect = default, OldText? Text = null, OldColor? Color = null, List<UndoEntry>? Batch = null, OldBox? Box = null);

    private readonly LinkedList<UndoEntry> _annotUndo = new();

    private void RequireAnnotationsAllowed()
    {
        if (!AnnotationsAllowed(_document))
        {
            throw new EngineException(WorkerErrorCode.AssemblyNotAllowed, "El autor de este PDF no permite añadir comentarios.");
        }
    }

    private void PushUndo(int page, int added, List<(int Index, int Flags)> removed) => PushUndo(new UndoEntry(page, added, removed));

    private void PushUndo(UndoEntry entry)
    {
        _commented = true;
        foreach (int page in entry.Batch?.Select(b => b.Page) ?? [entry.Page])
        {
            _touched.Add(page);
            _changedPages.Add(page);
        }
        _annotUndo.AddLast(entry);
        if (_annotUndo.Count > MaxUndo) _annotUndo.RemoveFirst();
    }

    /// <summary>Punto relativo (0–1, página sin girar) a coordenadas PDF de la página.</summary>
    private static (float X, float Y) ToPage(IntPtr page, float x, float y)
    {
        FPDF_DeviceToPage(page, 0, 0, NormScale, NormScale, 0, (int)Math.Round(x * NormScale), (int)Math.Round(y * NormScale), out double px, out double py);
        return ((float)px, (float)py);
    }

    public void AddMarkup(AddMarkupRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        RequireAnnotationsAllowed();
        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        IntPtr text = IntPtr.Zero;
        try
        {
            text = FPDFText_LoadPage(page);
            int n = text == IntPtr.Zero ? 0 : Math.Min(FPDFText_CountChars(text), Limits.MaxPageTextChars);
            if (n <= 0 || FindRange(page, text, n, request.X1, request.Y1, request.X2, request.Y2) is not { } range)
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, "No hay texto seleccionado en esa zona.");
            }
            var boxes = LineBoxes(text, range.Start, range.Count, tight: true);
            if (boxes.Count == 0 || boxes.Count > Limits.MaxMarkupRects)
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, "No hay texto seleccionado en esa zona.");
            }
            var quads = boxes.Select(b => Quad((float)b.L, (float)b.T, (float)b.R, (float)b.B)).ToArray();

            // Un resaltado nuevo reemplaza al anterior en la zona común (no se mezclan los colores):
            // los resaltados que se cruzan se rehacen sin esa parte.
            var removed = new List<(int Index, int Flags)>();
            var pieces = new List<HighlightSnapshot>();
            bool erase = request.Kind == MarkupKind.EraseHighlight;
            if (request.Kind is MarkupKind.Highlight or MarkupKind.EraseHighlight)
            {
                for (int i = FPDFPage_GetAnnotCount(page) - 1; i >= 0; i--)
                {
                    if (IsDeleted(request.PageIndex, i)) continue;
                    IntPtr annot = FPDFPage_GetAnnot(page, i);
                    if (annot == IntPtr.Zero) continue;
                    try
                    {
                        // Resaltar reemplaza solo resaltados; «transparente» quita cualquier marcado de texto.
                        int subtype = FPDFAnnot_GetSubtype(annot);
                        if (erase ? !IsTextMarkup(subtype) : subtype != FPDF_ANNOT_HIGHLIGHT) continue;
                        var old = Snapshot(annot, subtype);
                        if (old is null || !old.Quads.Any(q => quads.Any(n2 => Overlaps(q, n2)))) continue;
                        if ((old.Flags & LockedFlags) != 0) continue; // su autor no permite quitarlo
                        var rest = old.Quads.SelectMany(q => Subtract(q, quads)).ToArray();
                        removed.Add((i, MarkDeleted(request.PageIndex, i, annot)));
                        if (rest.Length > 0) pieces.Add(old with { Quads = rest });
                    }
                    finally
                    {
                        FPDFPage_CloseAnnot(annot);
                    }
                }
            }

            foreach (var piece in pieces) Create(page, piece.Subtype, piece);
            if (erase)
            {
                // «Transparente»: solo se quita el marcado de la zona; no se crea nada nuevo.
                if (removed.Count == 0) throw new EngineException(WorkerErrorCode.InvalidRequest, "No hay resaltado, subrayado ni tachado en esa zona.");
                PushUndo(request.PageIndex, pieces.Count, removed);
                return;
            }
            Create(page, (int)request.Kind, new HighlightSnapshot((int)request.Kind, (request.Rgb >> 16) & 0xFF, (request.Rgb >> 8) & 0xFF, request.Rgb & 0xFF, 255,
                quads, FPDF_ANNOT_FLAG_PRINT, "", request.Mark));
            PushUndo(request.PageIndex, pieces.Count + 1, removed);
        }
        finally
        {
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
    }

    private static FS_QUADPOINTSF Quad(float l, float t, float r, float b) =>
        // Orden habitual de los puntos: arriba-izquierda, arriba-derecha, abajo-izquierda, abajo-derecha.
        new() { X1 = l, Y1 = t, X2 = r, Y2 = t, X3 = l, Y3 = b, X4 = r, Y4 = b };

    private static (float L, float T, float R, float B) Bounds(FS_QUADPOINTSF q) =>
        (Math.Min(Math.Min(q.X1, q.X2), Math.Min(q.X3, q.X4)), Math.Max(Math.Max(q.Y1, q.Y2), Math.Max(q.Y3, q.Y4)),
         Math.Max(Math.Max(q.X1, q.X2), Math.Max(q.X3, q.X4)), Math.Min(Math.Min(q.Y1, q.Y2), Math.Min(q.Y3, q.Y4)));

    /// <summary>Misma línea (se solapan más de la mitad en vertical) y se cruzan en horizontal.</summary>
    private static bool Overlaps(FS_QUADPOINTSF a, FS_QUADPOINTSF b)
    {
        var (al, at, ar, ab) = Bounds(a);
        var (bl, bt, br, bb) = Bounds(b);
        float vertical = Math.Min(at, bt) - Math.Max(ab, bb);
        float horizontal = Math.Min(ar, br) - Math.Max(al, bl);
        return horizontal > 0.5f && vertical > 0.5f * Math.Min(at - ab, bt - bb);
    }

    /// <summary>La parte de <paramref name="q"/> que no cubren los rectángulos nuevos de la misma línea (0, 1 o 2 tramos por cada uno).</summary>
    private static IEnumerable<FS_QUADPOINTSF> Subtract(FS_QUADPOINTSF q, FS_QUADPOINTSF[] cuts)
    {
        var (l, t, r, b) = Bounds(q);
        var spans = new List<(float L, float R)> { (l, r) };
        foreach (var c in cuts.Where(c => Overlaps(q, c)))
        {
            var (cl, _, cr, _) = Bounds(c);
            spans = [.. spans.SelectMany(s => new[] { (s.L, Math.Min(s.R, cl)), (Math.Max(s.L, cr), s.R) }).Where(s => s.Item2 - s.Item1 > 1f)];
        }
        return spans.Select(s => Quad(s.L, t, s.R, b));
    }

    private static HighlightSnapshot? Snapshot(IntPtr annot, int subtype)
    {
        int count = (int)Math.Min((ulong)FPDFAnnot_CountAttachmentPoints(annot), (ulong)Limits.MaxMarkupRects);
        if (count <= 0) return null;
        var quads = new List<FS_QUADPOINTSF>(count);
        for (int k = 0; k < count; k++)
        {
            if (FPDFAnnot_GetAttachmentPoints(annot, (UIntPtr)k, out var q) != 0) quads.Add(q);
        }
        if (quads.Count == 0) return null;
        if (FPDFAnnot_GetColor(annot, FPDFANNOT_COLORTYPE_Color, out uint r, out uint g, out uint b, out uint a) == 0)
        {
            int rgb = ReadColor(annot, subtype);
            if (rgb < 0) rgb = 0xFFE600; // sin color propio: amarillo estándar
            (r, g, b, a) = ((uint)(rgb >> 16) & 0xFF, (uint)(rgb >> 8) & 0xFF, (uint)rgb & 0xFF, 255u);
        }
        string contents = ReadUtf16((buf, len) => FPDFAnnot_GetStringValue(annot, "Contents", buf, len));
        // Lo que queda de un resaltado ajeno sigue siendo de quien lo hizo.
        var mark = new AnnotationMark(ReadText(annot, "T", Limits.MaxAuthorChars, out _), ReadText(annot, "CreationDate", 64, out _), "");
        return new HighlightSnapshot(subtype, r, g, b, a, [.. quads], FPDFAnnot_GetFlags(annot), contents, mark, ReadText(annot, "M", 64, out _));
    }

    private static void Create(IntPtr page, int subtype, HighlightSnapshot data)
    {
        IntPtr annot = FPDFPage_CreateAnnot(page, subtype);
        if (annot == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo crear el comentario.");
        try
        {
            FPDFAnnot_SetColor(annot, FPDFANNOT_COLORTYPE_Color, data.R, data.G, data.B, data.A);
            float left = float.MaxValue, bottom = float.MaxValue, right = float.MinValue, top = float.MinValue;
            foreach (var q in data.Quads)
            {
                var quad = q;
                if (FPDFAnnot_AppendAttachmentPoints(annot, ref quad) == 0)
                {
                    throw new EngineException(WorkerErrorCode.PageError, "No se pudo marcar el texto.");
                }
                var (l, t, r, b) = Bounds(q);
                left = Math.Min(left, l); right = Math.Max(right, r); bottom = Math.Min(bottom, b); top = Math.Max(top, t);
            }
            var rect = new FS_RECTF { Left = left, Top = top, Right = right, Bottom = bottom };
            FPDFAnnot_SetRect(annot, ref rect);
            FPDFAnnot_SetFlags(annot, data.Flags);
            if (data.Contents.Length > 0) FPDFAnnot_SetStringValue(annot, "Contents", data.Contents);
            Sign(annot, data.Mark, data.Modified);
        }
        finally
        {
            FPDFPage_CloseAnnot(annot);
        }
    }

    public void AddNote(AddNoteRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        RequireAnnotationsAllowed();
        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        try
        {
            IntPtr annot = FPDFPage_CreateAnnot(page, FPDF_ANNOT_TEXT);
            if (annot == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo crear la nota.");
            try
            {
                var (x, y) = ToPage(page, request.X, request.Y);
                var rect = new FS_RECTF { Left = x, Top = y, Right = x + NoteSize, Bottom = y - NoteSize };
                FPDFAnnot_SetRect(annot, ref rect);
                FPDFAnnot_SetColor(annot, FPDFANNOT_COLORTYPE_Color, (request.Rgb >> 16) & 0xFF, (request.Rgb >> 8) & 0xFF, request.Rgb & 0xFF, 255);
                FPDFAnnot_SetStringValue(annot, "Contents", request.Text);
                Sign(annot, new AnnotationMark(request.Author, request.When, request.Id));
                FPDFAnnot_SetFlags(annot, FPDF_ANNOT_FLAG_PRINT | FPDF_ANNOT_FLAG_NOZOOM | FPDF_ANNOT_FLAG_NOROTATE);
                DrawNote(annot, (int)request.Rgb);
            }
            finally
            {
                FPDFPage_CloseAnnot(annot);
            }
            PushUndo(request.PageIndex, 1, []);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    // ---------------------------------------------------------------- Dibujo, formas y sellos

    private IntPtr LoadPageForAnnotation(int pageIndex)
    {
        RequireDocument();
        RequirePage(pageIndex);
        RequireAnnotationsAllowed();
        IntPtr page = FPDF_LoadPage(_document, pageIndex);
        return page != IntPtr.Zero ? page : throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {pageIndex + 1}.");
    }

    /// <summary>Autor, fechas e identificador, si vienen.</summary>
    private static void Sign(IntPtr annot, AnnotationMark? mark, string modified = "")
    {
        if (mark is null) return;
        if (mark.Author.Length > 0) FPDFAnnot_SetStringValue(annot, "T", mark.Author);
        if (mark.Id.Length > 0) FPDFAnnot_SetStringValue(annot, "NM", mark.Id);
        if (mark.When.Length > 0) FPDFAnnot_SetStringValue(annot, "CreationDate", mark.When);
        if (modified.Length == 0) modified = mark.When;
        if (modified.Length > 0) FPDFAnnot_SetStringValue(annot, "M", modified);
    }

    private static IntPtr NewAnnot(IntPtr page, int subtype, uint rgb, AnnotationMark? mark)
    {
        IntPtr annot = FPDFPage_CreateAnnot(page, subtype);
        if (annot == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo crear el comentario.");
        FPDFAnnot_SetColor(annot, FPDFANNOT_COLORTYPE_Color, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF, 255);
        FPDFAnnot_SetFlags(annot, FPDF_ANNOT_FLAG_PRINT);
        Sign(annot, mark);
        return annot;
    }

    private static void SetRectAround(IntPtr annot, IEnumerable<FS_POINTF> points, float pad)
    {
        var list = points.ToList();
        var rect = new FS_RECTF
        {
            Left = list.Min(p => p.X) - pad,
            Right = list.Max(p => p.X) + pad,
            Bottom = list.Min(p => p.Y) - pad,
            Top = list.Max(p => p.Y) + pad,
        };
        FPDFAnnot_SetRect(annot, ref rect);
    }

    private static void AddStrokes(IntPtr annot, List<FS_POINTF[]> strokes)
    {
        foreach (var stroke in strokes)
        {
            if (FPDFAnnot_AddInkStroke(annot, stroke, (UIntPtr)stroke.Length) < 0)
            {
                throw new EngineException(WorkerErrorCode.PageError, "No se pudo dibujar el trazo.");
            }
        }
    }

    public void AddInk(AddInkRequest request)
    {
        IntPtr page = LoadPageForAnnotation(request.PageIndex);
        try
        {
            var strokes = request.Strokes
                .Select(s => s.Select(p => { var (x, y) = ToPage(page, p.X, p.Y); return new FS_POINTF { X = x, Y = y }; }).ToArray())
                .ToList();
            IntPtr annot = NewAnnot(page, FPDF_ANNOT_INK, request.Rgb, request.Mark);
            try
            {
                AddStrokes(annot, strokes);
                FPDFAnnot_SetBorder(annot, 0, 0, request.Width);
                SetRectAround(annot, strokes.SelectMany(s => s), request.Width);
            }
            finally
            {
                FPDFPage_CloseAnnot(annot);
            }
            PushUndo(request.PageIndex, 1, []);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    public void AddShape(AddShapeRequest request)
    {
        IntPtr page = LoadPageForAnnotation(request.PageIndex);
        try
        {
            var (x1, y1) = ToPage(page, request.X1, request.Y1);
            var (x2, y2) = ToPage(page, request.X2, request.Y2);
            var a = new FS_POINTF { X = x1, Y = y1 };
            var b = new FS_POINTF { X = x2, Y = y2 };
            IntPtr annot;
            if (request.Kind is ShapeKind.Rectangle or ShapeKind.Ellipse)
            {
                if (Math.Abs(x2 - x1) < 2 || Math.Abs(y2 - y1) < 2) throw new EngineException(WorkerErrorCode.InvalidRequest, "La forma es demasiado pequeña.");
                annot = NewAnnot(page, request.Kind == ShapeKind.Rectangle ? FPDF_ANNOT_SQUARE : FPDF_ANNOT_CIRCLE, request.Rgb, request.Mark);
                try
                {
                    FPDFAnnot_SetBorder(annot, 0, 0, request.Width);
                    SetRectAround(annot, [a, b], request.Width / 2);
                }
                finally
                {
                    FPDFPage_CloseAnnot(annot);
                }
            }
            else
            {
                float dx = x2 - x1, dy = y2 - y1, length = MathF.Sqrt(dx * dx + dy * dy);
                if (length < 2) throw new EngineException(WorkerErrorCode.InvalidRequest, "La línea es demasiado corta.");
                // Línea y flecha como trazos de tinta: PDFium genera su apariencia y cualquier lector las muestra.
                var strokes = new List<FS_POINTF[]> { new[] { a, b } };
                if (request.Kind == ShapeKind.Arrow)
                {
                    float head = Math.Max(10, request.Width * 4);
                    float ux = dx / length, uy = dy / length;
                    const float Cos = 0.906f, Sin = 0.423f; // 25°
                    var left = new FS_POINTF { X = x2 - head * (ux * Cos - uy * Sin), Y = y2 - head * (uy * Cos + ux * Sin) };
                    var right = new FS_POINTF { X = x2 - head * (ux * Cos + uy * Sin), Y = y2 - head * (uy * Cos - ux * Sin) };
                    strokes.Add([left, b, right]);
                }
                annot = NewAnnot(page, FPDF_ANNOT_INK, request.Rgb, request.Mark);
                try
                {
                    AddStrokes(annot, strokes);
                    FPDFAnnot_SetBorder(annot, 0, 0, request.Width);
                    SetRectAround(annot, strokes.SelectMany(s => s), request.Width + 2);
                }
                finally
                {
                    FPDFPage_CloseAnnot(annot);
                }
            }
            PushUndo(request.PageIndex, 1, []);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    /// <summary>Texto del sello, en el idioma de la interfaz.</summary>
    internal static string StampText(StampKind kind, bool english) => kind switch
    {
        StampKind.Approved when english => "APPROVED",
        StampKind.Reviewed when english => "REVIEWED",
        StampKind.Confidential when english => "CONFIDENTIAL",
        StampKind.Draft when english => "DRAFT",
        StampKind.Rejected when english => "REJECTED",
        StampKind.Urgent when english => "URGENT",
        StampKind.Approved => "APROBADO",
        StampKind.Reviewed => "REVISADO",
        StampKind.Confidential => "CONFIDENCIAL",
        StampKind.Draft => "BORRADOR",
        StampKind.Rejected => "RECHAZADO",
        _ => "URGENTE",
    };

    public void AddStamp(AddStampRequest request)
    {
        IntPtr page = LoadPageForAnnotation(request.PageIndex);
        try
        {
            var (cx, cy) = ToPage(page, request.X, request.Y);
            uint r = (request.Rgb >> 16) & 0xFF, g = (request.Rgb >> 8) & 0xFF, b = request.Rgb & 0xFF;

            // El sello es texto con un recuadro, guardado como apariencia del propio sello (sin fuentes incrustadas:
            // Helvetica es una de las 14 fuentes estándar que todo lector tiene).
            IntPtr font = FPDFText_LoadStandardFont(_document, "Helvetica-Bold");
            if (font == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo cargar la fuente del sello.");
            IntPtr textObj;
            try
            {
                textObj = FPDFPageObj_CreateTextObj(_document, font, 22);
            }
            finally
            {
                FPDFFont_Close(font);
            }
            if (textObj == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo crear el sello.");
            FPDFText_SetText(textObj, StampText(request.Kind, request.English));
            FPDFPageObj_SetFillColor(textObj, r, g, b, 255);
            FPDFPageObj_GetBounds(textObj, out float tl, out float tb, out float tr, out float tt);
            float w = tr - tl, h = tt - tb;
            const float PadX = 12, PadY = 8, Border = 2.5f;
            float boxW = w + 2 * PadX, boxH = h + 2 * PadY;
            float left = cx - boxW / 2, bottom = cy - boxH / 2;
            FPDFPageObj_Transform(textObj, 1, 0, 0, 1, left + PadX - tl, bottom + PadY - tb);

            IntPtr frame = FPDFPageObj_CreateNewRect(left + Border / 2, bottom + Border / 2, boxW - Border, boxH - Border);
            FPDFPageObj_SetStrokeColor(frame, r, g, b, 255);
            FPDFPageObj_SetStrokeWidth(frame, Border);
            FPDFPath_SetDrawMode(frame, 0, 1);

            IntPtr annot = FPDFPage_CreateAnnot(page, FPDF_ANNOT_STAMP);
            if (annot == IntPtr.Zero)
            {
                FPDFPageObj_Destroy(textObj);
                FPDFPageObj_Destroy(frame);
                throw new EngineException(WorkerErrorCode.PageError, "No se pudo crear el sello.");
            }
            try
            {
                var rect = new FS_RECTF { Left = left, Bottom = bottom, Right = left + boxW, Top = bottom + boxH };
                FPDFAnnot_SetRect(annot, ref rect);
                FPDFAnnot_SetFlags(annot, FPDF_ANNOT_FLAG_PRINT);
                if (FPDFAnnot_AppendObject(annot, frame) == 0) FPDFPageObj_Destroy(frame);
                if (FPDFAnnot_AppendObject(annot, textObj) == 0) FPDFPageObj_Destroy(textObj);
                FPDFAnnot_SetStringValue(annot, "Contents", StampText(request.Kind, request.English));
                Sign(annot, request.Mark);
            }
            finally
            {
                FPDFPage_CloseAnnot(annot);
            }
            PushUndo(request.PageIndex, 1, []);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    // ---------------------------------------------------------------- Firma manuscrita

    /// <summary>
    /// Firma manuscrita: los trazos se dibujan como líneas vectoriales dentro de un sello, así se ve nítida a cualquier
    /// tamaño y en cualquier lector. Es una imagen de la firma, no una firma digital con certificado.
    /// </summary>
    public void AddSignature(AddSignatureRequest request)
    {
        IntPtr page = LoadPageForAnnotation(request.PageIndex);
        try
        {
            uint r = (request.Rgb >> 16) & 0xFF, g = (request.Rgb >> 8) & 0xFF, b = request.Rgb & 0xFF;
            float bw = request.X2 - request.X1, bh = request.Y2 - request.Y1;
            FS_POINTF Map(RelPoint p)
            {
                var (x, y) = ToPage(page, request.X1 + p.X * bw, request.Y1 + p.Y * bh);
                return new FS_POINTF { X = x, Y = y };
            }

            var paths = new List<IntPtr>();
            var all = new List<FS_POINTF>();
            try
            {
                foreach (var stroke in request.Strokes)
                {
                    var pts = stroke.Select(Map).ToList();
                    if (pts.Count == 1) pts.Add(new FS_POINTF { X = pts[0].X + 0.1f, Y = pts[0].Y }); // un punto suelto
                    IntPtr path = FPDFPageObj_CreateNewPath(pts[0].X, pts[0].Y);
                    if (path == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear la firma.");
                    paths.Add(path);
                    foreach (var pt in pts.Skip(1)) FPDFPath_LineTo(path, pt.X, pt.Y);
                    FPDFPageObj_SetStrokeColor(path, r, g, b, 255);
                    FPDFPageObj_SetStrokeWidth(path, request.Width);
                    FPDFPageObj_SetLineCap(path, 1); // redondeado
                    FPDFPageObj_SetLineJoin(path, 1);
                    FPDFPath_SetDrawMode(path, 0, 1);
                    all.AddRange(pts);
                }

                IntPtr annot = FPDFPage_CreateAnnot(page, FPDF_ANNOT_STAMP);
                if (annot == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo crear la firma.");
                try
                {
                    SetRectAround(annot, all, request.Width);
                    FPDFAnnot_SetFlags(annot, FPDF_ANNOT_FLAG_PRINT);
                    FPDFAnnot_SetStringValue(annot, "Contents", "Firma");
                    Sign(annot, request.Mark);
                    for (int i = 0; i < paths.Count; i++)
                    {
                        if (FPDFAnnot_AppendObject(annot, paths[i]) == 0) FPDFPageObj_Destroy(paths[i]);
                        paths[i] = IntPtr.Zero; // ahora pertenece a la anotación
                    }
                }
                finally
                {
                    FPDFPage_CloseAnnot(annot);
                }
            }
            finally
            {
                foreach (var path in paths.Where(x => x != IntPtr.Zero)) FPDFPageObj_Destroy(path);
            }
            PushUndo(request.PageIndex, 1, []);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    // ---------------------------------------------------------------- Panel de comentarios

    /// <summary>Tipos que no son comentarios para el usuario: enlaces, ventanas emergentes y campos de formulario.</summary>
    private static bool IsUserComment(int subtype) => subtype is not (0 or 2 or 16 or 20);

    public AnnotationListResult ListAnnotations()
    {
        RequireDocument();
        var items = new List<AnnotationInfo>();
        _listedChars = 0;
        bool truncated = false;
        for (int p = 0; p < _pageCount && !truncated; p++) truncated = CollectAnnotations(p, items);
        return new AnnotationListResult([.. items], truncated);
    }

    /// <summary>Comentarios de una página (para mover y ajustar sobre la página).</summary>
    public AnnotationListResult ListPageAnnotations(int pageIndex)
    {
        RequireDocument();
        RequirePage(pageIndex);
        var items = new List<AnnotationInfo>();
        _listedChars = 0;
        bool truncated = CollectAnnotations(pageIndex, items);
        return new AnnotationListResult([.. items], truncated);
    }

    /// <summary>Agrega los comentarios de la página a la lista. Devuelve true si se alcanzó el máximo.</summary>
    private bool CollectAnnotations(int p, List<AnnotationInfo> items)
    {
        IntPtr page = FPDF_LoadPage(_document, p);
        if (page == IntPtr.Zero) return false;
        try
        {
            return CollectAnnotations(page, p, items);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    private bool CollectAnnotations(IntPtr page, int p, List<AnnotationInfo> items)
    {
        _linkedIds = null;
        {
            {
                int count = FPDFPage_GetAnnotCount(page);
                for (int i = 0; i < count; i++)
                {
                    if (IsDeleted(p, i)) continue;
                    IntPtr annot = FPDFPage_GetAnnot(page, i);
                    if (annot == IntPtr.Zero) continue;
                    try
                    {
                        int subtype = FPDFAnnot_GetSubtype(annot);
                        if (!IsUserComment(subtype) || subtype >= 64) continue;
                        if (items.Count >= Limits.MaxListedAnnotations) return true;
                        int rgb = ReadColor(annot, subtype);
                        var bounds = FPDFAnnot_GetRect(annot, out var rc) != 0
                            ? Normalize(page, rc.Left, Math.Max(rc.Top, rc.Bottom), rc.Right, Math.Min(rc.Top, rc.Bottom), 0)
                            : new HitRect(0, 0, 0, 0, 0);
                        items.Add(Describe(page, annot, new AnnotationInfo(p, i, subtype, rgb, "", bounds)));
                    }
                    finally
                    {
                        FPDFPage_CloseAnnot(annot);
                    }
                }
            }
        }
        return false;
    }

    /// <summary>Tipos que se pueden mover y ajustar: nota, rectángulo, elipse, sello (y firma) y dibujo.</summary>
    private static bool IsMovable(int subtype) => subtype is 1 or 3 or 5 or 6 or 13 or 15;

    /// <summary>
    /// Mueve o cambia de tamaño un comentario. Basta con cambiar su recuadro: los lectores ajustan la apariencia
    /// guardada al recuadro nuevo. Las notas solo se mueven (su icono tiene tamaño fijo).
    /// </summary>
    public void MoveAnnotation(MoveAnnotationRequest request)
    {
        IntPtr page = LoadPageForAnnotation(request.PageIndex);
        try
        {
            IntPtr annot = FPDFPage_GetAnnot(page, request.Index);
            if (annot == IntPtr.Zero) throw new EngineException(WorkerErrorCode.InvalidRequest, "El comentario ya no existe.");
            try
            {
                int subtype = FPDFAnnot_GetSubtype(annot);
                if (subtype != request.Subtype || !IsMovable(subtype) || IsDeleted(request.PageIndex, request.Index))
                {
                    throw new EngineException(WorkerErrorCode.InvalidRequest, "Ese comentario no se puede mover.");
                }
                if ((FPDFAnnot_GetFlags(annot) & LockedFlags) != 0) throw new EngineException(WorkerErrorCode.InvalidRequest, LockedMessage);
                if (FPDFAnnot_GetRect(annot, out var old) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo leer el comentario.");
                var a = ToPage(page, request.X1, request.Y1);
                var b = ToPage(page, request.X2, request.Y2);
                var rect = new FS_RECTF { Left = Math.Min(a.X, b.X), Right = Math.Max(a.X, b.X), Bottom = Math.Min(a.Y, b.Y), Top = Math.Max(a.Y, b.Y) };
                if (subtype == FPDF_ANNOT_TEXT)
                {
                    float w = Math.Abs(old.Right - old.Left), h = Math.Abs(old.Top - old.Bottom);
                    rect = new FS_RECTF { Left = rect.Left, Top = rect.Top, Right = rect.Left + w, Bottom = rect.Top - h };
                }
                if (subtype == FPDF_ANNOT_FREETEXT && ResizeBox(page, annot, request.Index, rect) is { } box)
                {
                    PushUndo(new UndoEntry(request.PageIndex, 0, [], Box: box));
                    return;
                }
                if (FPDFAnnot_SetRect(annot, ref rect) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo mover el comentario.");
                PushUndo(new UndoEntry(request.PageIndex, 0, [], request.Index, subtype, old));
            }
            finally
            {
                FPDFPage_CloseAnnot(annot);
            }
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    /// <summary>Deshace la última operación: quita lo que añadió y restaura los resaltados que reemplazó. Devuelve la página.</summary>
    public int UndoAnnotation()
    {
        RequireDocument();
        if (_annotUndo.Last is not { } last) throw new EngineException(WorkerErrorCode.InvalidRequest, "No hay comentario que deshacer.");
        _annotUndo.RemoveLast();
        for (int i = (last.Value.Batch?.Count ?? 0) - 1; i >= 0; i--) Revert(last.Value.Batch![i]);
        if (last.Value.Batch is null) Revert(last.Value);
        return last.Value.Page;
    }

    private void Revert(UndoEntry entry)
    {
        var (pageIndex, added) = (entry.Page, entry.Added);
        IntPtr page = FPDF_LoadPage(_document, pageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {pageIndex + 1}.");
        try
        {
            if (entry.MovedIndex >= 0)
            {
                IntPtr moved = FPDFPage_GetAnnot(page, entry.MovedIndex);
                if (moved != IntPtr.Zero)
                {
                    try
                    {
                        if (FPDFAnnot_GetSubtype(moved) == entry.MovedSubtype)
                        {
                            var rect = entry.OldRect;
                            FPDFAnnot_SetRect(moved, ref rect);
                        }
                    }
                    finally
                    {
                        FPDFPage_CloseAnnot(moved);
                    }
                }
                return;
            }
            for (int k = 0; k < added; k++)
            {
                int count = FPDFPage_GetAnnotCount(page);
                if (count <= 0) break;
                Forget(page, count - 1);
                FPDFPage_RemoveAnnot(page, count - 1);
            }
            foreach (var (index, flags) in entry.Removed) Restore(page, pageIndex, index, flags);
            if (entry.Text is { } text) RestoreText(page, text);
            if (entry.Color is { } color) RestoreColor(page, color);
            if (entry.Box is { } box) RestoreBox(page, box);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }
}
