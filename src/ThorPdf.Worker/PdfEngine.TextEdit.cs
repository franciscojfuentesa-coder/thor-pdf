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
    private readonly LinkedList<NativeBuffer> _textSnapshots = new();

    private void ClearTextSnapshots()
    {
        foreach (var s in _textSnapshots) ((IDisposable)s).Dispose();
        _textSnapshots.Clear();
    }

    /// <summary>
    /// El documento con sus cambios, guardado en memoria nativa (copia para deshacer, o para enviarlo a la ventana
    /// al guardar sin pasar por el montón administrado).
    /// </summary>
    public NativeBuffer SaveNativeWithChanges()
    {
        RequireDocument();
        long hint = (long)_bufferLength + Math.Max(8L * 1024 * 1024, (long)_bufferLength / 10);
        var (buffer, length) = SaveNative(_document, FPDF_INCREMENTAL, hint);
        unsafe
        {
            // Mismo defecto de PDFium que al guardar (catálogo con generación ≠ 0): entonces, copia completa.
            if (ThorPdf.Core.Pdf.PdfAppendix.RootLooksValid(new ReadOnlySpan<byte>((void*)buffer, checked((int)length))))
            {
                return new NativeBuffer(buffer, length);
            }
        }
        System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);
        (buffer, length) = SaveNative(_document, FPDF_NO_INCREMENTAL, hint);
        return new NativeBuffer(buffer, length);
    }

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
            var (font, substitute) = ResolveFont(main.Font, StyleChars(members, block), newText, request.FallbackName, request.FallbackFont);
            double Measure(string s) => MeasureText(font, size, s);

            double width = (block.MaxWidth + Math.Max(0, block.FirstX0 - block.Left)) * 1.01;
            double indent = Math.Max(0, block.FirstX0 - block.Left);
            List<(string Text, bool NewParagraph)> lines = newText.Trim().Length == 0 ? [] : TextBlockBuilder.WrapWithBreaks(newText, width, indent, Measure);
            double gap = block.LineGap;
            double paragraphSpace = ParagraphSpacing(blocks, block);

            // Línea base de cada línea nueva: interlineado, más el espacio entre párrafos después de un Enter.
            var baselines = new double[lines.Count];
            double y = block.FirstBaseline;
            for (int i = 0; i < lines.Count; i++)
            {
                if (i > 0) y -= gap + (lines[i].NewParagraph ? paragraphSpace : 0);
                baselines[i] = y;
            }
            double oldLast = block.Lines[^1].Baseline;
            double newLast = lines.Count > 0 ? baselines[^1] : block.FirstBaseline + gap;
            double delta = oldLast - newLast; // > 0: el párrafo creció hacia abajo; < 0: se achicó

            // Copia para deshacer, antes de tocar la página (solo en documentos de tamaño normal).
            bool undoable = SnapshotIfSmall();

            foreach (var p in members)
            {
                if (FPDFPage_RemoveObject(page, p.Object) != 0) FPDFPageObj_Destroy(p.Object);
            }
            // Lo que está debajo del párrafo (en su columna) se corre para que no se encime, si cabe en la página.
            int moved = 0;
            bool noRoom = false;
            if (request.PushBelow && Math.Abs(delta) > 0.5)
            {
                var below = ObjectsBelow(page, block, members.Select(p => p.Object).ToHashSet());
                double pageBottom = PageBottomLimit(page);
                double lowest = below.Count > 0 ? below.Min(o => o.Bottom) : double.MaxValue;
                if (below.Count > 0 && delta > 0 && lowest - delta < pageBottom) noRoom = true;
                else
                {
                    foreach (var o in below) FPDFPageObj_Transform(o.Object, 1, 0, 0, 1, 0, -delta);
                    moved = below.Count;
                }
            }

            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Text.Length == 0) continue;
                InsertTextLine(page, font, size, main.Rgb, lines[i].Text, i == 0 ? block.FirstX0 : block.Left, baselines[i]);
            }
            if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo guardar el cambio en la página.");
            return new TextEditResult(substitute, block.Lines.Count, lines.Count, undoable, moved, noRoom, UndoDepth);
        }
        finally
        {
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            FPDF_ClosePage(page);
        }
    }

    private static HashSet<char> StyleChars(IEnumerable<PieceObject> members, TextBlockBuilder.Block block) =>
        new(members.Where(p => p.Piece.FontKey == block.FontKey).SelectMany(p => p.Piece.Text)) { ' ' };

    /// <summary>
    /// La fuente del párrafo si tiene todas las letras del texto; si no, la TrueType de Windows que envió la ventana
    /// (incrustada una sola vez por documento). Devuelve también su nombre cuando se usó la de reemplazo.
    /// </summary>
    private (IntPtr Font, string Substitute) ResolveFont(IntPtr original, HashSet<char> known, string text, string fallbackName, byte[]? fallback)
    {
        bool embedded = original != IntPtr.Zero && FPDFFont_GetIsEmbedded(original) != 0;
        // Fuente no incrustada: además de las letras ya usadas, sirve el ASCII imprimible (toda codificación lo tiene);
        // una tilde, ñ o € que no aparecía puede no estar en su codificación, y entonces se usa una fuente estándar.
        bool sameFont = original != IntPtr.Zero && text.Where(c => c != '\n').All(c => known.Contains(c) ||
            (!embedded && c is >= ' ' and <= '~'));
        if (sameFont) return (original, "");
        // Las fuentes estándar del PDF no sirven aquí: según la página, PDFium puede leer sus tildes con otra
        // codificación. Una TrueType incrustada (Unicode) escribe y se lee igual en cualquier lector.
        if (fallback is not { Length: > 0 } data || fallbackName.Length == 0)
        {
            throw new EngineException(WorkerErrorCode.InvalidRequest, "La fuente del párrafo no tiene todas las letras nuevas y no se encontró otra para reemplazarla.");
        }
        if (!_editFonts.TryGetValue(fallbackName, out IntPtr font))
        {
            font = FPDFText_LoadFont(_document, data, (uint)data.Length, FPDF_FONT_TRUETYPE, 1);
            if (font == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo usar la fuente {fallbackName}.");
            _editFonts[fallbackName] = font;
        }
        return (font, fallbackName);
    }

    private static double MeasureText(IntPtr font, float size, string s)
    {
        double total = 0;
        foreach (char c in s)
        {
            if (FPDFFont_GetGlyphWidth(font, c, size, out float w) != 0 && w > 0) total += w;
            else total += size * 0.5;
        }
        return total;
    }

    /// <summary>Escribe una línea de texto con su línea base en (x, baseline).</summary>
    private void InsertTextLine(IntPtr page, IntPtr font, float size, uint rgb, string line, double x, double baseline)
    {
        IntPtr obj = FPDFPageObj_CreateTextObj(_document, font, size);
        if (obj == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo escribir el texto nuevo.");
        if (FPDFText_SetText(obj, line) == 0)
        {
            FPDFPageObj_Destroy(obj);
            throw new EngineException(WorkerErrorCode.PageError, "No se pudo escribir el texto nuevo.");
        }
        FPDFPageObj_SetFillColor(obj, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF, 255);
        FPDFPageObj_Transform(obj, 1, 0, 0, 1, x, baseline);
        FPDFPage_InsertObject(page, obj);
    }

    /// <summary>
    /// Espacio extra entre párrafos de la página (además del interlineado): la mediana de lo que hay entre párrafos
    /// seguidos de la misma columna y tamaño de letra; si no hay con qué comparar, media letra.
    /// </summary>
    private static double ParagraphSpacing(List<TextBlockBuilder.Block> blocks, TextBlockBuilder.Block block)
    {
        var gaps = new List<double>();
        var ordered = blocks.OrderByDescending(b => b.FirstBaseline).ToList();
        for (int i = 0; i + 1 < ordered.Count; i++)
        {
            var a = ordered[i];
            var b = ordered[i + 1];
            if (Math.Abs(a.Left - b.Left) > Math.Max(4, a.Size) || Math.Abs(a.Size - b.Size) > 0.15 * a.Size) continue;
            double extra = a.Lines[^1].Baseline - b.FirstBaseline - a.LineGap;
            if (extra > 0 && extra < 3 * a.Size) gaps.Add(extra);
        }
        if (gaps.Count == 0) return block.Size * 0.5;
        gaps.Sort();
        return gaps[gaps.Count / 2];
    }

    private sealed record BelowObject(IntPtr Object, double Bottom);

    /// <summary>
    /// Objetos que están enteros debajo del párrafo y en su misma columna (texto, imágenes y dibujos). No cuentan los
    /// fondos de página ni el pie de página.
    /// </summary>
    private static List<BelowObject> ObjectsBelow(IntPtr page, TextBlockBuilder.Block block, HashSet<IntPtr> exclude)
    {
        var list = new List<BelowObject>();
        if (FPDF_GetPageBoundingBox(page, out var box) == 0) return list;
        double pageW = box.Right - box.Left, pageH = box.Top - box.Bottom;
        double footer = PageBottomLimit(page);
        int count = Math.Min(FPDFPage_CountObjects(page), 200_000);
        for (int i = 0; i < count; i++)
        {
            IntPtr obj = FPDFPage_GetObject(page, i);
            if (obj == IntPtr.Zero || exclude.Contains(obj)) continue;
            if (FPDFPageObj_GetBounds(obj, out float l, out float b, out float r, out float t) == 0) continue;
            if ((r - l) * (t - b) > 0.85 * pageW * pageH) continue;       // fondo
            if (t > block.Bottom + 0.5) continue;                          // no está entero debajo
            if (t < footer) continue;                                      // pie de página
            if (r < block.Left - 2 || l > block.Right + 2) continue;       // otra columna
            list.Add(new BelowObject(obj, b));
        }
        return list;
    }

    /// <summary>Límite inferior del contenido: lo que queda por debajo se considera pie de página (6 % del alto).</summary>
    private static double PageBottomLimit(IntPtr page)
    {
        if (FPDF_GetPageBoundingBox(page, out var box) == 0) return 0;
        return box.Bottom + 0.06 * (box.Top - box.Bottom);
    }

    private void PushTextSnapshot(NativeBuffer snapshot)
    {
        _textSnapshots.AddLast(snapshot);
        long total = _textSnapshots.Sum(s => (long)s.Length);
        while (_textSnapshots.Count > MaxTextSnapshots || (total > MaxSnapshotBytes && _textSnapshots.Count > 1))
        {
            total -= (long)_textSnapshots.First!.Value.Length;
            ((IDisposable)_textSnapshots.First.Value).Dispose();
            _textSnapshots.RemoveFirst();
        }
    }

    public bool CanUndoTextEdit => _textSnapshots.Count > 0;

    /// <summary>Vuelve el documento a como estaba antes de la última edición de texto.</summary>
    public DocumentInfo UndoTextEdit()
    {
        RequireDocument();
        if (_textSnapshots.Last is not { } last) throw new EngineException(WorkerErrorCode.InvalidRequest, "No hay ediciones de texto para deshacer.");
        var snapshot = last.Value;
        _textSnapshots.RemoveLast();
        var rest = _textSnapshots.ToList();
        _textSnapshots.Clear(); // las anteriores se conservan: siguen valiendo después de volver atrás
        DocumentInfo info;
        try
        {
            info = OpenNative(snapshot.Take(), snapshot.Length);
        }
        catch
        {
            foreach (var s in rest) ((IDisposable)s).Dispose();
            throw;
        }
        foreach (var s in rest) _textSnapshots.AddLast(s);
        return info;
    }
}
