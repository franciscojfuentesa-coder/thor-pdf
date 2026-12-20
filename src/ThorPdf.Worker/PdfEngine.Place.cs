using ThorPdf.Core;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Mover un párrafo, escribir texto nuevo y poner una imagen nueva. Si lo nuevo queda encima de lo que sigue en su
/// columna, eso se corre hacia abajo (como en Word) con el espacio habitual entre párrafos, siempre que quepa en la
/// página sin tocar el pie de página. Todo queda pendiente hasta Guardar y se deshace como las demás ediciones.
/// </summary>
internal sealed partial class PdfEngine
{
    public PlaceResult MoveTextBlock(MoveTextRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        if (IsEncrypted) throw new EngineException(WorkerErrorCode.InvalidRequest, "Quite primero la protección del documento para editar su texto.");
        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        IntPtr text = FPDFText_LoadPage(page);
        try
        {
            var pieces = ReadTextPieces(page, text);
            var blocks = TextBlockBuilder.Build([.. pieces.Select(p => p.Piece)]);
            if (request.BlockId >= blocks.Count || blocks[request.BlockId].Text != request.OriginalText)
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, "La página cambió mientras se movía el párrafo. Vuelva a seleccionarlo.");
            }
            var block = blocks[request.BlockId];
            var byIndex = pieces.ToDictionary(p => p.Piece.Index);
            var members = block.Pieces.Select(p => byIndex[p.Index].Object).ToHashSet();

            var (x, y) = ToPage(page, request.X, request.Y);
            double dx = x - block.Left, dy = y - block.Top;
            if (Math.Abs(dx) < 0.05 && Math.Abs(dy) < 0.05) return new PlaceResult(CanUndoTextEdit, UndoDepth: UndoDepth);

