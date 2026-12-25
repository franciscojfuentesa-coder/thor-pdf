using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Conversion;

/// <summary>
/// Escribe un documento de Word (.docx) a partir de sus páginas ya reconstruidas. No incluye autor, empresa, fechas, macros, plantillas ni contenido activo, y
/// sus únicos vínculos son a páginas web y correos que el PDF ya tenía.
/// </summary>
internal sealed partial class WordWriter
{
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    private const string Namespaces =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" " +
        "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" " +
        "xmlns:pic=\"http://schemas.openxmlformats.org/drawingml/2006/picture\" xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" " +
        "xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"";

    /// <summary>Lo que mide una línea corriente respecto de su letra, y cuánto de eso queda bajo la base.</summary>
    private const float Natural = 1.17f, Below = 0.21f;

    /// <summary>Margen a cada lado dentro de una celda.</summary>
    private const float CellPad = 3;

    /// <summary>Word no admite páginas ni posiciones de más de 22 pulgadas.</summary>
    private const float MaxPaper = 1584;

    private readonly DocumentModel _document;
    private readonly WordMode _mode;
    private readonly Func<string, bool> _hasFont;
    private readonly ConversionReport _report;
    private readonly Dictionary<ContentStyle, string> _fonts = [];
    private readonly List<Item> _body = [];
    private readonly List<(string Name, PictureData Data)> _media = [];
    private readonly Dictionary<string, int> _mediaByHash = [];
    private readonly List<string> _links = [];
    private readonly List<string> _headers = [], _footers = [];
    private int _drawings;

    private WordWriter(DocumentModel document, WordMode mode, Func<string, bool> hasFont, ConversionReport report)
    {
        (_document, _mode, _hasFont, _report) = (document, mode, hasFont, report);
    }

    public static byte[] Write(DocumentModel document, WordMode mode, Func<string, bool> hasFont, ConversionReport report)
    {
        var writer = new WordWriter(document, mode, hasFont, report);
        return writer.Write();
    }

    // ---------------------------------------------------------------- Piezas

    /// <summary>Algo del documento: un párrafo, o una tabla ya escrita.</summary>
    private sealed class Item
    {
        public string? Table;
        public string? Style;
        public bool PageBreak, ColumnBreak, KeepNext;
        public int Number;
        public float Before, After, Line, Left, Right, First;
        public string Rule = "auto", Align = "";
        public string Borders = "", Tabs = "", MarkFormat = "", Section = "";
        public readonly StringBuilder Runs = new();
    }

    private static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static int Twips(double points) => (int)Math.Round(points * 20);

    private static long Emu(double points) => (long)Math.Round(points * 12700);

    private static string Esc(string text) => System.Security.SecurityElement.Escape(OoxmlWriter.Clean(text)) ?? "";

    private static string Hex(int rgb) => (rgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);

    private static void Append(StringBuilder xml, Item p)
    {
        if (p.Table is not null)
        {
            xml.Append(p.Table);
            return;
        }
        xml.Append("<w:p><w:pPr>");
        if (p.Style is not null) xml.Append(CultureInfo.InvariantCulture, $"<w:pStyle w:val=\"{p.Style}\"/>");
        if (p.KeepNext) xml.Append("<w:keepNext/>");
        if (p.PageBreak) xml.Append("<w:pageBreakBefore/>");
        if (p.Number > 0) xml.Append(CultureInfo.InvariantCulture, $"<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"{p.Number}\"/></w:numPr>");
        xml.Append(p.Borders).Append(p.Tabs);
        if (p.Before > 0.04f || p.After > 0.04f || p.Line > 0)
        {
            xml.Append("<w:spacing");
            if (p.Before > 0.04f) xml.Append(CultureInfo.InvariantCulture, $" w:before=\"{Math.Min(31_680, Twips(p.Before))}\"");
            if (p.After > 0.04f) xml.Append(CultureInfo.InvariantCulture, $" w:after=\"{Math.Min(31_680, Twips(p.After))}\"");
            if (p.Line > 0) xml.Append(CultureInfo.InvariantCulture, $" w:line=\"{(p.Rule == "auto" ? (int)Math.Round(p.Line * 240) : Math.Max(20, Twips(p.Line)))}\" w:lineRule=\"{p.Rule}\"");
            xml.Append("/>");
        }
        int left = Twips(p.Left), right = Twips(p.Right), first = Twips(p.First);
        if (left != 0 || right != 0 || first != 0 || p.Number > 0)
        {
            xml.Append(CultureInfo.InvariantCulture, $"<w:ind w:left=\"{left}\" w:right=\"{right}\" {(first < 0 ? "w:hanging" : "w:firstLine")}=\"{Math.Abs(first)}\"/>");
        }
        if (p.Align.Length > 0) xml.Append(CultureInfo.InvariantCulture, $"<w:jc w:val=\"{p.Align}\"/>");
        if (p.MarkFormat.Length > 0) xml.Append("<w:rPr>").Append(p.MarkFormat).Append("</w:rPr>");
        xml.Append(p.Section).Append("</w:pPr>");
        if (p.ColumnBreak) xml.Append("<w:r><w:br w:type=\"column\"/></w:r>");
        xml.Append(p.Runs).Append("</w:p>");
    }

