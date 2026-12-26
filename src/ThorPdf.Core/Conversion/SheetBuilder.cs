using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Conversion;

/// <summary>
/// El aspecto de una celda. <paramref name="Align"/> null: el de Excel (texto a la izquierda, números a la derecha). <paramref name="Literal"/>: un texto que Excel tomaría por número o por
/// fórmula si alguien edita la celda.
/// </summary>
public sealed record SheetStyle(string Font, float Size, bool Bold = false, bool Italic = false, bool Underline = false, int Rgb = 0, int Back = -1, TextAlign? Align = null, bool Wrap = false,
    bool Left = false, bool Top = false, bool Right = false, bool Bottom = false, string Format = "", bool Literal = false);

public sealed record SheetCell(int Row, int Column, int RowSpan, int ColumnSpan, CellValue Value, SheetStyle Style);

/// <summary>Una hoja lista para escribirla. Los anchos y altos van en puntos; alto 0: el que decida Excel.</summary>
public sealed class Sheet
{
    public required string Name { get; init; }
    public List<float> Widths { get; } = [];
    public List<float> Heights { get; } = [];
    public List<SheetCell> Cells { get; } = [];

    /// <summary>Filas de arriba que quedan a la vista al desplazarse: los títulos de la tabla.</summary>
    public int Frozen { get; set; }
    public bool Landscape { get; init; }

    /// <summary>La página dibujada, si la hoja es solo una imagen, y su tamaño en puntos.</summary>
    public PictureData? Picture { get; init; }
    public float PictureWidth { get; init; }
    public float PictureHeight { get; init; }
}

/// <summary>Convierte las tablas y los párrafos de las páginas en hojas de cálculo.</summary>
internal sealed class SheetBuilder(DocumentModel document, NumberRegion? region, Func<string, bool> hasFont, ConversionReport report)
{
    /// <summary>Una tabla con las páginas de donde salió y, si es la suma de varias, con sus filas juntas.</summary>
    internal sealed class Table
    {
        public required int FirstPage { get; init; }
        public required int LastPage { get; set; }
        public required int Columns { get; init; }
        public required float[] Lefts { get; init; }
        public required float[] Rights { get; init; }
        public required bool Landscape { get; init; }
        public List<TableCell> Cells { get; } = [];
        public List<float> Heights { get; } = [];
        public int HeadRows { get; set; }
        public bool IsData { get; init; } = true;
        public int Rows => Heights.Count;
    }

    private readonly NumberRules _rules = CellReader.Learn(
        document.Pages.SelectMany(p => PageModel.Walk(p.Blocks)).OfType<TableBlock>().Where(t => t.IsData).SelectMany(t => t.Cells).Select(c => c.Text),
        new NumberRules(region?.DecimalMark, null, FromRegion: true));

    // ---------------------------------------------------------------- Las tablas

    internal Table From(TableBlock block, PageModel page)
    {
        var table = new Table
        {
            FirstPage = page.Index + 1, LastPage = page.Index + 1, Columns = block.Columns, Lefts = [.. block.Xs[..^1]], Rights = [.. block.Xs[1..]], Landscape = page.Width > page.Height, IsData = block.IsData,
        };
        table.Cells.AddRange(block.Cells);
        for (int r = 0; r < block.Rows; r++) table.Heights.Add(block.Ys[r + 1] - block.Ys[r]);
        table.HeadRows = block.IsData ? HeadOf(table) : 0;
        return table;
    }