            bool undoable = SnapshotIfSmall();
            foreach (var o in members) FPDFPageObj_Transform(o, 1, 0, 0, 1, dx, dy);
            var (moved, noRoom) = request.PushBelow
                ? MakeRoom(page, block.Left + dx, block.Right + dx, block.Top + dy, block.Bottom + dy, VisualParagraphGap(blocks, block), members)
                : (0, false);
            if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo guardar el cambio en la página.");
            return new PlaceResult(undoable, moved, noRoom, UndoDepth: UndoDepth);
        }
        finally
        {
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
    }

    public PlaceResult AddText(AddTextRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        if (IsEncrypted) throw new EngineException(WorkerErrorCode.InvalidRequest, "Quite primero la protección del documento para editar su texto.");
        string newText = request.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\t', ' ').TrimEnd();
        if (newText.Trim().Length == 0) throw new EngineException(WorkerErrorCode.InvalidRequest, "No hay texto para agregar.");

        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        IntPtr text = FPDFText_LoadPage(page);
        try
        {
            var pieces = ReadTextPieces(page, text);
            var blocks = TextBlockBuilder.Build([.. pieces.Select(p => p.Piece)]);
            var style = request.StyleBlockId >= 0 && request.StyleBlockId < blocks.Count ? blocks[request.StyleBlockId] : null;
            float size = request.FontSize;
            IntPtr original = IntPtr.Zero;
            HashSet<char> known = [' '];
            if (style is not null)
            {
                var byIndex = pieces.ToDictionary(p => p.Piece.Index);
                var members = style.Pieces.Select(p => byIndex[p.Index]).ToList();
                original = members.First(p => p.Piece.FontKey == style.FontKey).Font;
                known = StyleChars(members, style);
            }
            var (font, substitute) = ResolveFont(original, known, newText, request.FallbackName, request.FallbackFont);

            var (left, top) = ToPage(page, request.X, request.Y);
            var (right, _) = ToPage(page, request.X + request.W, request.Y);
            double width = Math.Max(size * 2, right - left);
            var lines = TextBlockBuilder.WrapWithBreaks(newText, width, 0, s => MeasureText(font, size, s));
            double gap = style is not null ? style.LineGap * size / style.Size : size * 1.2;
            double paragraphSpace = blocks.Count > 0 ? ParagraphSpacing(blocks, style ?? blocks[0]) : size * 0.5;

            var baselines = new double[lines.Count];
            double baseline = top - size * 0.8; // la parte alta de las letras queda en el punto elegido
            for (int i = 0; i < lines.Count; i++)
            {
                if (i > 0) baseline -= gap + (lines[i].NewParagraph ? paragraphSpace : 0);
                baselines[i] = baseline;
            }
            double bottom = baselines[^1] - size * 0.25;

            bool undoable = SnapshotIfSmall();
            var (moved, noRoom) = request.PushBelow
                ? MakeRoom(page, left, left + width, top, bottom, paragraphSpace + Math.Max(0, gap - size), [])
                : (0, false);
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Text.Length > 0) InsertTextLine(page, font, size, request.Rgb, lines[i].Text, left, baselines[i]);
            }
            if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo guardar el cambio en la página.");
            return new PlaceResult(undoable, moved, noRoom, false, substitute, UndoDepth);
        }
        finally
        {
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
    }

    public PlaceResult AddImage(AddImageRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        if (IsEncrypted) throw new EngineException(WorkerErrorCode.InvalidRequest, "Quite primero la protección del documento para modificarlo.");
        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        IntPtr text = FPDFText_LoadPage(page);
        IntPtr image = IntPtr.Zero;
        try
        {
            (image, double pixelsW, double pixelsH, int orientation, double dpi) = NewImage(page, request.Data);
            var (left, top) = ToPage(page, request.X, request.Y);
            var (right, _) = ToPage(page, request.X + request.MaxW, request.Y);

            // Tamaño natural (a sus puntos por pulgada, o 96 si no los indica), sin pasar del ancho disponible.
            double natural = 72.0 / (dpi is > 10 and < 2400 ? dpi : 96);
            double w = Math.Min(pixelsW * natural, Math.Max(10, right - left));
            double h = w * pixelsH / pixelsW;

            double spacing = ImageSpacing(page, text);

            // Si no cabe (aun corriendo lo de abajo hasta el pie de página), se achica lo justo, sin deformarla.
            bool shrunk = false;
            double footer = PageBottomLimit(page);
            double room;
            if (request.PushBelow)
            {
                var below = ColumnBelow(page, left, left + w, top, []);
                room = below.Count == 0 ? top - footer : below.Min(o => o.Bottom) - footer + (top - below.Max(o => o.Top)) - spacing;
            }
            else room = top - footer;
            room -= 1; // un punto de holgura para que el redondeo no la deje justo en el límite
            bool push = request.PushBelow;
            bool noRoom = false;
            if (room < 24)
            {
                // Lo de abajo ya no se puede correr: la imagen se pone igual (cabiendo hasta el pie de página) y se avisa.
                push = false;
                noRoom = true;
                room = top - footer - 1;
                if (room < 12) throw new EngineException(WorkerErrorCode.InvalidRequest, "Ese lugar está en el pie de la página: haga clic más arriba.");
            }
            if (h > room)
            {
                w *= room / h;
                h = room;
                shrunk = true;
            }

            bool undoable = SnapshotIfSmall();
            int moved = 0;
            if (push) (moved, noRoom) = MakeRoom(page, left, left + w, top, top - h, spacing, []);
            var (ma, mb, mc, md, me, mf) = ImagePlacement.Matrix(orientation, left, top - h, w, h);
            _ = FPDFImageObj_SetMatrix(image, ma, mb, mc, md, me, mf);
            FPDFPage_InsertObject(page, image);
            image = IntPtr.Zero; // ahora pertenece a la página
            if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo guardar el cambio en la página.");
            return new PlaceResult(undoable, moved, noRoom, shrunk, UndoDepth: UndoDepth);
        }
        finally
        {
            if (image != IntPtr.Zero) FPDFPageObj_Destroy(image);
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
    }

    /// <summary>Espacio entre una imagen y el párrafo que sigue: el habitual entre párrafos de la página.</summary>
    private static double ImageSpacing(IntPtr page, IntPtr text = default)
    {
        IntPtr own = text == IntPtr.Zero ? FPDFText_LoadPage(page) : IntPtr.Zero;
        try
        {
            var blocks = TextBlockBuilder.Build([.. ReadTextPieces(page, text == IntPtr.Zero ? own : text).Select(p => p.Piece)]);
            return blocks.Count > 0 ? VisualParagraphGap(blocks, blocks[0]) : 8;
        }
        finally
        {
            if (own != IntPtr.Zero) FPDFText_ClosePage(own);
        }
    }

    /// <summary>Hueco visible entre dos párrafos seguidos (de la parte baja de las letras a la alta del siguiente).</summary>
    private static double VisualParagraphGap(List<TextBlockBuilder.Block> blocks, TextBlockBuilder.Block block) =>
        ParagraphSpacing(blocks, block) + Math.Max(0, block.LineGap - block.Size);

    private sealed record ColumnObject(IntPtr Object, double Top, double Bottom);

    /// <summary>
    /// Lo que empieza a la altura de <paramref name="top"/> o más abajo en la columna [left, right]: texto, imágenes y
    /// dibujos, sin los fondos de página ni el pie de página.
    /// </summary>
    private static List<ColumnObject> ColumnBelow(IntPtr page, double left, double right, double top, HashSet<IntPtr> exclude)
    {
        var list = new List<ColumnObject>();
        if (FPDF_GetPageBoundingBox(page, out var box) == 0) return list;
        double pageArea = (box.Right - box.Left) * (box.Top - box.Bottom);
        double footer = PageBottomLimit(page);
        int count = Math.Min(FPDFPage_CountObjects(page), 200_000);
        for (int i = 0; i < count; i++)
        {
            IntPtr obj = FPDFPage_GetObject(page, i);
            if (obj == IntPtr.Zero || exclude.Contains(obj)) continue;
            if (FPDFPageObj_GetBounds(obj, out float l, out float b, out float r, out float t) == 0) continue;
            if ((r - l) * (t - b) > 0.85 * pageArea) continue;   // fondo
            if (t > top + 1) continue;                            // empieza más arriba (o lo que se agrega va encima)
            if (t < footer) continue;                             // pie de página
            if (r < left - 2 || l > right + 2) continue;          // otra columna
            list.Add(new ColumnObject(obj, t, b));
        }
        return list;
    }

    /// <summary>
    /// Deja libre el espacio entre <paramref name="top"/> y <paramref name="bottom"/> (más <paramref name="spacing"/>)
    /// corriendo hacia abajo lo que sigue en la columna. Si no cabría en la página, no mueve nada y lo indica.
    /// </summary>
    private static (int Moved, bool NoRoom) MakeRoom(IntPtr page, double left, double right, double top, double bottom, double spacing, HashSet<IntPtr> exclude)
    {
        var below = ColumnBelow(page, left, right, top, exclude);
        if (below.Count == 0) return (0, false);
        double shift = below.Max(o => o.Top) - bottom + spacing;
        if (shift <= 0.5) return (0, false);
        if (below.Min(o => o.Bottom) - shift < PageBottomLimit(page)) return (0, true);
        foreach (var o in below) FPDFPageObj_Transform(o.Object, 1, 0, 0, 1, 0, -shift);
        return (below.Count, false);
    }
}
