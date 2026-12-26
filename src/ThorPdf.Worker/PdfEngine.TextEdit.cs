using System.Text;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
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
    /// <summary>Fuentes de Windows ya incrustadas en este documento (una sola copia de cada una).</summary>
    private readonly Dictionary<string, (IntPtr Font, IReadOnlyDictionary<char, char> Instead)> _editFonts = new(StringComparer.Ordinal);

    private void CloseEditFonts()
    {
        foreach (var f in _editFonts.Values) FPDFFont_Close(f.Font);
        _editFonts.Clear();
    }

    private sealed record PieceObject(TextBlockBuilder.Piece Piece, IntPtr Object, IntPtr Font, bool Bold, bool Italic, uint Rgb, string FontName, float Stretch, float Origin);

    public TextBlockInfo[] GetTextBlocks(int pageIndex)
    {
        RequireDocument();
        RequirePage(pageIndex);
        var (page, owned) = ReadPage(pageIndex);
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
            if (owned) FPDF_ClosePage(page);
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
            list.Add(new PieceObject(piece, obj, font, bold, italic, rgb, name, Math.Clamp(m.A / m.D, 0.2f, 5f), m.E));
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

        IntPtr page = EditPage(request.PageIndex);
        IntPtr text = FPDFText_LoadPage(page);
        BeginStep(request.PageIndex);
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
            float size = (float)main.Piece.Size; // el del párrafo viene redondeado: usarlo cambiaba la letra en cada edición

            // Fuente: la misma si tiene todas las letras nuevas; si no, una estándar parecida (cubre español).
            string newText = request.NewText.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\t', ' ');
            var pen = MakePen(main.Font, KnownLetters(pieces, main.Font), newText, size, main.Stretch, request.FallbackName, request.FallbackFont, request.OnlyMissing);
            double Measure(string s) => pen.Measure(s);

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

            // Una letra no se dibuja justo donde parte: deja un aire a su izquierda. Poner el texto nuevo donde se ve la primera letra lo corría un poco en cada cambio.
            double Start(double seen) => members.Where(p => Math.Abs(p.Piece.X0 - seen) < 0.01).Select(p => p.Piece.X0 - p.Origin).Where(d => d > -size && d < size).Select(d => seen - d)
                .DefaultIfEmpty(seen).Min();
            double firstX = Start(block.FirstX0), leftX = Start(block.Left);

            // Copia para deshacer, antes de tocar la página (solo en documentos de tamaño normal).
            const bool undoable = true;

            foreach (var p in members)
            {
                RemoveRecorded(page, p.Object);
            }
            // Lo que está debajo del párrafo (en su columna) se corre para que no se encime, si cabe en la página.
            int moved = 0;
            bool noRoom = false;
            if (request.PushBelow && Math.Abs(delta) > 0.5)
            {
                var below = ObjectsBelow(page, block, members.Select(p => p.Object).ToHashSet());
                double pageBottom = ColumnBottomLimit(page, block.Left, block.Right, members.Select(p => p.Object).ToHashSet());
                double lowest = below.Count > 0 ? below.Min(o => o.Bottom) : double.MaxValue;
                if (below.Count > 0 && delta > 0 && lowest - delta < pageBottom) noRoom = true;
                else
                {
                    foreach (var o in below) TransformRecorded(o.Object, 1, 0, 0, 1, 0, -delta);
                    moved = below.Count;
                }
            }

            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Text.Length == 0) continue;
                InsertTextLine(page, pen, main.Rgb, lines[i].Text, i == 0 ? firstX : leftX, baselines[i]);
            }
            WriteStep(page);
            return new TextEditResult(pen.Substitute, block.Lines.Count, lines.Count, undoable, moved, noRoom, CommitStep());
        }
        catch
        {
            if (text != IntPtr.Zero) { FPDFText_ClosePage(text); text = IntPtr.Zero; }
            RollbackStep();
            throw;
        }
        finally
        {
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
        }
    }

    /// <summary>Las letras que esa fuente ya escribe en la página: si están ahí, seguro que las tiene.</summary>
    private static HashSet<char> KnownLetters(IEnumerable<PieceObject> pieces, IntPtr font) =>
        [' ', .. pieces.Where(p => p.Font == font).SelectMany(p => p.Piece.Text)];

    /// <summary>
    /// Si la fuente original puede escribir esta letra. No hay cómo preguntárselo a una incrustada, que suele venir incompleta: solo cuentan las letras que ya
    /// escribió. Sin incrustar sirve además el ASCII imprimible (toda codificación lo tiene); una tilde, ñ o € que no aparecía puede no estar en su codificación.
    /// </summary>
    private static bool CanWrite(char c, IntPtr font, HashSet<char> known) =>
        font != IntPtr.Zero && (known.Contains(c) || c == '\n' || (c is >= ' ' and <= '~' && FPDFFont_GetIsEmbedded(font) == 0));

    public CheckLettersResult CheckLetters(CheckLettersRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        var (page, owned) = ReadPage(request.PageIndex);
        IntPtr text = FPDFText_LoadPage(page);
        try
        {
            var pieces = ReadTextPieces(page, text);
            var blocks = TextBlockBuilder.Build([.. pieces.Select(p => p.Piece)]);
            if (request.BlockId >= blocks.Count) throw new EngineException(WorkerErrorCode.InvalidRequest, "La página cambió mientras se editaba. Vuelva a hacer clic en el párrafo.");
            var block = blocks[request.BlockId];
            var used = block.Pieces.Select(p => p.Index).ToHashSet();
            IntPtr font = pieces.First(p => used.Contains(p.Piece.Index) && p.Piece.FontKey == block.FontKey).Font;
            var known = KnownLetters(pieces, font);
            var missing = new StringBuilder();
            foreach (var rune in request.Text.EnumerateRunes())
            {
                string letter = rune.ToString();
                if (Rune.IsControl(rune) || Rune.IsWhiteSpace(rune) || letter.All(c => CanWrite(c, font, known)) || missing.ToString().Contains(letter, StringComparison.Ordinal)) continue;
                missing.Append(letter);
            }
            return new CheckLettersResult(missing.ToString(), font != IntPtr.Zero && FPDFFont_GetIsEmbedded(font) != 0);
        }
        finally
        {
            if (text != IntPtr.Zero) FPDFText_ClosePage(text);
            if (owned) FPDF_ClosePage(page);
        }
    }

    /// <summary>
    /// Con qué se escribe: una fuente para todo o, si se pidió, la original y otra solo para las letras que le faltan. <see cref="Stretch"/> es lo ancho que venía
    /// el texto (1: normal): muchos PDF estrechan un poco la letra para que quepa.
    /// </summary>
    private sealed record Pen(IntPtr Main, IntPtr Other, HashSet<char> Known, float Size, float Stretch, string Substitute, IReadOnlyDictionary<char, char>? Instead = null)
    {
        // El tamaño que se informa es el promedio de alto y ancho; aquí hace falta el alto.
        public float Height { get; } = Size / MathF.Sqrt(Stretch);

        public IntPtr For(char c) => Other == IntPtr.Zero || CanWrite(c, Main, Known) ? Main : Other;

        public double Measure(string s)
        {
            double total = 0;
            foreach (char c in s) total += FPDFFont_GetGlyphWidth(For(c), Code(For(c), c), Height, out float w) != 0 && w > 0 ? w : Height * 0.5;
            return total * Stretch;
        }

        /// <summary>En la fuente de Windows cada dibujo tiene un solo código: lo que comparte dibujo se escribe con el corriente (<see cref="FontCodes"/>).</summary>
        private char Code(IntPtr font, char c) => Instead is not null && font == (Other == IntPtr.Zero ? Main : Other) && Instead.TryGetValue(c, out char same) ? same : c;

        public string Written(IntPtr font, string part) => string.Concat(part.Select(c => Code(font, c)));

        /// <summary>Tramos seguidos con la misma fuente. Un espacio sigue en la del tramo donde está.</summary>
        public IEnumerable<(IntPtr Font, string Text)> Runs(string line)
        {
            int from = 0;
            for (int i = 1; i <= line.Length; i++)
            {
                if (i < line.Length && (line[i] == ' ' || For(line[i]) == For(line[from]))) continue;
                yield return (For(line[from]), line[from..i]);
                from = i;
            }
        }
    }

    /// <summary>
    /// La fuente original si puede escribir todo; si no, la TrueType de Windows que envió la ventana (incrustada una sola vez por documento), para todo el texto o solo
    /// para lo que falta. Si esa tampoco tiene alguna letra se dice cuál y no se cambia nada: quedaría un cuadrito o un hueco.
    /// </summary>
    private Pen MakePen(IntPtr original, HashSet<char> known, string text, float size, float stretch, string fallbackName, byte[]? fallback, bool onlyMissing)
    {
        if (text.All(c => CanWrite(c, original, known))) return new Pen(original, IntPtr.Zero, known, size, stretch, "");
        // Las fuentes estándar del PDF no sirven aquí: según la página, PDFium puede leer sus tildes con otra
        // codificación. Una TrueType incrustada (Unicode) escribe y se lee igual en cualquier lector.
        if (fallback is not { Length: > 0 } data || fallbackName.Length == 0)
        {
            throw new EngineException(WorkerErrorCode.InvalidRequest, "La fuente del párrafo no tiene todas las letras nuevas y no se encontró otra para reemplazarla.");
        }
        bool mixed = onlyMissing && original != IntPtr.Zero;
        using (var letters = new BoxLetters("Helvetica", data)) letters.Require(text.Where(c => !mixed || !CanWrite(c, original, known)), standard: false);
        if (!_editFonts.TryGetValue(fallbackName, out var added))
        {
            var (unique, instead) = FontCodes.Unique(data);
            added = (FPDFText_LoadFont(_document, unique, (uint)unique.Length, FPDF_FONT_TRUETYPE, 1), instead);
            if (added.Font == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo usar la fuente {fallbackName}.");
            _editFonts[fallbackName] = added;
        }
        return mixed ? new Pen(original, added.Font, known, size, stretch, fallbackName, added.Instead) : new Pen(added.Font, IntPtr.Zero, known, size, stretch, fallbackName, added.Instead);
    }

    /// <summary>Escribe una línea de texto con su línea base en (x, baseline).</summary>
    private void InsertTextLine(IntPtr page, Pen pen, uint rgb, string line, double x, double baseline)
    {
        foreach (var (font, part) in pen.Runs(line))
        {
            IntPtr obj = FPDFPageObj_CreateTextObj(_document, font, pen.Height);
            if (obj == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo escribir el texto nuevo.");
            if (FPDFText_SetText(obj, pen.Written(font, part)) == 0)
            {
                FPDFPageObj_Destroy(obj);
                throw new EngineException(WorkerErrorCode.PageError, "No se pudo escribir el texto nuevo.");
            }
            FPDFPageObj_SetFillColor(obj, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF, 255);
            FPDFPageObj_Transform(obj, pen.Stretch, 0, 0, 1, x, baseline);
            InsertRecorded(page, obj);
            x += pen.Measure(part);
        }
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
        int count = Math.Min(FPDFPage_CountObjects(page), 200_000);
        for (int i = 0; i < count; i++)
        {
            IntPtr obj = FPDFPage_GetObject(page, i);
            if (obj == IntPtr.Zero || exclude.Contains(obj)) continue;
            if (FPDFPageObj_GetBounds(obj, out float l, out float b, out float r, out float t) == 0) continue;
            if ((r - l) * (t - b) > 0.85 * pageW * pageH) continue;       // fondo
            if (t > block.Bottom + 0.5) continue;                          // no está entero debajo
            if (IsFooter(box, obj, b, t)) continue;                        // pie de página
            if (r < block.Left - 2 || l > block.Right + 2) continue;       // otra columna
            list.Add(new BelowObject(obj, b));
        }
        return list;
    }

    /// <summary>Límite inferior del contenido: lo que queda por debajo se considera pie de página (6 % del alto).</summary>
    private static double PageBottomLimit(IntPtr page)
    {
        if (FPDF_GetPageBoundingBox(page, out var box) == 0) return 0;
        return FooterLine(box);
    }

    private static double FooterLine(FS_RECTF box) => box.Bottom + 0.06 * (box.Top - box.Bottom);

    /// <summary>
    /// Pie de página: lo que está bajo su límite y también el adorno o logotipo que solo asoma por encima (muchas veces, con
    /// su borde transparente). Eso no se corre y no impide correr lo demás. Un texto que asoma puede ser la última línea del
    /// contenido: cuenta como contenido.
    /// </summary>
    private static bool IsFooter(FS_RECTF box, IntPtr obj, double bottom, double top) =>
        top < FooterLine(box) || (bottom < FooterLine(box) && (bottom + top) / 2 < box.Bottom + 0.10 * (box.Top - box.Bottom) &&
            FPDFPageObj_GetType(obj) != FPDF_PAGEOBJ_TEXT);

    /// <summary>
    /// Hasta dónde puede bajar el contenido de una columna: el límite del pie de página, o la mitad del adorno que asoma si
    /// queda más arriba (su borde suele ser transparente).
    /// </summary>
    private static double ColumnBottomLimit(IntPtr page, double left, double right, HashSet<IntPtr> exclude)
    {
        if (FPDF_GetPageBoundingBox(page, out var box) == 0) return 0;
        double limit = FooterLine(box);
        int count = Math.Min(FPDFPage_CountObjects(page), 200_000);
        for (int i = 0; i < count; i++)
        {
            IntPtr obj = FPDFPage_GetObject(page, i);
            if (obj == IntPtr.Zero || exclude.Contains(obj)) continue;
            if (FPDFPageObj_GetBounds(obj, out float l, out float b, out float r, out float t) == 0) continue;
            if (t < FooterLine(box) || !IsFooter(box, obj, b, t) || r < left - 2 || l > right + 2) continue;
            limit = Math.Max(limit, (b + t) / 2);
        }
        return limit;
    }
}