    /// <summary>Las filas de títulos: la primera, y las que abarca, si se distingue de las demás por su aspecto o porque debajo hay cantidades y en ella no.</summary>
    private int HeadOf(Table t)
    {
        if (t.Rows < 2) return 0;
        var first = t.Cells.Where(c => c.Row == 0).ToList();
        int rows = first.Count == 0 ? 1 : first.Max(c => c.RowSpan);
        // «Montos» sobre «Enero» y «Febrero»: la segunda fila también es de títulos.
        if (rows == 1 && first.Exists(c => c.ColumnSpan > 1) && t.Rows > 2 && Texts(1).All(IsName)) rows = 2;
        if (rows >= t.Rows) return 0;
        var head = t.Cells.Where(c => c.Row < rows && c.Text.Length > 0).ToList();
        if (head.Count < 2 || !head.TrueForAll(c => IsName(c.Text) || c.Text.All(char.IsAsciiDigit))) return 0;
        var body = t.Cells.Where(c => c.Row >= rows && c.Text.Length > 0).ToList();
        bool different = head.TrueForAll(IsBold) && !body.TrueForAll(IsBold);
        different |= head.TrueForAll(c => c.Back >= 0) && body.Exists(c => c.Back < 0 || c.Back != head[0].Back);
        return different || body.Exists(c => !IsName(c.Text)) ? rows : 0;

        IEnumerable<string> Texts(int row) => t.Cells.Where(c => c.Row == row && c.Text.Length > 0).Select(c => c.Text);
        bool IsName(string text) => CellReader.Read(text, _rules, false, out bool doubtful, out _).IsText && !doubtful;
        static bool IsBold(TableCell c) => c.Blocks.OfType<ParagraphBlock>().SelectMany(p => p.Runs).Where(r => !string.IsNullOrWhiteSpace(r.Text)).All(r => r.Style.Bold);
    }

    /// <summary>Las tablas de todo el documento. Con <paramref name="join"/>, la que sigue en la página siguiente se une a la anterior, sin repetir sus títulos.</summary>
    internal List<Table> Tables(bool join)
    {
        var all = new List<Table>();
        Table? open = null; // la última cosa de la página anterior, si fue una tabla
        foreach (var page in document.Pages)
        {
            var blocks = Flat(page.Blocks).Where(b => b is not (RuleBlock or FigureBlock)).ToList();
            for (int i = 0; i < blocks.Count; i++)
            {
                if (blocks[i] is not TableBlock { IsData: true } block) continue;
                var table = From(block, page);
                if (join && i == 0 && open is not null && Append(open, table))
                {
                    report.JoinedTables++;
                    if (blocks.Count > 1) open = null;
                    continue;
                }
                all.Add(table);
                open = null;
                if (i == blocks.Count - 1) open = table;
            }
            if (blocks.Count == 0 || blocks[^1] is not TableBlock { IsData: true }) open = null;
        }
        return all;
    }

    private static IEnumerable<PageBlock> Flat(IEnumerable<PageBlock> blocks) => blocks.SelectMany(b => b switch
    {
        ColumnsBlock c => Flat(c.Columns.SelectMany(x => x)),
        TableBlock { IsData: false } t => Flat(t.Cells.SelectMany(c => c.Blocks)),
        _ => [b],
    });

    /// <summary>
    /// Une la continuación si sus columnas caen, una a una, sobre las de la primera parte: puede faltar una que en esa página quedó vacía, pero no haber una nueva. Con otros títulos es otra tabla.
    /// </summary>
    private static bool Append(Table table, Table next)
    {
        var map = new int[next.Columns];
        for (int c = 0; c < next.Columns; c++)
        {
            int best = -1;
            float most = 0;
            for (int k = 0; k < table.Columns; k++)
            {
                float over = Math.Min(table.Rights[k], next.Rights[c]) - Math.Max(table.Lefts[k], next.Lefts[c]);
                if (over > most) (best, most) = (k, over);
            }
            if (best < 0 || most < 0.4f * Math.Min(table.Rights[best] - table.Lefts[best], next.Rights[c] - next.Lefts[c]) || (c > 0 && best <= map[c - 1])) return false;
            map[c] = best;
        }
        if (next.Columns < table.Columns - 1 || next.Columns < 2) return false;
        int skip = 0;
        if (next.HeadRows > 0)
        {
            if (!Heads(next, c => map[c]).SequenceEqual(Heads(table, c => c))) return false;
            skip = next.HeadRows;
        }
        int at = table.Rows;
        foreach (var c in next.Cells.Where(c => c.Row >= skip))
        {
            int column = map[c.Column], last = map[c.Column + c.ColumnSpan - 1];
            table.Cells.Add(new TableCell { Row = at + c.Row - skip, Column = column, RowSpan = c.RowSpan, ColumnSpan = last - column + 1, Box = c.Box, Blocks = c.Blocks, Back = c.Back, Borders = c.Borders });
        }
        table.Heights.AddRange(next.Heights.Skip(skip));
        table.LastPage = next.LastPage;
        return true;

        static IEnumerable<(int, int, string)> Heads(Table t, Func<int, int> column) =>
            t.Cells.Where(c => c.Row < t.HeadRows && c.Text.Length > 0).Select(c => (c.Row, column(c.Column), c.Text.Trim().ToUpperInvariant())).Order();
    }