    /// <summary>Un párrafo sin texto y sin alto: sostiene una imagen, un cambio de sección o separa dos tablas.</summary>
    private static Item Spacer(float height = 1) => new() { Line = Math.Clamp(height, 1, 1500), Rule = "exact", MarkFormat = "<w:sz w:val=\"2\"/>" };

    // ---------------------------------------------------------------- Letras

    private string FontOf(ContentStyle style)
    {
        if (_fonts.TryGetValue(style, out string? font)) return font;
        string family = FontNames.Family(style.Font);
        font = family.Length == 0 ? FontNames.Nearest(style) : family;
        if (!_hasFont(font))
        {
            font = FontNames.Nearest(style);
            if (family.Length > 0) _report.Fonts[family] = font;
        }
        return _fonts[style] = font;
    }

    private sealed record Look(string Font, float Size, bool Bold, bool Italic, int Rgb);

    private Look _normal = new("Calibri", 11, false, false, 0);
    private readonly Look?[] _headings = new Look?[4];

    private Look LookOf(TextRun r) => new(FontOf(r.Style), MathF.Round(Math.Clamp(r.Size, 1, 1600) * 2) / 2, r.Style.Bold, r.Style.Italic, r.Style.Rgb & 0xFFFFFF);

    /// <summary>El aspecto más usado pasa a los estilos del documento: así, al cambiar «Normal» o «Título 1» en Word, cambia todo.</summary>
    private void ChooseStyles()
    {
        var weights = new Dictionary<(int Level, Look Look), int>();
        foreach (var p in _document.Pages.SelectMany(p => PageModel.Walk(p.Blocks)).OfType<ParagraphBlock>())
        {
            foreach (var r in p.Runs)
            {
                var key = (p.Heading, LookOf(r));
                weights[key] = weights.GetValueOrDefault(key) + r.Text.Length;
            }
        }
        for (int level = 0; level <= 3; level++)
        {
            var best = weights.Where(w => w.Key.Level == level).OrderByDescending(w => w.Value).Select(w => w.Key.Look).FirstOrDefault();
            if (level == 0 && best is not null) _normal = best with { Bold = false, Italic = false };
            _headings[level] = best;
        }
        _headings[0] = null;
    }

    private static void Format(StringBuilder xml, Look look, Look basis, TextRun? run = null)
    {
        if (look.Font != basis.Font) xml.Append(CultureInfo.InvariantCulture, $"<w:rFonts w:ascii=\"{Esc(look.Font)}\" w:hAnsi=\"{Esc(look.Font)}\" w:eastAsia=\"{Esc(look.Font)}\" w:cs=\"{Esc(look.Font)}\"/>");
        if (look.Bold != basis.Bold) xml.Append(look.Bold ? "<w:b/>" : "<w:b w:val=\"0\"/>");
        if (look.Italic != basis.Italic) xml.Append(look.Italic ? "<w:i/>" : "<w:i w:val=\"0\"/>");
        if (run is { Strike: true }) xml.Append("<w:strike/>");
        if (look.Rgb != basis.Rgb) xml.Append(CultureInfo.InvariantCulture, $"<w:color w:val=\"{Hex(look.Rgb)}\"/>");
        if (look.Size != basis.Size) xml.Append(CultureInfo.InvariantCulture, $"<w:sz w:val=\"{(int)(look.Size * 2)}\"/><w:szCs w:val=\"{(int)(look.Size * 2)}\"/>");
        if (run is { Underline: true }) xml.Append("<w:u w:val=\"single\"/>");
        if (run is { Back: >= 0 }) xml.Append(CultureInfo.InvariantCulture, $"<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{Hex(run.Back)}\"/>");
        if (run is { Raise: not 0 }) xml.Append(run.Raise > 0 ? "<w:vertAlign w:val=\"superscript\"/>" : "<w:vertAlign w:val=\"subscript\"/>");
    }

