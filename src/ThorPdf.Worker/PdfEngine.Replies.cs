using System.Globalization;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Conversaciones: responder a un comentario y ponerle estados (resuelto, reabierto), como notas estándar que apuntan a él, y
/// mostrarlas en la página como un solo ícono con una marca verde cuando están resueltas.
/// </summary>
internal sealed partial class PdfEngine
{
    private int _lastLinkId;

    /// <summary>Respuestas deshechas o eliminadas: PDFium puede escribirlas igual, sin su comentario.</summary>
    private readonly HashSet<int> _forgottenReplies = [];

    /// <summary>Páginas con anotaciones nuevas o cambiadas.</summary>
    private readonly HashSet<int> _touched = [];

    // Mientras se leen los comentarios de una página: el índice de cada uno al que THOR le agregó respuestas.
    private Dictionary<string, int>? _linkedIds;

    // Las que rigen al generar un archivo (guardar es de a uno y en un solo hilo).
    private static IReadOnlySet<int> s_forgotten = new HashSet<int>();

    /// <summary>El comentario al que responde: por su enlace, o por la marca que lleva hasta que se guarde.</summary>
    private int ParentOf(IntPtr page, IntPtr annot)
    {
        int linked = LinkedIndex(page, annot, "IRT");
        if (linked >= 0 || FPDFAnnot_HasKey(annot, ReplyLinks.LinkKey) == 0) return linked;
        if (_linkedIds is null)
        {
            _linkedIds = [];
            for (int i = 0, count = FPDFPage_GetAnnotCount(page); i < count; i++)
            {
                IntPtr other = FPDFPage_GetAnnot(page, i);
                if (other == IntPtr.Zero) continue;
                if (FPDFAnnot_HasKey(other, ReplyLinks.IdKey) != 0) _linkedIds[ReadText(other, ReplyLinks.IdKey, 16, out _)] = i;
                FPDFPage_CloseAnnot(other);
            }
        }
        return _linkedIds.GetValueOrDefault(ReadText(annot, ReplyLinks.LinkKey, 16, out _), -1);
    }