    // ---------------------------------------------------------------- Las hojas

    /// <summary>Una hoja por tabla.</summary>
    internal List<Sheet> SheetsOf(List<Table> tables)
    {
        var sheets = new List<Sheet>();
        foreach (var t in tables)
        {
            int number = sheets.Count + 1;
            var sheet = new Sheet
            {
                Name = t.FirstPage == t.LastPage ? L.F($"Tabla {number} (pág. {t.FirstPage})") : L.F($"Tabla {number} (págs. {t.FirstPage}-{t.LastPage})"),
                Landscape = t.Landscape, Frozen = t.HeadRows,
            };
            Place(sheet, t, 0);
            Fit(sheet);
            sheets.Add(sheet);
            report.Tables++;
        }
        return sheets;
    }

    /// <summary>Todo lo escrito en la página, de arriba abajo: cada párrafo en una fila y cada tabla con sus columnas.</summary>
    internal Sheet SheetOf(PageModel page)
    {
        var sheet = new Sheet { Name = L.F($"Página {page.Index + 1}"), Landscape = page.Width > page.Height };
        var paragraphs = new List<(int Row, ParagraphBlock Block)>();
        int row = 0;
        foreach (var p in page.Header) paragraphs.Add((row++, p));
        if (row > 0) row++;
        Append(page.Blocks);
        foreach (var r in page.Rotated.Where(r => r.Runs.Count > 0)) Text(string.Concat(r.Runs.Select(x => x.Text)), r.Runs[0]);
        if (page.Footer.Count > 0 && row > 0) row++;
        foreach (var p in page.Footer) paragraphs.Add((row++, p));

        int columns = Math.Max(1, sheet.Widths.Count);
        if (sheet.Widths.Count == 0) sheet.Widths.Add(Math.Clamp(page.Width - 100, 200, 520)); // una hoja de solo texto: el ancho de la caja de texto
        Fit(sheet);
        float room = sheet.Widths.Sum();
        foreach (var (at, p) in paragraphs)
        {
            var (text, style) = Written([p], null);
            if (p.Mark is { } mark) text = mark.Text + " " + text;
            bool wide = Measure(text, style) > sheet.Widths[0];
            // Un párrafo largo ocupa el ancho de la tabla de su página, en vez de salirse de la pantalla.
            sheet.Cells.Add(new SheetCell(at, 0, 1, wide ? columns : 1, new CellValue(CellKind.Text, text), style with { Literal = Literal(text), Wrap = wide, Align = p.Align is TextAlign.Center && wide ? TextAlign.Center : null }));
            Row(sheet, at, wide ? Lines(text, style, room) * 1.3f * style.Size : 0);
        }
        return sheet;

        void Append(IEnumerable<PageBlock> blocks)
        {
            foreach (var b in blocks)
            {
                switch (b)
                {
                    case ParagraphBlock p:
                        if (p.Heading > 0 && row > 0) row++;
                        paragraphs.Add((row++, p));
                        break;
                    case ColumnsBlock c:
                        foreach (var column in c.Columns) Append(column);
                        break;
                    case TableBlock t when t.IsData || t.Cells.TrueForAll(c => c.Blocks.TrueForAll(x => x is ParagraphBlock or FigureBlock)):
                        if (t.IsData && row > 0) row++;
                        var table = From(t, page);
                        if (!t.IsData) table = Unstack(table);
                        Place(sheet, table, row);
                        row += table.Rows + (t.IsData ? 1 : 0);
                        if (t.IsData) report.Tables++;
                        break;
                    case TableBlock t:
                        foreach (var cell in t.Cells) Append(cell.Blocks);
                        break;
                    case FigureBlock { Labels.Length: > 0 } f:
                        Text(f.Labels, null);
                        break;
                }
            }
        }

        void Text(string text, TextRun? run)
        {
            sheet.Cells.Add(new SheetCell(row, 0, 1, 1, new CellValue(CellKind.Text, text), (run is null ? new SheetStyle("Calibri", 11) : StyleOf(run)) with { Literal = Literal(text) }));
            Row(sheet, row++, 0);
        }
    }