    /// <param name="breaks">Dónde empieza cada línea del original, si hay que conservarlas.</param>
    /// <param name="links">Falso en encabezados y cuadros de texto, que llevarían sus vínculos en otro archivo.</param>
    private void Runs(StringBuilder xml, IReadOnlyList<TextRun> runs, float size, Look basis, int[]? breaks = null, bool links = true, bool fields = true)
    {
        string? open = null;
        int at = 0, next = 1;
        foreach (var run in runs)
        {
            string? link = links ? run.Link : null;
            if (link != open)
            {
                if (open is not null) xml.Append("</w:hyperlink>");
                if (link is not null) xml.Append(CultureInfo.InvariantCulture, $"<w:hyperlink r:id=\"{LinkId(link)}\">");
                open = link;
            }
            // Word achica solo lo volado: su tamaño es el del texto que lo rodea.
            var look = LookOf(run.Raise == 0 ? run : run with { Size = size });
            if (fields && run.Field != PageField.None) xml.Append(run.Field == PageField.Page ? "<w:fldSimple w:instr=\" PAGE \">" : "<w:fldSimple w:instr=\" NUMPAGES \">");
            xml.Append("<w:r>");
            var format = new StringBuilder();
            Format(format, look, basis, run);
            if (format.Length > 0) xml.Append("<w:rPr>").Append(format).Append("</w:rPr>");
            int from = 0;
            void Text(int to)
            {
                if (to > from) xml.Append("<w:t xml:space=\"preserve\">").Append(Esc(run.Text[from..to])).Append("</w:t>");
                from = to;
            }
            for (int i = 0; i < run.Text.Length; i++)
            {
                if (breaks is not null && next < breaks.Length && at + i == breaks[next])
                {
                    Text(i);
                    xml.Append("<w:br/>");
                    next++;
                }
                if (run.Text[i] != '\t') continue;
                Text(i);
                xml.Append("<w:tab/>");
                from = i + 1;
            }
            Text(run.Text.Length);
            at += run.Text.Length;
            xml.Append("</w:r>");
            if (fields && run.Field != PageField.None) xml.Append("</w:fldSimple>");
        }
        if (open is not null) xml.Append("</w:hyperlink>");
    }

    private string LinkId(string uri)
    {
        int i = _links.IndexOf(uri);
        if (i < 0)
        {
            i = _links.Count;
            _links.Add(uri);
        }
        return $"rLink{i + 1}";
    }

    // ---------------------------------------------------------------- Listas

    private sealed record ListDefinition(ListMark First, float Hanging, float Left);

    private readonly Dictionary<ParagraphBlock, int> _numbers = [];
    private readonly List<ListDefinition> _lists = [];

    /// <summary>
    /// Una lista es de verdad si sus números siguen uno a otro; así Word muestra los mismos que el original. Un «3.» suelto queda escrito como texto.
    /// </summary>
    private void FindLists()
    {
        var open = new List<(ListMark Last, List<ParagraphBlock> Members)>();
        foreach (var p in _document.Pages.SelectMany(p => PageModel.Walk(p.Blocks)).OfType<ParagraphBlock>())
        {
            if (p.Mark is not { } mark) continue;
            int found = -1;
            for (int i = open.Count - 1; i >= 0 && found < 0; i--)
            {
                var first = open[i].Members[^1];
                if (first.Heading != p.Heading || (p.Heading == 0 && Math.Abs(first.FirstX - p.FirstX) > 8)) continue;
                if (ListMarks.Continue(open[i].Last, mark) is not { } next) continue;
                (found, mark) = (i, next);
            }
            if (found < 0) open.Add((mark, [p]));
            else
            {
                open[found].Members.Add(p);
                open[found] = (mark, open[found].Members);
            }
        }
        foreach (var (last, members) in open)
        {
            if (last.Kind != ListKind.Bullet && members.Count < 2) continue;
            var first = members[0];
            var mark = last.Kind == ListKind.Bullet ? last : last with { Value = last.Value - members.Count + 1 };
            _lists.Add(new ListDefinition(mark, Math.Max(9, first.LeftX - first.FirstX), first.LeftX));
            foreach (var p in members) _numbers[p] = _lists.Count;
        }
    }

