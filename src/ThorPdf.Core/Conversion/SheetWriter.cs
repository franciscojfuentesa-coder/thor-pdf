using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace ThorPdf.Core.Conversion;

/// <summary>
/// Escribe un libro de Excel sin dependencias. No hay fórmulas, macros, conexiones, vínculos ni metadatos: lo que el PDF traía escrito como «=…» se guarda como texto, y marcado para
/// que siga siéndolo aunque alguien edite la celda.
/// </summary>
public static class SheetWriter
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships",
        Types = "http://schemas.openxmlformats.org/package/2006/content-types", PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships",
        Drawing = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing", Art = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const int MaxCellChars = 32_767, MaxRows = 1_048_576, MaxColumns = 16_384;

    private static readonly XmlWriterSettings Settings = new() { Encoding = new UTF8Encoding(false), CheckCharacters = true };

    public static byte[] Write(IReadOnlyList<Sheet> sheets)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        if (sheets.Count == 0) throw new ArgumentException("Se necesita al menos una hoja.", nameof(sheets));
        var styles = new Styles();
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var pictures = sheets.Select((s, i) => (Sheet: s, Number: i + 1)).Where(x => x.Sheet.Picture is not null).ToList();
            Part(zip, "[Content_Types].xml", w =>
            {
                w.WriteStartElement("Types", Types);
                foreach (var (ext, type) in new[] { ("rels", "application/vnd.openxmlformats-package.relationships+xml"), ("xml", "application/xml"), ("png", "image/png"), ("jpeg", "image/jpeg") })
                {
                    Empty(w, "Default", Types, ("Extension", ext), ("ContentType", type));
                }
                Override("/xl/workbook.xml", "spreadsheetml.sheet.main");
                Override("/xl/styles.xml", "spreadsheetml.styles");
                for (int i = 1; i <= sheets.Count; i++) Override($"/xl/worksheets/sheet{i}.xml", "spreadsheetml.worksheet");
                foreach (var (_, n) in pictures) Override($"/xl/drawings/drawing{n}.xml", "drawing");
                w.WriteEndElement();
                void Override(string part, string type) => Empty(w, "Override", Types, ("PartName", part), ("ContentType", $"application/vnd.openxmlformats-officedocument.{type}+xml"));
            });
            Rels(zip, "_rels/.rels", ("officeDocument", "xl/workbook.xml"));
            string[] names = Names(sheets.Select(s => s.Name));
            Part(zip, "xl/workbook.xml", w =>
            {
                w.WriteStartElement("workbook", Main);
                w.WriteAttributeString("xmlns", "r", null, Rel);
                w.WriteStartElement("sheets", Main);
                for (int i = 0; i < sheets.Count; i++)
                {
                    w.WriteStartElement("sheet", Main);
                    w.WriteAttributeString("name", names[i]);
                    w.WriteAttributeString("sheetId", N(i + 1));
                    w.WriteAttributeString("id", Rel, $"rId{i + 1}");
                    w.WriteEndElement();
                }
                w.WriteEndElement();
                w.WriteEndElement();
            });
            Rels(zip, "xl/_rels/workbook.xml.rels", [.. Enumerable.Range(1, sheets.Count).Select(i => ("worksheet", $"worksheets/sheet{i}.xml")), ("styles", "styles.xml")]);
            for (int i = 0; i < sheets.Count; i++)
            {
                var sheet = sheets[i];
                Part(zip, $"xl/worksheets/sheet{i + 1}.xml", w => WriteSheet(w, sheet, styles, first: ReferenceEquals(sheet, sheets[0])));
            }
            foreach (var (sheet, n) in pictures)
            {
                string file = $"image{n}.{(sheet.Picture!.IsJpeg ? "jpeg" : "png")}";
                Rels(zip, $"xl/worksheets/_rels/sheet{n}.xml.rels", ("drawing", $"../drawings/drawing{n}.xml"));
                Rels(zip, $"xl/drawings/_rels/drawing{n}.xml.rels", ("image", $"../media/{file}"));
                Part(zip, $"xl/drawings/drawing{n}.xml", w => WriteDrawing(w, sheet));
                using var stream = zip.CreateEntry($"xl/media/{file}", CompressionLevel.NoCompression).Open();
                stream.Write(sheet.Picture.Data);
            }
            Part(zip, "xl/styles.xml", styles.Write); // al final: recién ahora se sabe cuáles se usaron
        }
        return ms.ToArray();
    }

    // ---------------------------------------------------------------- Una hoja

    private static void WriteSheet(XmlWriter w, Sheet sheet, Styles styles, bool first)
    {
        w.WriteStartElement("worksheet", Main);
        w.WriteAttributeString("xmlns", "r", null, Rel);
        w.WriteStartElement("sheetPr", Main);
        Empty(w, "pageSetUpPr", Main, ("fitToPage", "1"));
        w.WriteEndElement();
        w.WriteStartElement("sheetViews", Main);
        w.WriteStartElement("sheetView", Main);
        if (sheet.Picture is not null) w.WriteAttributeString("showGridLines", "0");
        if (first) w.WriteAttributeString("tabSelected", "1");
        w.WriteAttributeString("workbookViewId", "0");
        if (sheet.Frozen > 0 && sheet.Frozen < sheet.Heights.Count) Empty(w, "pane", Main, ("ySplit", N(sheet.Frozen)), ("topLeftCell", $"A{N(sheet.Frozen + 1)}"), ("activePane", "bottomLeft"), ("state", "frozen"));
        w.WriteEndElement();
        w.WriteEndElement();
        Empty(w, "sheetFormatPr", Main, ("defaultRowHeight", "15"));
        if (sheet.Widths.Count > 0)
        {
            w.WriteStartElement("cols", Main);
            for (int c = 0; c < Math.Min(sheet.Widths.Count, MaxColumns); c++)
            {
                // Excel mide en anchos de un dígito de la letra normal del libro: siete píxeles en Calibri 11, más cinco de margen.
                double width = Math.Clamp((sheet.Widths[c] * 96 / 72 + 5) / 7, 2, 255);
                Empty(w, "col", Main, ("min", N(c + 1)), ("max", N(c + 1)), ("width", F(Math.Round(width, 2))), ("customWidth", "1"));
            }
            w.WriteEndElement();
        }

        w.WriteStartElement("sheetData", Main);
        var merges = new List<string>();
        var placed = new SortedDictionary<int, SortedDictionary<int, (CellValue Value, int Style)>>();
        foreach (var cell in sheet.Cells)
        {
            int lastRow = cell.Row + cell.RowSpan - 1, lastColumn = cell.Column + cell.ColumnSpan - 1;
            if (lastRow >= MaxRows || lastColumn >= MaxColumns || cell.Row < 0 || cell.Column < 0) continue;
            int style = styles.Of(cell.Style);
            // Las celdas unidas repiten el aspecto en todas las que abarcan: si no, faltarían bordes.
            for (int r = cell.Row; r <= lastRow; r++)
            {
                if (!placed.TryGetValue(r, out var row)) placed[r] = row = [];
                for (int c = cell.Column; c <= lastColumn; c++) row[c] = (r == cell.Row && c == cell.Column ? cell.Value : new CellValue(CellKind.Text, ""), style);
            }
            if (lastRow > cell.Row || lastColumn > cell.Column) merges.Add($"{Name(cell.Row, cell.Column)}:{Name(lastRow, lastColumn)}");
        }
        for (int r = 0; r < Math.Min(sheet.Heights.Count, MaxRows); r++) if (sheet.Heights[r] > 0 && !placed.ContainsKey(r)) placed[r] = [];
        foreach (var (r, cells) in placed)
        {
            w.WriteStartElement("row", Main);
            w.WriteAttributeString("r", N(r + 1));
            if (r < sheet.Heights.Count && sheet.Heights[r] > 0)
            {
                w.WriteAttributeString("ht", F(Math.Round(Math.Min(sheet.Heights[r], 409), 1)));
                w.WriteAttributeString("customHeight", "1");
            }
            foreach (var (c, (value, style)) in cells)
            {
                w.WriteStartElement("c", Main);
                w.WriteAttributeString("r", Name(r, c));
                w.WriteAttributeString("s", N(style));
                if (!value.IsText) w.WriteElementString("v", Main, value.Number.ToString("0.###############", CultureInfo.InvariantCulture));
                else if (OoxmlWriter.Clean(value.Text) is { Length: > 0 } text)
                {
                    if (text.Length > MaxCellChars) text = text[..(char.IsHighSurrogate(text[MaxCellChars - 1]) ? MaxCellChars - 1 : MaxCellChars)];
                    w.WriteAttributeString("t", "inlineStr");
                    w.WriteStartElement("is", Main);
                    w.WriteStartElement("t", Main);
                    w.WriteAttributeString("xml", "space", null, "preserve");
                    w.WriteString(text);
                    w.WriteEndElement();
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();
        if (merges.Count > 0)
        {
            w.WriteStartElement("mergeCells", Main);
            w.WriteAttributeString("count", N(merges.Count));
            foreach (string m in merges) Empty(w, "mergeCell", Main, ("ref", m));
            w.WriteEndElement();
        }
        Empty(w, "pageMargins", Main, ("left", "0.5"), ("right", "0.5"), ("top", "0.5"), ("bottom", "0.5"), ("header", "0.3"), ("footer", "0.3"));
        // Al imprimir, el ancho entero en una hoja: si no, las últimas columnas salen aparte.
        Empty(w, "pageSetup", Main, ("orientation", sheet.Landscape ? "landscape" : "portrait"), ("fitToHeight", sheet.Picture is null ? "0" : "1"));
        if (sheet.Picture is not null)
        {
            w.WriteStartElement("drawing", Main);
            w.WriteAttributeString("id", Rel, "rId1");
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    private static void WriteDrawing(XmlWriter w, Sheet sheet)
    {
        const string xdr = "xdr", a = "a";
        string cx = N((long)(sheet.PictureWidth * 12700)), cy = N((long)(sheet.PictureHeight * 12700));
        w.WriteStartElement(xdr, "wsDr", Drawing);
        w.WriteAttributeString("xmlns", a, null, Art);
        w.WriteStartElement(xdr, "absoluteAnchor", Drawing);
        Empty(w, xdr, "pos", Drawing, ("x", "0"), ("y", "0"));
        Empty(w, xdr, "ext", Drawing, ("cx", cx), ("cy", cy));
        w.WriteStartElement(xdr, "pic", Drawing);
        w.WriteStartElement(xdr, "nvPicPr", Drawing);
        Empty(w, xdr, "cNvPr", Drawing, ("id", "2"), ("name", sheet.Name), ("descr", sheet.Name));
        w.WriteStartElement(xdr, "cNvPicPr", Drawing);
        Empty(w, a, "picLocks", Art, ("noChangeAspect", "1"));
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteStartElement(xdr, "blipFill", Drawing);
        w.WriteStartElement(a, "blip", Art);
        w.WriteAttributeString("r", "embed", Rel, "rId1");
        w.WriteEndElement();
        w.WriteStartElement(a, "stretch", Art);
        Empty(w, a, "fillRect", Art);
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteStartElement(xdr, "spPr", Drawing);
        w.WriteStartElement(a, "xfrm", Art);
        Empty(w, a, "off", Art, ("x", "0"), ("y", "0"));
        Empty(w, a, "ext", Art, ("cx", cx), ("cy", cy));
        w.WriteEndElement();
        w.WriteStartElement(a, "prstGeom", Art);
        w.WriteAttributeString("prst", "rect");
        Empty(w, a, "avLst", Art);
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
        Empty(w, xdr, "clientData", Drawing);
        w.WriteEndElement();
        w.WriteEndElement();
    }

    // ---------------------------------------------------------------- El aspecto

    /// <summary>Los aspectos que se van usando: Excel los guarda una vez y cada celda dice el número del suyo.</summary>
    private sealed class Styles
    {
        private const string Edge = "FF9A9A9A";
        private readonly List<string> _fonts = [Font(new SheetStyle("Calibri", 11))], _fills = ["none", "gray125"], _borders = ["0000"], _formats = [], _cells = ["<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>"];
        private readonly Dictionary<SheetStyle, int> _known = [];

        private static string Font(SheetStyle s) =>
            $"<font>{(s.Bold ? "<b/>" : "")}{(s.Italic ? "<i/>" : "")}{(s.Underline ? "<u/>" : "")}<sz val=\"{F(s.Size)}\"/><color rgb=\"FF{s.Rgb & 0xFFFFFF:X6}\"/><name val=\"{System.Security.SecurityElement.Escape(OoxmlWriter.Clean(s.Font))}\"/></font>";

        private static int Add(List<string> list, string item)
        {
            int at = list.IndexOf(item);
            if (at >= 0) return at;
            list.Add(item);
            return list.Count - 1;
        }

        public int Of(SheetStyle s)
        {
            if (_known.TryGetValue(s, out int known)) return known;
            int font = Add(_fonts, Font(s)), fill = s.Back < 0 ? 0 : Add(_fills, $"{s.Back & 0xFFFFFF:X6}"), border = Add(_borders, $"{(s.Left ? 1 : 0)}{(s.Right ? 1 : 0)}{(s.Top ? 1 : 0)}{(s.Bottom ? 1 : 0)}");
            int format = s.Literal ? 49 : s.Format.Length == 0 ? 0 : 164 + Add(_formats, s.Format); // 49 es «Texto»: un código sigue siendo código aunque se edite
            string align = s.Align switch { TextAlign.Center => " horizontal=\"center\"", TextAlign.Right => " horizontal=\"right\"", TextAlign.Left => " horizontal=\"left\"", _ => "" };
            string xf = $"<xf numFmtId=\"{N(format)}\" fontId=\"{N(font)}\" fillId=\"{N(fill)}\" borderId=\"{N(border)}\" xfId=\"0\"{(format != 0 ? " applyNumberFormat=\"1\"" : "")} applyFont=\"1\"" +
                        $"{(fill > 0 ? " applyFill=\"1\"" : "")}{(border > 0 ? " applyBorder=\"1\"" : "")} applyAlignment=\"1\"><alignment{align} vertical=\"{(s.Wrap ? "top" : "center")}\"{(s.Wrap ? " wrapText=\"1\"" : "")}/></xf>";
            return _known[s] = Add(_cells, xf);
        }

        public void Write(XmlWriter w)
        {
            w.WriteStartElement("styleSheet", Main);
            if (_formats.Count > 0)
            {
                w.WriteStartElement("numFmts", Main);
                w.WriteAttributeString("count", N(_formats.Count));
                for (int i = 0; i < _formats.Count; i++) Empty(w, "numFmt", Main, ("numFmtId", N(164 + i)), ("formatCode", _formats[i]));
                w.WriteEndElement();
            }
            var sb = new StringBuilder();
            sb.Append($"<fonts count=\"{N(_fonts.Count)}\">").AppendJoin("", _fonts).Append("</fonts>");
            sb.Append($"<fills count=\"{N(_fills.Count)}\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>");
            foreach (string rgb in _fills.Skip(2)) sb.Append($"<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF{rgb}\"/><bgColor indexed=\"64\"/></patternFill></fill>");
            sb.Append($"</fills><borders count=\"{N(_borders.Count)}\">");
            foreach (string b in _borders)
            {
                sb.Append("<border>");
                string[] sides = ["left", "right", "top", "bottom"];
                for (int i = 0; i < 4; i++) sb.Append(b[i] == '1' ? $"<{sides[i]} style=\"thin\"><color rgb=\"{Edge}\"/></{sides[i]}>" : $"<{sides[i]}/>");
                sb.Append("<diagonal/></border>");
            }
            sb.Append("</borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>");
            sb.Append($"<cellXfs count=\"{N(_cells.Count)}\">").AppendJoin("", _cells).Append("</cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>");
            // El fragmento ya va escapado; se declara su espacio de nombres para que quede dentro del mismo.
            using var reader = XmlReader.Create(new StringReader(sb.ToString()), new XmlReaderSettings { ConformanceLevel = ConformanceLevel.Fragment, DtdProcessing = DtdProcessing.Prohibit },
                new XmlParserContext(null, Space(), null, XmlSpace.None));
            w.WriteNode(reader, false);
            w.WriteEndElement();
        }

        private static XmlNamespaceManager Space()
        {
            var names = new XmlNamespaceManager(new NameTable());
            names.AddNamespace("", Main);
            return names;
        }
    }

    // ---------------------------------------------------------------- Ayudas

    /// <summary>Nombres válidos en Excel: 31 letras, sin \ / ? * [ ] : ni apóstrofos en los bordes, y sin repetir.</summary>
    private static string[] Names(IEnumerable<string> wanted)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. wanted.Select(name =>
        {
            string clean = string.Concat(OoxmlWriter.Clean(name).Select(c => c is '\\' or '/' or '?' or '*' or '[' or ']' or ':' || c < ' ' ? ' ' : c)).Trim(' ', '\'');
            if (clean.Length == 0) clean = "Hoja";
            if (clean.Length > 31) clean = clean[..31].TrimEnd(' ', '\'');
            string final = clean;
            for (int n = 2; !used.Add(final); n++)
            {
                string tail = $" ({n})";
                final = clean[..Math.Min(clean.Length, 31 - tail.Length)] + tail;
            }
            return final;
        })];
    }

    /// <summary>«A1», «AB12»…</summary>
    internal static string Name(int row, int column)
    {
        string letters = "";
        for (int c = column + 1; c > 0; c = (c - 1) / 26) letters = (char)('A' + (c - 1) % 26) + letters;
        return letters + N(row + 1);
    }

    private static string N(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static void Empty(XmlWriter w, string name, string ns, params (string Name, string Value)[] attributes) => Empty(w, null, name, ns, attributes);

    private static void Empty(XmlWriter w, string? prefix, string name, string ns, params (string Name, string Value)[] attributes)
    {
        w.WriteStartElement(prefix, name, ns);
        foreach (var (attribute, value) in attributes) w.WriteAttributeString(attribute, value);
        w.WriteEndElement();
    }

    private static void Part(ZipArchive zip, string name, Action<XmlWriter> write)
    {
        using var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        using var w = XmlWriter.Create(stream, Settings);
        w.WriteStartDocument(true);
        write(w);
        w.WriteEndDocument();
    }

    private static void Rels(ZipArchive zip, string name, params (string Type, string Target)[] rels) => Part(zip, name, w =>
    {
        w.WriteStartElement("Relationships", PackageRel);
        for (int i = 0; i < rels.Length; i++) Empty(w, "Relationship", PackageRel, ("Id", $"rId{i + 1}"), ("Type", $"{Rel}/{rels[i].Type}"), ("Target", rels[i].Target));
        w.WriteEndElement();
    });
}