    /// <summary>Cosas puestas una al lado de la otra, sin ser una tabla: cada párrafo queda en su propia fila.</summary>
    private static Table Unstack(Table t)
    {
        var flat = new Table { FirstPage = t.FirstPage, LastPage = t.LastPage, Columns = t.Columns, Lefts = t.Lefts, Rights = t.Rights, Landscape = t.Landscape, IsData = false };
        for (int r = 0; r < t.Rows; r++)
        {
            int at = flat.Rows, tall = 1;
            foreach (var c in t.Cells.Where(c => c.Row == r))
            {
                int k = 0;
                foreach (var p in c.Blocks.OfType<ParagraphBlock>())
                {
                    flat.Cells.Add(new TableCell { Row = at + k++, Column = c.Column, ColumnSpan = c.ColumnSpan, Box = p.Box, Blocks = [p] });
                }
                tall = Math.Max(tall, k);
            }
            for (int k = 0; k < tall; k++) flat.Heights.Add(0);
        }
        return flat;
    }

    private void Place(Sheet sheet, Table t, int top)
    {
        for (int c = 0; c < t.Columns; c++)
        {
            float width = t.Rights[c] - t.Lefts[c];
            if (c < sheet.Widths.Count) sheet.Widths[c] = Math.Max(sheet.Widths[c], width);
            else sheet.Widths.Add(width);
        }
        var rules = new NumberRules[t.Columns];
        var codes = new bool[t.Columns];
        for (int c = 0; c < t.Columns; c++)
        {
            var texts = t.Cells.Where(x => x.Column == c && x.ColumnSpan == 1 && x.Row >= t.HeadRows).Select(x => x.Text).ToList();
            rules[c] = CellReader.Learn(texts, _rules);
            codes[c] = texts.Exists(CellReader.IsPadded) || t.Cells.Exists(x => x.Column == c && x.Row < t.HeadRows && CellReader.NamesCodes(x.Text));
        }
        for (int r = 0; r < t.Rows; r++) Row(sheet, top + r, t.IsData ? t.Heights[r] : 0);
        foreach (var c in t.Cells)
        {
            var (text, style) = Written(c.Blocks.OfType<ParagraphBlock>(), c);
            bool several = text.Contains('\n', StringComparison.Ordinal);
            var value = new CellValue(CellKind.Text, text);
            if (!several && text.Length > 0 && t.IsData)
            {
                value = CellReader.Read(text, rules[c.Column], codes[c.Column], out bool ambiguous, out bool byRegion);
                if (ambiguous) report.AmbiguousCells++;
                if (byRegion) report.CellsByRegion++;
            }
            bool drawn = c.Back >= 0 || c.Borders != default;
            if (text.Length == 0 && !drawn && c.RowSpan == 1 && c.ColumnSpan == 1) continue;
            sheet.Cells.Add(new SheetCell(top + c.Row, c.Column, c.RowSpan, c.ColumnSpan, value, style with { Align = style.Align ?? (value.IsText ? null : TextAlign.Left), Format = value.Format, Literal = value.IsText && Literal(text), Wrap = several }));
        }
    }

    private static void Row(Sheet sheet, int row, float height)
    {
        while (sheet.Heights.Count <= row) sheet.Heights.Add(0);
        sheet.Heights[row] = Math.Max(sheet.Heights[row], height);
    }