    private string Numbering()
    {
        var xml = new StringBuilder(Head).Append("<w:numbering xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">");
        for (int i = 0; i < _lists.Count; i++)
        {
            var (mark, hanging, _) = _lists[i];
            string format = mark.Kind switch
            {
                ListKind.Decimal => "decimal", ListKind.LowerLetter => "lowerLetter", ListKind.UpperLetter => "upperLetter", ListKind.LowerRoman => "lowerRoman", ListKind.UpperRoman => "upperRoman",
                _ => "bullet",
            };
            string text = mark.Kind == ListKind.Bullet ? mark.Text : mark.Prefix + "%1" + mark.Suffix;
            string font = "";
            if (mark.Kind == ListKind.Bullet && (mark.Text[0] >= '\uF000' || char.IsLetter(mark.Text[0]) || mark.Text[0] == '§'))
            {
                string name = mark.Text[0] == '\uF0B7' ? "Symbol" : mark.Text[0] == 'o' ? "Courier New" : "Wingdings";
                font = $"<w:rPr><w:rFonts w:ascii=\"{name}\" w:hAnsi=\"{name}\" w:cs=\"{name}\" w:hint=\"default\"/></w:rPr>";
                if (name == "Wingdings" && mark.Text[0] < '\uF000') text = ((char)(0xF000 + mark.Text[0])).ToString();
            }
            xml.Append(CultureInfo.InvariantCulture, $"<w:abstractNum w:abstractNumId=\"{i}\"><w:multiLevelType w:val=\"singleLevel\"/><w:lvl w:ilvl=\"0\"><w:start w:val=\"{Math.Max(1, mark.Value)}\"/><w:numFmt w:val=\"{format}\"/>")
               .Append(CultureInfo.InvariantCulture, $"<w:lvlText w:val=\"{Esc(text)}\"/><w:lvlJc w:val=\"left\"/><w:pPr><w:ind w:left=\"{Twips(hanging)}\" w:hanging=\"{Twips(hanging)}\"/></w:pPr>{font}</w:lvl></w:abstractNum>");
        }
        for (int i = 0; i < _lists.Count; i++) xml.Append(CultureInfo.InvariantCulture, $"<w:num w:numId=\"{i + 1}\"><w:abstractNumId w:val=\"{i}\"/></w:num>");
        return xml.Append("</w:numbering>").ToString();
    }

    // ---------------------------------------------------------------- Párrafos

    /// <summary>Escribe un párrafo entre dos bordes y deja <paramref name="y"/> donde termina.</summary>
    private Item Paragraph(ParagraphBlock p, float left, float right, ref float y, bool inCell = false)
    {
        var item = new Item();
        var basis = _normal;
        if (p.Heading > 0 && _headings[p.Heading] is { } heading)
        {
            item.Style = $"Heading{p.Heading}";
            item.KeepNext = _mode != WordMode.Layout;
            basis = heading;
        }

        // La distancia entre líneas: exacta solo si es menor que la natural, porque cortaría lo que sobresale.
        float size = p.Size, pitch = p.Pitch, top, height;
        if (_mode == WordMode.Editable)
        {
            item.Line = MathF.Round(Math.Clamp(pitch / (Natural * size), 0.9f, 3) * 20) / 20;
            if (Math.Abs(item.Line - 1) < 0.08f) item.Line = 0;
            top = p.FirstBaseline - (Natural - Below) * size;
            height = (p.Lines - 1) * pitch + Natural * size;
        }
        else if (p.Lines == 1 && inCell)
        {
            top = p.FirstBaseline - (Natural - Below) * size;
            height = Natural * size;
        }
        else if (pitch < Natural * size)
        {
            (item.Line, item.Rule) = (pitch, "exact");
            top = p.FirstBaseline - 0.8f * pitch;
            height = p.Lines * pitch;
        }
        else
        {
            (item.Line, item.Rule) = (pitch, "atLeast");
            top = p.FirstBaseline + Below * size - pitch;
            height = p.Lines * pitch;
        }
        item.Before = Math.Max(0, top - y);
        y += item.Before + height;
        if (_mode == WordMode.Editable)
        {
            item.Before = MathF.Round(Math.Min(item.Before, 2.5f * size));
            if (p.Heading > 0) item.Before = Math.Max(item.Before, MathF.Round(0.6f * size));
        }

        item.Align = p.Align switch { TextAlign.Center => "center", TextAlign.Right => "right", TextAlign.Justify => "both", _ => "" };
        bool listed = p.Mark is not null, hangs = listed && p.LeftX - p.FirstX > 0.5f * size;
        float start = hangs ? p.LeftX : p.Lines > 1 || listed ? p.LeftX : p.FirstX;
        if (p.Align is TextAlign.Left or TextAlign.Justify)
        {
            item.Left = Snap(start - left);
            item.First = p.Lines > 1 || listed ? Snap(p.FirstX - left) - item.Left : 0;
            // Una sangría enorme era lugar para una imagen que en texto corrido va en su propio renglón.
            if (_mode == WordMode.Editable && !inCell && !listed && item.Left > 0.12f * (right - left)) (item.Left, item.First) = (0, Math.Max(0, item.First));
            if (item.Left < 0) (item.Left, item.First) = (0, Math.Max(0, item.First));
        }
        // El borde derecho se respeta solo donde se nota: un texto justificado, o uno con sangría a los dos lados.
        float after = right - p.RightX;
        if (p.Align == TextAlign.Justify && after > 1) item.Right = Snap(after - 0.5f);
        else if (p.Align == TextAlign.Right && after > 2) item.Right = Snap(after);
        else if (p.Align == TextAlign.Center)
        {
            float shift = (p.FirstX + p.RightX) - (left + right); // centrado, pero no respecto de los márgenes
            if (p.Lines > 1) shift = p.Box.X0 + p.Box.X1 - (left + right);
            if (Math.Abs(shift) > 6) (item.Left, item.Right) = (Snap(Math.Max(0, shift)), Snap(Math.Max(0, -shift)));
        }
        // Una línea que casi llena el ancho no debe partirse porque la letra mida un pelo más.
        if (p.Lines == 1 && !inCell && item.Tabs.Length == 0 && p.Box.Width > 0.9f * (right - left)) item.Right -= 0.06f * (right - left);

        if (_numbers.TryGetValue(p, out int number))
        {
            item.Number = number;
            if (!hangs) item.First = Math.Min(item.First, -9);
        }
        else if (p.Mark is { } mark)
        {
            Runs(item.Runs, [p.Runs[0] with { Text = mark.Text + (hangs ? "\t" : " "), Link = null, Underline = false, Strike = false, Back = -1, Raise = 0 }], size, basis);
        }
        if (p.Tabs.Length > 0) item.Tabs = TabStops(p, left, right);
        Runs(item.Runs, p.Runs, size, basis);
        var markFormat = new StringBuilder();
        Format(markFormat, LookOf(p.Runs[0] with { Raise = 0, Size = size }), basis);
        item.MarkFormat = markFormat.ToString();
        return item;
    }

    /// <summary>Medio punto de más o de menos es ruido de la medición, no una sangría.</summary>
    private static float Snap(float v) => Math.Abs(v) < 1.2f ? 0 : MathF.Round(v * 2) / 2;

    private static string TabStops(ParagraphBlock p, float left, float right)
    {
        var xml = new StringBuilder("<w:tabs>");
        foreach (float x in p.Tabs.Distinct().Order().Take(60))
        {
            bool last = x == p.Tabs.Max() && Math.Abs(p.RightX - right) < 6;
            xml.Append(CultureInfo.InvariantCulture, $"<w:tab w:val=\"{(last ? "right" : "left")}\" w:pos=\"{Twips(Math.Max(1, (last ? p.RightX : x) - left))}\"/>");
        }
        return xml.Append("</w:tabs>").ToString();
    }

    // ---------------------------------------------------------------- Tablas

    private string TableXml(TableBlock t, float left, float room, bool floating)
    {
        var xml = new StringBuilder("<w:tbl><w:tblPr>");
        if (floating)
        {
            xml.Append(CultureInfo.InvariantCulture, $"<w:tblpPr w:leftFromText=\"0\" w:rightFromText=\"0\" w:vertAnchor=\"page\" w:horzAnchor=\"page\" w:tblpX=\"{Math.Max(1, Twips(t.Xs[0]))}\" w:tblpY=\"{Math.Max(1, Twips(t.Ys[0]))}\"/><w:tblOverlap w:val=\"overlap\"/>");
        }
        // Lo que solo está puesto al lado puede usar el espacio hasta el margen: así un título no se parte.
        if (t.Kind == TableKind.Layout && room > t.Xs[^1]) t.Xs[^1] = room;
        // En texto corrido las filas crecen con lo que se escriba: el aire del original pasa a ser margen de las celdas.
        float air = _mode == WordMode.Editable && t.IsData ? Math.Clamp(((t.Ys[^1] - t.Ys[0]) / t.Rows - Natural * _document.BodySize) / 2, 0, 5) : 0;
        bool ruled = !floating && t.Kind is TableKind.Ruled or TableKind.Panel && t.Cells.Exists(c => c.Borders.Left);
        xml.Append(CultureInfo.InvariantCulture, $"<w:tblW w:w=\"{Twips(t.Xs[^1] - t.Xs[0])}\" w:type=\"dxa\"/>");
        if (!floating && Math.Abs(t.Xs[0] - left) > 0.5f) xml.Append(CultureInfo.InvariantCulture, $"<w:tblInd w:w=\"{Twips(t.Xs[0] - left)}\" w:type=\"dxa\"/>");
        if (ruled)
        {
            xml.Append("<w:tblBorders>");
            foreach (string side in (ReadOnlySpan<string>)["top", "left", "bottom", "right", "insideH", "insideV"])
            {
                xml.Append(CultureInfo.InvariantCulture, $"<w:{side} w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"{Hex(t.BorderRgb)}\"/>");
            }
            xml.Append("</w:tblBorders>");
        }
        xml.Append(CultureInfo.InvariantCulture, $"<w:tblLayout w:type=\"fixed\"/><w:tblCellMar><w:top w:w=\"{Twips(air)}\" w:type=\"dxa\"/><w:left w:w=\"{Twips(CellPad)}\" w:type=\"dxa\"/><w:bottom w:w=\"{Twips(air)}\" w:type=\"dxa\"/><w:right w:w=\"{Twips(CellPad)}\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr><w:tblGrid>");
        for (int c = 0; c < t.Columns; c++) xml.Append(CultureInfo.InvariantCulture, $"<w:gridCol w:w=\"{Twips(t.Xs[c + 1]) - Twips(t.Xs[c])}\"/>");
        xml.Append("</w:tblGrid>");

        var owner = new TableCell?[t.Rows, t.Columns];
        foreach (var cell in t.Cells)
        {
            for (int r = cell.Row; r < Math.Min(t.Rows, cell.Row + cell.RowSpan); r++) for (int c = cell.Column; c < Math.Min(t.Columns, cell.Column + cell.ColumnSpan); c++) owner[r, c] = cell;
        }
        bool title = t.IsData && t.Rows > 2 && HasHeader(t);
        for (int r = 0; r < t.Rows; r++)
        {
            xml.Append("<w:tr><w:trPr><w:cantSplit/>");
            if (_mode != WordMode.Editable && t.Kind != TableKind.Layout) xml.Append(CultureInfo.InvariantCulture, $"<w:trHeight w:val=\"{Math.Max(20, Twips(t.Ys[r + 1]) - Twips(t.Ys[r]))}\" w:hRule=\"{(floating ? "exact" : "atLeast")}\"/>");
            if (title && r == 0) xml.Append("<w:tblHeader/>");
            xml.Append("</w:trPr>");
            for (int c = 0; c < t.Columns;)
            {
                var cell = owner[r, c];
                int span = Math.Max(1, cell is null ? 1 : cell.Column + cell.ColumnSpan - c);
                xml.Append(CultureInfo.InvariantCulture, $"<w:tc><w:tcPr><w:tcW w:w=\"{Twips(t.Xs[Math.Min(t.Columns, c + span)]) - Twips(t.Xs[c])}\" w:type=\"dxa\"/>");
                if (span > 1) xml.Append(CultureInfo.InvariantCulture, $"<w:gridSpan w:val=\"{span}\"/>");
                if (cell is { RowSpan: > 1 }) xml.Append(cell.Row == r ? "<w:vMerge w:val=\"restart\"/>" : "<w:vMerge/>");
                if (!floating && t.Kind == TableKind.Open && cell is { } o && (o.Borders.Top || o.Borders.Bottom))
                {
                    string line = $"w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"{Hex(t.BorderRgb)}\"/>";
                    xml.Append("<w:tcBorders>").Append(o.Borders.Top ? "<w:top " + line : "").Append(o.Borders.Bottom ? "<w:bottom " + line : "").Append("</w:tcBorders>");
                }
                if (!floating && cell is { Back: >= 0 }) xml.Append(CultureInfo.InvariantCulture, $"<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"{Hex(cell.Back)}\"/>");
                bool middle = false;
                var content = cell is null || cell.Row != r ? [] : Cell(t, cell, floating, out middle);
                if (middle) xml.Append("<w:vAlign w:val=\"center\"/>");
                xml.Append("</w:tcPr>");
                foreach (var item in content) Append(xml, item);
                if (content.Count == 0 || content[^1].Table is not null) xml.Append(content.Count == 0 ? "<w:p/>" : "<w:p><w:pPr><w:spacing w:line=\"20\" w:lineRule=\"exact\"/></w:pPr></w:p>");
                xml.Append("</w:tc>");
                c += span;
            }
            xml.Append("</w:tr>");
        }
        return xml.Append("</w:tbl>").ToString();
    }

    private List<Item> Cell(TableBlock t, TableCell cell, bool floating, out bool middle)
    {
        middle = false;
        float y = cell.Box.Y0;
        if (cell.Blocks.Count == 0) return [];
        var inside = Box.Of(cell.Blocks.Select(b => b.Box));
        float above = inside.Y0 - cell.Box.Y0, under = cell.Box.Y1 - inside.Y1;
        middle = !floating && t.Kind != TableKind.Layout && Math.Abs(above - under) <= Math.Max(3, 0.2f * cell.Box.Height);
        if (middle) y = inside.Y0;
        var items = new List<Item>();
        float right = (cell.Column + cell.ColumnSpan == t.Columns ? Math.Max(cell.Box.X1, t.Xs[^1]) : cell.Box.X1) - CellPad;
        foreach (var block in cell.Blocks) Place(items, block, cell.Box.X0 + CellPad, right, ref y, true);
        if (middle && items.Count > 0) items[0].Before = 0;
        return items;
    }

    /// <summary>La primera fila es de títulos si se distingue de las demás: por su fondo, su negrita, o por tener solo palabras sobre columnas de números.</summary>
    internal static bool HasHeader(TableBlock t)
    {
        var first = t.Cells.Where(c => c.Row == 0).ToList();
        var rest = t.Cells.Where(c => c.Row > 0 && c.Text.Length > 0).ToList();
        if (rest.Count == 0 || first.Count(c => c.Text.Length > 0) * 2 < t.Columns) return false;
        static bool Bold(TableCell c) => c.Blocks.OfType<ParagraphBlock>().SelectMany(p => p.Runs).All(r => r.Style.Bold);
        if (first.TrueForAll(c => c.Text.Length == 0 || Bold(c)) && rest.Count(Bold) * 2 < rest.Count) return true;
        if (first.TrueForAll(c => c.Back >= 0) && rest.Count(c => c.Back == first[0].Back) * 2 < rest.Count) return true;
        return !first.Exists(c => c.Text.Any(char.IsDigit)) && rest.Count(c => c.Text.Any(char.IsDigit)) * 3 > rest.Count;
    }

    // ---------------------------------------------------------------- Imágenes

    private string? PictureXml(FigureBlock f, Box box)
    {
        if (f.Picture is not { } picture) return null;
        string hash = Convert.ToHexString(SHA256.HashData(picture.Data));
        if (!_mediaByHash.TryGetValue(hash, out int index))
        {
            _media.Add(($"image{_media.Count + 1}.{(picture.IsJpeg ? "jpeg" : "png")}", picture));
            _mediaByHash[hash] = index = _media.Count;
        }
        int id = ++_drawings;
        long w = Math.Max(1, Emu(box.Width)), h = Math.Max(1, Emu(box.Height));
        string about = f.Labels.Length > 0 ? $" descr=\"{Esc(f.Labels.Length > 250 ? f.Labels[..250] : f.Labels)}\"" : "";
        return string.Create(CultureInfo.InvariantCulture,
            $"<wp:extent cx=\"{w}\" cy=\"{h}\"/>|<wp:docPr id=\"{id}\" name=\"Imagen {id}\"{about}/><wp:cNvGraphicFramePr><a:graphicFrameLocks noChangeAspect=\"1\"/></wp:cNvGraphicFramePr>" +
            $"<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/picture\"><pic:pic><pic:nvPicPr><pic:cNvPr id=\"{id}\" name=\"{_media[index - 1].Name}\"/><pic:cNvPicPr/></pic:nvPicPr>" +
            $"<pic:blipFill><a:blip r:embed=\"rImage{index}\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill><pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{w}\" cy=\"{h}\"/></a:xfrm>" +
            $"<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr></pic:pic></a:graphicData></a:graphic>");
    }

    private static string Anchor(Box box, string parts, bool behind, bool wrap, int order)
    {
        string[] piece = parts.Split('|', 2);
        return string.Create(CultureInfo.InvariantCulture,
            $"<wp:anchor distT=\"0\" distB=\"0\" distL=\"{(wrap ? 63500 : 0)}\" distR=\"{(wrap ? 63500 : 0)}\" simplePos=\"0\" relativeHeight=\"{order + 1}\" behindDoc=\"{(behind ? 1 : 0)}\" locked=\"0\" layoutInCell=\"1\" allowOverlap=\"1\">" +
            $"<wp:simplePos x=\"0\" y=\"0\"/><wp:positionH relativeFrom=\"page\"><wp:posOffset>{Emu(box.X0)}</wp:posOffset></wp:positionH><wp:positionV relativeFrom=\"page\"><wp:posOffset>{Emu(box.Y0)}</wp:posOffset></wp:positionV>" +
            $"{piece[0]}<wp:effectExtent l=\"0\" t=\"0\" r=\"0\" b=\"0\"/>{(wrap ? "<wp:wrapSquare wrapText=\"bothSides\"/>" : "<wp:wrapNone/>")}{piece[1]}</wp:anchor>");
    }

