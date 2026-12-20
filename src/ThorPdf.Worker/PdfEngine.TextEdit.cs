using System.Text;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Editar texto: los párrafos de una página se deducen de sus objetos de texto (<see cref="TextBlockBuilder"/>) y, al
/// editar uno, sus objetos se reemplazan por líneas nuevas repartidas en el mismo ancho, con la misma fuente si tiene
/// todas las letras (si no, una fuente estándar parecida). El cambio queda en el documento abierto, pendiente hasta
/// Guardar, y se puede deshacer: antes de cada edición se guarda una copia en memoria.
/// </summary>
internal sealed partial class PdfEngine
{
    private const int MaxTextSnapshots = 10;
    private const long MaxSnapshotBytes = 200L * 1024 * 1024;

    /// <summary>
    /// Más grande que esto, no se guarda copia para deshacer: con un PDF de cientos de MB la copia en memoria superaba
    /// el límite del motor aislado (2 GB) y lo cerraba.
    /// </summary>
    private const long MaxUndoableDocumentBytes = 64L * 1024 * 1024;
    private readonly LinkedList<byte[]> _textSnapshots = new();

    /// <summary>Fuentes de Windows ya incrustadas en este documento (una sola copia de cada una).</summary>
    private readonly Dictionary<string, IntPtr> _editFonts = new(StringComparer.Ordinal);

    private void CloseEditFonts()
    {
        foreach (var f in _editFonts.Values) FPDFFont_Close(f);
        _editFonts.Clear();
    }

    private sealed record PieceObject(TextBlockBuilder.Piece Piece, IntPtr Object, IntPtr Font, bool Bold, bool Italic, uint Rgb, string FontName);