    /// <summary>
    /// Que todo quepa: un número en una columna angosta se ve como «####», y una palabra larga se corta. El ancho del PDF manda hasta donde alcance, y lo que aún no cabe se reparte en líneas.
    /// </summary>
    private static void Fit(Sheet sheet)
    {
        for (int c = 0; c < sheet.Widths.Count; c++)
        {
            float need = 28, most = 0;
            foreach (var cell in sheet.Cells.Where(x => x.Column == c && x.ColumnSpan == 1 && x.Value.Text.Length > 0))
            {
                if (!cell.Value.IsText) need = Math.Max(need, Measure(cell.Value.Text, cell.Style) * 1.1f + 6);
                else
                {
                    need = Math.Max(need, cell.Value.Text.Split(' ', '\n').Max(w => Measure(w, cell.Style)) + 6);
                    most = Math.Max(most, cell.Value.Text.Split('\n').Max(l => Measure(l, cell.Style)) + 6);
                }
            }
            // Si con un poco más de ancho todo cabe en una línea, mejor.
            float width = Math.Max(sheet.Widths[c], Math.Min(need, 400));
            sheet.Widths[c] = Math.Min(most <= 1.35f * width ? Math.Max(width, most) : width, 1200);
        }
        for (int i = 0; i < sheet.Cells.Count; i++)
        {
            var cell = sheet.Cells[i];
            if (!cell.Value.IsText || cell.Value.Text.Length == 0) continue;
            float room = sheet.Widths.Skip(cell.Column).Take(cell.ColumnSpan).Sum() - 4;
            int lines = Lines(cell.Value.Text, cell.Style, room);
            if (lines == 1) continue;
            sheet.Cells[i] = cell with { Style = cell.Style with { Wrap = true } };
            float need = lines * 1.3f * cell.Style.Size / cell.RowSpan;
            for (int r = cell.Row; r < cell.Row + cell.RowSpan; r++) Row(sheet, r, need);
        }
        // Un alto parecido al de una fila corriente no se fija: así Excel lo ajusta solo.
        for (int r = 0; r < sheet.Heights.Count; r++) if (sheet.Heights[r] is > 0 and < 16) sheet.Heights[r] = 0;
    }

    /// <summary>Lo que empieza como una fórmula, y los códigos y fechas que quedaron como texto.</summary>
    private static bool Literal(string text) => text.Length > 0 && (text[0] is '=' or '+' or '-' or '@' || (text.Length <= 40 && text.Any(char.IsAsciiDigit) && !text.Any(char.IsWhiteSpace)));

    private static float Measure(string text, SheetStyle style) => text.Length * style.Size * (style.Font is "Times New Roman" or "Cambria" or "Garamond" ? 0.46f : 0.51f) * (style.Bold ? 1.08f : 1);

    private static int Lines(string text, SheetStyle style, float room) => text.Split('\n').Sum(l => Math.Max(1, (int)Math.Ceiling(Measure(l, style) / Math.Max(room, 20) - 0.05f)));

    // ---------------------------------------------------------------- El aspecto

    private readonly Dictionary<string, string> _families = [];

    private string Family(ContentStyle style)
    {
        if (_families.TryGetValue(style.Font, out string? known)) return known;
        string family = FontNames.Family(style.Font);
        if (family.Length == 0) family = FontNames.Nearest(style);
        else if (!hasFont(family))
        {
            string near = FontNames.Nearest(style);
            report.Fonts[family] = near;
            family = near;
        }
        return _families[style.Font] = family;
    }

    private SheetStyle StyleOf(TextRun run) => new(Family(run.Style), Math.Clamp(MathF.Round(run.Size * 2) / 2, 1, 409), run.Style.Bold, run.Style.Italic, run.Underline, run.Style.Rgb);

    /// <summary>El texto de una celda y su aspecto: el que tiene la mayor parte de sus letras.</summary>
    private (string Text, SheetStyle Style) Written(IEnumerable<ParagraphBlock> paragraphs, TableCell? cell)
    {
        var list = paragraphs.ToList();
        string text = string.Join("\n", list.Select(p => (p.Mark is { } m && cell is not null ? m.Text + " " : "") + p.Text.Trim()));
        var main = list.SelectMany(p => p.Runs).Where(r => !string.IsNullOrWhiteSpace(r.Text)).GroupBy(StyleOf).MaxBy(g => g.Sum(r => r.Text.Length))?.Key ?? new SheetStyle("Calibri", 11);
        if (cell is null) return (text, main);
        return (text, main with { Back = cell.Back, Align = cell.Align is TextAlign.Center or TextAlign.Right ? cell.Align : null, Left = cell.Borders.Left, Top = cell.Borders.Top, Right = cell.Borders.Right, Bottom = cell.Borders.Bottom });
    }
}