    private Item? Figure(FigureBlock f, float left, float right, ref float y)
    {
        var box = f.Box;
        // Dentro de una celda angosta se achica entera, sin deformarla.
        float room = right - Math.Max(left, box.X0);
        if (box.Width > room + 2 && room > 5) box = new Box(box.X0, box.Y0, box.X0 + room, box.Y0 + box.Height * room / box.Width);
        if (PictureXml(f, box) is not { } xml) return null;
        string[] piece = xml.Split('|', 2);
        var item = new Item { Before = Math.Max(0, box.Y0 - y), MarkFormat = "<w:sz w:val=\"2\"/>" };
        float before = box.X0 - left, after = right - box.X1;
        if (before > 4 && Math.Abs(before - after) < (_mode == WordMode.Editable ? 10 : 4)) item.Align = "center";
        else item.Left = Snap(Math.Max(0, before));
        item.Runs.Append("<w:r><w:rPr><w:sz w:val=\"2\"/></w:rPr><w:drawing><wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\">").Append(piece[0]).Append(piece[1]).Append("</wp:inline></w:drawing></w:r>");
        y = Math.Max(y, box.Y0) + box.Height + 0.3f;
        if (_mode == WordMode.Editable)
        {
            item.Before = Math.Clamp(item.Before, 4, 14);
            item.After = 4;
            if (item.Align.Length == 0 && !(room < f.Box.Width)) item.Left = 0;
        }
        return item;
    }