    public TextBlockInfo[] GetTextBlocks(int pageIndex)
    {
        RequireDocument();
        RequirePage(pageIndex);
        IntPtr page = FPDF_LoadPage(_document, pageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {pageIndex + 1}.");
        IntPtr text = FPDFText_LoadPage(page);
        try
        {
            var pieces = ReadTextPieces(page, text);
            var blocks = TextBlockBuilder.Build([.. pieces.Select(p => p.Piece)]);
            var byIndex = pieces.ToDictionary(p => p.Piece.Index);
            var result = new List<TextBlockInfo>();
            for (int i = 0; i < blocks.Count && result.Count < Limits.MaxTextBlocks; i++)
            {
                var b = blocks[i];
                var main = b.Pieces.Select(p => byIndex[p.Index]).First(p => p.Piece.FontKey == b.FontKey);
                var n = Normalize(page, b.Left, b.Top, b.Right, b.Bottom, 0);
                result.Add(new TextBlockInfo(i, n.X, n.Y, n.Width, n.Height, b.Text, main.FontName, (float)b.Size, main.Rgb,
                    main.Bold, main.Italic, b.Lines.Count, b.Mixed));
            }
            return [.. result];
        }
        finally
        {
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
    }

    /// <summary>Objetos de texto visibles y sin girar de la página (los de un formulario XObject no se tocan).</summary>
    private static unsafe List<PieceObject> ReadTextPieces(IntPtr page, IntPtr text)
    {
        var list = new List<PieceObject>();
        if (text == IntPtr.Zero) return list;
        char[] buffer = new char[256];
        int count = Math.Min(FPDFPage_CountObjects(page), 200_000);
        for (int i = 0; i < count; i++)
        {
            IntPtr obj = FPDFPage_GetObject(page, i);
            if (obj == IntPtr.Zero || FPDFPageObj_GetType(obj) != FPDF_PAGEOBJ_TEXT) continue;
            if (FPDFTextObj_GetTextRenderMode(obj) == FPDF_TEXTRENDERMODE_INVISIBLE) continue; // capa del OCR
            if (FPDFPageObj_GetMatrix(obj, out var m) == 0) continue;
            if (m.A <= 0 || m.D <= 0 || Math.Abs(m.B) > 0.05 * m.A || Math.Abs(m.C) > 0.05 * m.D) continue; // girado o inclinado
            if (FPDFTextObj_GetFontSize(obj, out float rawSize) == 0 || rawSize <= 0) continue;
            double size = rawSize * Math.Sqrt(Math.Abs(m.A * m.D - m.B * m.C));
            if (size < 1 || size > 500) continue;

            uint bytes = FPDFTextObj_GetText(obj, text, null, 0);
            if (bytes <= 2 || bytes > 200_000) continue;
            int chars = (int)(bytes / 2);
            if (buffer.Length < chars) buffer = new char[chars];
            uint got;
            fixed (char* pBuffer = buffer) got = FPDFTextObj_GetText(obj, text, pBuffer, bytes);
            string value = new string(buffer, 0, Math.Clamp((int)(got / 2), 0, chars)).TrimEnd('\0');
            if (value.Trim().Length == 0) continue;

            if (FPDFPageObj_GetBounds(obj, out float l, out float b, out float r, out float t) == 0) continue;
            IntPtr font = FPDFTextObj_GetFont(obj);
            string name = FontName(font);
            int weight = font != IntPtr.Zero ? FPDFFont_GetWeight(font) : 400;
            bool bold = weight >= 600 || name.Contains("Bold", StringComparison.OrdinalIgnoreCase) || name.Contains("Black", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Heavy", StringComparison.OrdinalIgnoreCase) || name.Contains("Semibold", StringComparison.OrdinalIgnoreCase);
            bool italic = (font != IntPtr.Zero && FPDFFont_GetItalicAngle(font, out int angle) != 0 && angle != 0) ||
                          name.Contains("Italic", StringComparison.OrdinalIgnoreCase) || name.Contains("Oblique", StringComparison.OrdinalIgnoreCase);
            uint rgb = FPDFPageObj_GetFillColor(obj, out uint cr, out uint cg, out uint cb, out _) != 0 ? (cr << 16) | (cg << 8) | cb : 0;
            var piece = new TextBlockBuilder.Piece(i, value, l, r, b, t, m.F, size, $"{name}|{(bold ? 1 : 0)}{(italic ? 1 : 0)}");
            list.Add(new PieceObject(piece, obj, font, bold, italic, rgb, name));
        }
        return list;
    }

    /// <summary>Nombre de la fuente sin el prefijo de subconjunto («ABCDEF+Arial-BoldMT» → «Arial-BoldMT»).</summary>
    private static unsafe string FontName(IntPtr font)
    {
        if (font == IntPtr.Zero) return "";
        int length = (int)FPDFFont_GetBaseFontName(font, null, UIntPtr.Zero);
        if (length <= 1 || length > 512) return "";
        byte* buffer = stackalloc byte[length];
        FPDFFont_GetBaseFontName(font, buffer, (UIntPtr)length);
        string name = Encoding.UTF8.GetString(buffer, length - 1);
        int plus = name.IndexOf('+', StringComparison.Ordinal);
        return plus == 6 ? name[7..] : name;
    }

    public TextEditResult ReplaceTextBlock(ReplaceTextRequest request)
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
                throw new EngineException(WorkerErrorCode.InvalidRequest, "La página cambió mientras se editaba. Vuelva a hacer clic en el párrafo.");
            }
            var block = blocks[request.BlockId];
            var byIndex = pieces.ToDictionary(p => p.Piece.Index);
            var members = block.Pieces.Select(p => byIndex[p.Index]).ToList();
            var main = members.First(p => p.Piece.FontKey == block.FontKey);
            float size = (float)block.Size;

            // Fuente: la misma si tiene todas las letras nuevas; si no, una estándar parecida (cubre español).
            string newText = request.NewText.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\t', ' ');
            var known = new HashSet<char>(members.Where(p => p.Piece.FontKey == block.FontKey).SelectMany(p => p.Piece.Text)) { ' ' };
            bool embedded = main.Font != IntPtr.Zero && FPDFFont_GetIsEmbedded(main.Font) != 0;
            // Fuente no incrustada: además de las letras ya usadas, sirve el ASCII imprimible (toda codificación lo tiene);
            // una tilde, ñ o € que no aparecía puede no estar en su codificación, y entonces se usa una fuente estándar.
            bool sameFont = main.Font != IntPtr.Zero && newText.Where(c => c != '\n').All(c => known.Contains(c) ||
                (!embedded && c is >= ' ' and <= '~'));
            IntPtr font = main.Font;
            string substitute = "";
            if (!sameFont)
            {
                // Las fuentes estándar del PDF no sirven aquí: según la página, PDFium puede leer sus tildes con otra
                // codificación. Una TrueType incrustada (Unicode) escribe y se lee igual en cualquier lector.
                if (request.FallbackFont is not { Length: > 0 } data || request.FallbackName.Length == 0)
                {
                    throw new EngineException(WorkerErrorCode.InvalidRequest, "La fuente del párrafo no tiene todas las letras nuevas y no se encontró otra para reemplazarla.");
                }
                if (!_editFonts.TryGetValue(request.FallbackName, out font))
                {
                    font = FPDFText_LoadFont(_document, data, (uint)data.Length, FPDF_FONT_TRUETYPE, 1);
                    if (font == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo usar la fuente {request.FallbackName}.");
                    _editFonts[request.FallbackName] = font;
                }
                substitute = request.FallbackName;
            }

            double Measure(string s)
            {
                double total = 0;
                foreach (char c in s)
                {
                    if (FPDFFont_GetGlyphWidth(font, c, size, out float w) != 0 && w > 0) total += w;
                    else total += size * 0.5;
                }
                return total;
            }

            double width = (block.MaxWidth + Math.Max(0, block.FirstX0 - block.Left)) * 1.01;
            double indent = Math.Max(0, block.FirstX0 - block.Left);
            List<string> lines = newText.Trim().Length == 0 ? [] : TextBlockBuilder.Wrap(newText, width, indent, Measure);

            // Copia para deshacer, antes de tocar la página (solo en documentos de tamaño normal).
            bool undoable = (long)_bufferLength <= MaxUndoableDocumentBytes;
            if (undoable) PushTextSnapshot(SaveWithChanges());
            else _textSnapshots.Clear(); // las copias anteriores ya no corresponderían al orden de los cambios

            foreach (var p in members)
            {
                if (FPDFPage_RemoveObject(page, p.Object) != 0) FPDFPageObj_Destroy(p.Object);
            }
            double gap = block.LineGap;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Length == 0) continue;
                IntPtr obj = FPDFPageObj_CreateTextObj(_document, font, size);
                if (obj == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo escribir el texto nuevo.");
                if (FPDFText_SetText(obj, lines[i]) == 0)
                {
                    FPDFPageObj_Destroy(obj);
                    throw new EngineException(WorkerErrorCode.PageError, "No se pudo escribir el texto nuevo.");
                }
                FPDFPageObj_SetFillColor(obj, (main.Rgb >> 16) & 0xFF, (main.Rgb >> 8) & 0xFF, main.Rgb & 0xFF, 255);
                double x = i == 0 ? block.FirstX0 : block.Left;
                FPDFPageObj_Transform(obj, 1, 0, 0, 1, x, block.FirstBaseline - i * gap);
                FPDFPage_InsertObject(page, obj);
            }
            if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo guardar el cambio en la página.");
            return new TextEditResult(substitute, block.Lines.Count, lines.Count, undoable);
        }
        finally
        {
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
    }

    private void PushTextSnapshot(byte[] snapshot)
    {
        _textSnapshots.AddLast(snapshot);
        long total = _textSnapshots.Sum(s => (long)s.Length);
        while (_textSnapshots.Count > MaxTextSnapshots || (total > MaxSnapshotBytes && _textSnapshots.Count > 1))
        {
            total -= _textSnapshots.First!.Value.Length;
            _textSnapshots.RemoveFirst();
        }
    }

    public bool CanUndoTextEdit => _textSnapshots.Count > 0;

    /// <summary>Vuelve el documento a como estaba antes de la última edición de texto.</summary>
    public DocumentInfo UndoTextEdit()
    {
        RequireDocument();
        if (_textSnapshots.Last is not { } last) throw new EngineException(WorkerErrorCode.InvalidRequest, "No hay ediciones de texto para deshacer.");
        byte[] snapshot = last.Value;
        var rest = _textSnapshots.Take(_textSnapshots.Count - 1).ToList();
        var info = Open(new OpenDocumentRequest(snapshot, null));
        foreach (var s in rest) _textSnapshots.AddLast(s);
        return info;
    }
}