    public void AddReply(AddReplyRequest request)
    {
        IntPtr page = LoadPageForAnnotation(request.PageIndex);
        try
        {
            FS_RECTF rect = AnswerableRect(page, new CommentRef(request.PageIndex, request.Index, request.Subtype, request.Check));
            int parent = request.State.Length == 0 ? request.Index : LastStatesBy(page, request.PageIndex, request.Mark).GetValueOrDefault(request.Index, request.Index);
            WriteReply(page, parent, rect, request.Text, request.State, request.Mark);
            PushUndo(request.PageIndex, 1, []);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    /// <summary>
    /// El mismo estado para varios comentarios, como una sola operación. Primero se comprueban todos: si uno cambió, ya no está o es de solo
    /// lectura, no se toca ninguno. Si algo falla a medio camino, lo ya puesto se quita.
    /// </summary>
    public void SetStates(SetStatesRequest request)
    {
        RequireDocument();
        var pages = request.Items.GroupBy(i => i.PageIndex).OrderBy(g => g.Key).Select(g => (Page: g.Key, Items: g.ToArray())).ToList();
        foreach (var (pageIndex, items) in pages)
        {
            IntPtr page = LoadPageForAnnotation(pageIndex);
            try
            {
                foreach (var item in items) AnswerableRect(page, item);
            }
            finally
            {
                FPDF_ClosePage(page);
            }
        }

        var done = new List<UndoEntry>();
        try
        {
            foreach (var (pageIndex, items) in pages)
            {
                IntPtr page = LoadPageForAnnotation(pageIndex);
                int added = 0;
                try
                {
                    // Los estados que se agregan son de comentarios distintos: lo leído al empezar vale para toda la página.
                    var last = LastStatesBy(page, pageIndex, request.Mark);
                    foreach (var item in items)
                    {
                        WriteReply(page, last.GetValueOrDefault(item.Index, item.Index), AnswerableRect(page, item), request.Text, request.State, request.Mark);
                        added++;
                    }
                }
                finally
                {
                    FPDF_ClosePage(page);
                    if (added > 0) done.Add(new UndoEntry(pageIndex, added, []));
                }
            }
        }
        catch
        {
            for (int i = done.Count - 1; i >= 0; i--) Revert(done[i]);
            throw;
        }
        PushUndo(new UndoEntry(pages[0].Page, 0, [], Batch: done));
    }

    /// <summary>El recuadro del comentario, si sigue siendo el mismo y admite respuestas y estados.</summary>
    private FS_RECTF AnswerableRect(IntPtr page, CommentRef item)
    {
        IntPtr target = OpenAnnotation(page, item.PageIndex, item.Index, item.Subtype, item.Check);
        try
        {
            if ((FPDFAnnot_GetFlags(target) & 64) != 0) throw new EngineException(WorkerErrorCode.InvalidRequest, LockedMessage);
            if (FPDFAnnot_GetRect(target, out var rect) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo leer el comentario.");
            return rect;
        }
        finally
        {
            FPDFPage_CloseAnnot(target);
        }
    }

    private void WriteReply(IntPtr page, int parent, FS_RECTF rect, string text, string state, AnnotationMark? mark)
    {
        int id = LinkId(page, parent), reply = ++_lastLinkId;
        IntPtr annot = FPDFPage_CreateAnnot(page, FPDF_ANNOT_TEXT);
        if (annot == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo crear la nota.");
        try
        {
            FPDFAnnot_SetRect(annot, ref rect);
            FPDFAnnot_SetStringValue(annot, "Contents", text);
            Sign(annot, mark);
            int flags = FPDF_ANNOT_FLAG_PRINT | FPDF_ANNOT_FLAG_NOZOOM | FPDF_ANNOT_FLAG_NOROTATE;
            if (state.Length > 0)
            {
                FPDFAnnot_SetStringValue(annot, "StateModel", "Review");
                FPDFAnnot_SetStringValue(annot, "State", state);
                flags |= FPDF_ANNOT_FLAG_HIDDEN;
            }
            FPDFAnnot_SetFlags(annot, flags);
            // Sin dibujo propio, muchos lectores pondrían otro ícono justo encima del comentario.
            FPDFAnnot_SetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL, "q Q");
            FPDFAnnot_SetStringValue(annot, ReplyLinks.ChildMark(id, reply), ReplyLinks.Filler);
            FPDFAnnot_SetStringValue(annot, ReplyLinks.LinkKey, id.ToString(CultureInfo.InvariantCulture));
            FPDFAnnot_SetStringValue(annot, ReplyLinks.ChildKey, reply.ToString(CultureInfo.InvariantCulture));
        }
        finally
        {
            FPDFPage_CloseAnnot(annot);
        }
    }

    /// <summary>
    /// El PDF pide que cada cambio de estado de una misma persona responda a su cambio anterior, y el primero al comentario. Devuelve, por
    /// comentario, el último estado que le puso esa persona.
    /// </summary>
    private Dictionary<int, int> LastStatesBy(IntPtr page, int pageIndex, AnnotationMark? mark)
    {
        var items = new List<AnnotationInfo>();
        _listedChars = 0;
        CollectAnnotations(page, pageIndex, items);
        string author = mark?.Author ?? "";
        var last = new Dictionary<int, int>();
        foreach (var node in CommentTree.Build(items).SelectMany(t => t.Replies.Prepend(t.Root)))
        {
            if (node.History.LastOrDefault(s => s.Author == author && s.StateModel is "Review" or "" && s.State is not ("Marked" or "Unmarked")) is { } state) last[node.Info.Index] = state.Index;
        }
        return last;
    }

    /// <summary>El número con que se enlaza un comentario; se lo pone si no tiene.</summary>
    private int LinkId(IntPtr page, int index)
    {
        IntPtr annot = FPDFPage_GetAnnot(page, index);
        try
        {
            if (int.TryParse(ReadText(annot, ReplyLinks.IdKey, 16, out _), NumberStyles.None, CultureInfo.InvariantCulture, out int known)) return known;
            int id = ++_lastLinkId;
            FPDFAnnot_SetStringValue(annot, ReplyLinks.IdKey, id.ToString(CultureInfo.InvariantCulture));
            if (FPDFAnnot_SetStringValue(annot, ReplyLinks.ParentMark(id), ReplyLinks.Filler) == 0)
            {
                throw new EngineException(WorkerErrorCode.PageError, "No se pudo enlazar la respuesta.");
            }
            if (FPDFAnnot_HasKey(annot, "Type") == 0) FPDFAnnot_SetStringValue(annot, ReplyLinks.TypeMark, ReplyLinks.Filler);
            return id;
        }
        finally
        {
            FPDFPage_CloseAnnot(annot);
        }
    }

    /// <summary>
    /// PDFium guarda una anotación nueva dentro de su página hasta que la dibuja; así no se le puede responder, y MuPDF ni la ve. Antes
    /// de generar un archivo, cada una pasa a su propio objeto, como en cualquier PDF.
    /// </summary>
    private void OwnObjects()
    {
        s_forgotten = _forgottenReplies;
        foreach (int index in _touched)
        {
            IntPtr page = FPDF_LoadPage(_document, index);
            if (page == IntPtr.Zero) continue;
            DrawNotes(page);
            if (_form != IntPtr.Zero)
            {
                FORM_OnAfterLoadPage(page, _form);
                FORM_OnBeforeClosePage(page, _form);
            }
            FPDF_ClosePage(page);
        }
    }

    /// <summary>En el archivo ya generado: los enlaces de las respuestas, en lugar de las marcas.</summary>
    private static void WriteLinks(Span<byte> pdf)
    {
        try
        {
            ReplyLinks.Write(pdf, s_forgotten);
        }
        catch (FormatException)
        {
            throw new EngineException(WorkerErrorCode.PageError, "No se guardó: las respuestas no se pudieron enlazar con sus comentarios de forma segura.");
        }
    }

    // ---------------------------------------------------------------- En pantalla

    private sealed record Threads(List<(int Index, int Flags)> Hidden, List<(FS_RECTF Rect, bool Dismissed)> Resolved);

    /// <summary>
    /// Antes de mostrar la página: las respuestas no se dibujan encima de su comentario y, si se pidió, los resueltos tampoco. Solo
    /// mientras se dibuja: <see cref="ShowAgain"/> lo deja como estaba. Null si la página no tiene conversaciones.
    /// </summary>
    private Threads? HideReplies(IntPtr page, RenderPageRequest request)
    {
        if (request.Comments == CommentView.Hidden) return new Threads(HideComments(page), []);
        bool any = false;
        for (int i = 0, count = FPDFPage_GetAnnotCount(page); i < count && !any; i++)
        {
            IntPtr annot = FPDFPage_GetAnnot(page, i);
            if (annot == IntPtr.Zero) continue;
            any = FPDFAnnot_HasKey(annot, "IRT") != 0 || FPDFAnnot_HasKey(annot, ReplyLinks.LinkKey) != 0;
            FPDFPage_CloseAnnot(annot);
        }
        if (!any) return null;

        var items = new List<AnnotationInfo>();
        _listedChars = Core.Limits.MaxListedNoteChars + 1L; // el texto entero no hace falta
        CollectAnnotations(page, request.PageIndex, items);
        var hide = new HashSet<int>();
        var resolved = new List<(FS_RECTF, bool)>();
        foreach (var tree in CommentTree.Build(items))
        {
            hide.UnionWith(tree.Replies.Where(r => r.Info.Subtype == FPDF_ANNOT_TEXT).Select(r => r.Info.Index));
            if (!tree.Root.IsResolved || tree.Root.Info.IsHidden) continue;
            if (request.Comments == CommentView.HideResolved)
            {
                hide.Add(tree.Root.Info.Index);
                hide.UnionWith(items.Where(a => a.Grouped && a.ReplyTo == tree.Root.Info.Index).Select(a => a.Index));
                continue;
            }
            IntPtr annot = FPDFPage_GetAnnot(page, tree.Root.Info.Index);
            if (annot == IntPtr.Zero) continue;
            if (FPDFAnnot_GetRect(annot, out var rect) != 0) resolved.Add((rect, tree.Root.IsDismissed));
            FPDFPage_CloseAnnot(annot);
        }
        return new Threads(Hide(page, hide), resolved);
    }

    /// <summary>Todos los comentarios de la página; ni los campos de formulario ni los enlaces.</summary>
    private static List<(int Index, int Flags)> HideComments(IntPtr page)
    {
        var comments = new List<int>();
        for (int i = 0, count = FPDFPage_GetAnnotCount(page); i < count; i++)
        {
            IntPtr annot = FPDFPage_GetAnnot(page, i);
            if (annot == IntPtr.Zero) continue;
            if (IsUserComment(FPDFAnnot_GetSubtype(annot))) comments.Add(i);
            FPDFPage_CloseAnnot(annot);
        }
        return Hide(page, comments);
    }

    private static List<(int Index, int Flags)> Hide(IntPtr page, IEnumerable<int> indexes)
    {
        var hidden = new List<(int, int)>();
        foreach (int index in indexes)
        {
            IntPtr annot = FPDFPage_GetAnnot(page, index);
            if (annot == IntPtr.Zero) continue;
            int flags = FPDFAnnot_GetFlags(annot);
            if ((flags & FPDF_ANNOT_FLAG_HIDDEN) == 0 && FPDFAnnot_SetFlags(annot, flags | FPDF_ANNOT_FLAG_HIDDEN) != 0) hidden.Add((index, flags));
            FPDFPage_CloseAnnot(annot);
        }
        return hidden;
    }

    private static void ShowAgain(IntPtr page, List<(int Index, int Flags)> hidden)
    {
        foreach (var (index, flags) in hidden)
        {
            IntPtr annot = FPDFPage_GetAnnot(page, index);
            if (annot == IntPtr.Zero) continue;
            FPDFAnnot_SetFlags(annot, flags);
            FPDFPage_CloseAnnot(annot);
        }
    }

    /// <summary>
    /// En la esquina de cada comentario resuelto, un círculo verde con un visto bueno; si se rechazó o canceló, gris con una equis. Es solo
    /// de la pantalla: no se imprime, no se exporta y no se guarda en el PDF.
    /// </summary>
    private static unsafe void DrawResolved(IntPtr page, List<(FS_RECTF Rect, bool Dismissed)> rects, uint* pixels, int width, int height, int rotation)
    {
        if (rects.Count == 0 || FPDF_GetPageBoundingBox(page, out var box) == 0) return;
        double points = Math.Max(1, Math.Max(box.Right - box.Left, box.Top - box.Bottom)), scale = Math.Max(width, height) / points;
        double radius = Math.Clamp(6.5 * scale, 3.5, 40);
        foreach (var (rect, dismissed) in rects)
        {
            uint color = dismissed ? 0x6B7280u : 0x1E8E4Eu;
            FPDF_PageToDevice(page, 0, 0, width, height, rotation, rect.Left, rect.Top, out int x1, out int y1);
            FPDF_PageToDevice(page, 0, 0, width, height, rotation, rect.Right, rect.Bottom, out int x2, out int y2);
            double cx = Math.Clamp(Math.Max(x1, x2) - radius * 0.2, radius, Math.Max(radius, width - radius));
            double cy = Math.Clamp(Math.Max(y1, y2) - radius * 0.2, radius, Math.Max(radius, height - radius));
            int left = Math.Max(0, (int)(cx - radius - 1)), right = Math.Min(width - 1, (int)(cx + radius + 1));
            int top = Math.Max(0, (int)(cy - radius - 1)), bottom = Math.Min(height - 1, (int)(cy + radius + 1));
            for (int y = top; y <= bottom; y++)
            {
                for (int x = left; x <= right; x++)
                {
                    double dx = (x + 0.5 - cx) / radius, dy = (y + 0.5 - cy) / radius, edge = 1 / radius;
                    double r = Math.Sqrt(dx * dx + dy * dy);
                    double disc = Cover((1 - r) / edge), green = Cover((0.86 - r) / edge);
                    if (disc <= 0) continue;
                    double line = dismissed ? Math.Min(Distance(dx, dy, -0.32, -0.32, 0.32, 0.32), Distance(dx, dy, -0.32, 0.32, 0.32, -0.32)) : Math.Min(Distance(dx, dy, -0.42, 0.02, -0.12, 0.34), Distance(dx, dy, -0.12, 0.34, 0.44, -0.3));
                    double tick = Cover((0.12 - line) / edge) * green;
                    uint* pixel = pixels + (long)y * width + x;
                    uint under = *pixel, result = 0xFF000000;
                    for (int shift = 0; shift <= 16; shift += 8)
                    {
                        double tone = (color >> shift) & 0xFF, c = (under >> shift) & 0xFF;
                        c += (255 - c) * disc;
                        c += (tone - c) * green;
                        c += (255 - c) * tick;
                        result |= (uint)Math.Clamp((int)Math.Round(c), 0, 255) << shift;
                    }
                    *pixel = result;
                }
            }
        }

        static double Cover(double distance) => Math.Clamp(distance + 0.5, 0, 1);

        static double Distance(double x, double y, double ax, double ay, double bx, double by)
        {
            double vx = bx - ax, vy = by - ay, t = Math.Clamp(((x - ax) * vx + (y - ay) * vy) / (vx * vx + vy * vy), 0, 1);
            double px = x - ax - vx * t, py = y - ay - vy * t;
            return Math.Sqrt(px * px + py * py);
        }
    }
}