    /// <summary>Un cuadro de texto en un lugar fijo de la página.</summary>
    private string TextBox(Box box, string content, string vertical = "horz", float turn = 0)
    {
        int id = ++_drawings;
        long w = Math.Max(1, Emu(box.Width)), h = Math.Max(1, Emu(box.Height));
        string parts = string.Create(CultureInfo.InvariantCulture,
            $"<wp:extent cx=\"{w}\" cy=\"{h}\"/>|<wp:docPr id=\"{id}\" name=\"Texto {id}\"/><wp:cNvGraphicFramePr/><a:graphic><a:graphicData uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"><wps:wsp><wps:cNvSpPr txBox=\"1\"/><wps:spPr>" +
            $"<a:xfrm{(turn == 0 ? "" : $" rot=\"{(long)Math.Round(((-turn % 360 + 360) % 360) * 60000)}\"")}><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{w}\" cy=\"{h}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:noFill/><a:ln><a:noFill/></a:ln></wps:spPr>" +
            $"<wps:txbx><w:txbxContent>{content}</w:txbxContent></wps:txbx><wps:bodyPr rot=\"0\" vert=\"{vertical}\" wrap=\"square\" lIns=\"0\" tIns=\"0\" rIns=\"0\" bIns=\"0\" anchor=\"t\"><a:noAutofit/></wps:bodyPr></wps:wsp></a:graphicData></a:graphic>");
        return "<w:r><mc:AlternateContent><mc:Choice Requires=\"wps\"><w:drawing>" + Anchor(box, parts, false, false, id) + "</w:drawing></mc:Choice><mc:Fallback/></mc:AlternateContent></w:r>";
    }

    private string Turned(RotatedText t)
    {
        float size = t.Runs.Max(r => r.Size);
        if (t.Stacked > 0)
        {
            var column = new StringBuilder();
            foreach (char letter in t.Runs[0].Text)
            {
                var one = new Item { Line = t.Stacked, Rule = "exact", Align = "center" };
                Runs(one.Runs, [t.Runs[0] with { Text = letter.ToString() }], size, _normal, links: false, fields: false);
                Append(column, one);
            }
            return TextBox(new Box(t.Box.X0 - 3, t.Box.Y0 - 2, t.Box.X1 + 3, t.Box.Y0 + t.Stacked * (t.Runs[0].Text.Length + 0.5f)), column.ToString());
        }
        var p = new Item { Line = 1.1f * size, Rule = "exact" };
        Runs(p.Runs, t.Runs, size, _normal, links: false, fields: false);
        var xml = new StringBuilder();
        Append(xml, p);
        int angle = ((t.Angle % 360) + 360) % 360;
        // De lado, Word escribe hacia arriba o hacia abajo dentro del cuadro; en cualquier otro ángulo se gira el cuadro entero.
        if (angle is 90 or 270) return TextBox(new Box(t.Box.X0, t.Box.Y0 - 6, t.Box.X1 + 2, t.Box.Y1 + 6), xml.ToString(), angle == 90 ? "vert270" : "vert");
        double rad = angle * Math.PI / 180, cos = Math.Abs(Math.Cos(rad)), sin = Math.Abs(Math.Sin(rad));
        float high = 1.25f * size, wide = (float)Math.Max(size, cos > sin ? (t.Box.Width - high * sin) / cos : (t.Box.Height - high * cos) / sin) * 1.12f;
        return TextBox(new Box(t.Box.CenterX - wide / 2, t.Box.CenterY - high / 2, t.Box.CenterX + wide / 2, t.Box.CenterY + high / 2), xml.ToString(), "horz", angle);
    }

    // ---------------------------------------------------------------- Colocar

    /// <summary>Agrega un bloque a una columna, a una celda o a la página.</summary>
    private void Place(List<Item> items, PageBlock block, float left, float right, ref float y, bool inCell = false)
    {
        switch (block)
        {
            case ParagraphBlock p:
                items.Add(Paragraph(p, left, right, ref y, inCell));
                break;
            case FigureBlock f when Figure(f, left, right, ref y) is { } item:
                items.Add(item);
                break;
            case RuleBlock r:
            {
                var line = Spacer();
                line.KeepNext = items.Count > 0 && items[^1].Style is { } above && above.StartsWith("Heading", StringComparison.Ordinal);
                line.Before = Math.Max(0, r.Box.CenterY - y - 0.5f);
                line.Left = Snap(Math.Max(0, r.Box.X0 - left));
                line.Right = Snap(Math.Max(0, right - r.Box.X1));
                line.Borders = $"<w:pBdr><w:top w:val=\"single\" w:sz=\"{Math.Clamp((int)Math.Round(r.Box.Height * 8), 4, 24)}\" w:space=\"0\" w:color=\"{Hex(r.Rgb)}\"/></w:pBdr>";
                y += line.Before + 1;
                items.Add(line);
                break;
            }
            case TableBlock { Kind: TableKind.Layout } t when _mode == WordMode.Editable:
                foreach (var b in t.Cells.SelectMany(c => c.Blocks)) Place(items, b, left, right, ref y, inCell);
                break;
            case TableBlock t:
            {
                float gap = t.Box.Y0 - y;
                if (_mode == WordMode.Editable) gap = Math.Min(gap, 12);
                // Dos tablas seguidas serían una sola para Word: hace falta algo entre medio.
                if (items.Count == 0 || items[^1].Table is not null) items.Add(Spacer(gap));
                else if (gap > 0.5f) items[^1].After = gap;
                items.Add(new Item { Table = TableXml(t, left, right, false) });
                y = Math.Max(y, t.Box.Y1);
                break;
            }
            case ColumnsBlock c:
                foreach (var b in c.Columns.SelectMany(x => x)) Place(items, b, left, right, ref y, inCell);
                break;
        }
    }
}
