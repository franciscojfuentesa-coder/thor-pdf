using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace ThorPdf.Core.Conversion;

/// <summary>Hoja de Excel: nombre y filas de celdas (null = vacía).</summary>
public sealed record SheetData(string Name, IReadOnlyList<string?[]> Rows);

/// <summary>Página para Word: bloques de texto y tamaño de la página en puntos.</summary>
/// <param name="Jpeg">La página como imagen, si no tiene texto (null: no hace falta).</param>
public sealed record WordPage(IReadOnlyList<TextBlock> Blocks, float WidthPt, float HeightPt, byte[]? Jpeg = null);

/// <summary>Diapositiva: imagen de la página, su tamaño en puntos y el texto de la página para las notas.</summary>
public sealed record SlideData(byte[] Picture, float WidthPt, float HeightPt, string Notes, bool IsJpeg = false);

/// <summary>
/// Escritores mínimos de Office Open XML (.xlsx, .docx, .pptx) sin dependencias externas. No incluyen metadatos
/// (autor, empresa, fechas), macros ni contenido activo: solo el contenido convertido.
/// </summary>
public static class OoxmlWriter
{
    private const string NsMain = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string NsRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string NsPkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string NsCt = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string NsW = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string NsA = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string NsP = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private const string RelDoc = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    private const string RelBase = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    private const int MaxCellChars = 32_767;
    private static readonly string[] MarginSides = ["top", "right", "bottom", "left"];
    private static readonly string[] BorderSides = ["top", "left", "bottom", "right", "insideH", "insideV"];

    // ------------------------------------------------------------------ Excel

    public static byte[] Xlsx(IReadOnlyList<SheetData> sheets)
    {
        if (sheets.Count == 0) throw new ArgumentException("Se necesita al menos una hoja.", nameof(sheets));
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Part(zip, "[Content_Types].xml", w =>
            {
                w.WriteStartElement("Types", NsCt);
                Default(w, "rels", "application/vnd.openxmlformats-package.relationships+xml");
                Default(w, "xml", "application/xml");
                Override(w, "/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
                Override(w, "/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");
                for (int i = 1; i <= sheets.Count; i++)
                {
                    Override(w, $"/xl/worksheets/sheet{i}.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
                }
                w.WriteEndElement();
            });
            Rels(zip, "_rels/.rels", [("rId1", RelDoc, "xl/workbook.xml")]);

            var names = UniqueSheetNames(sheets.Select(s => s.Name));
            Part(zip, "xl/workbook.xml", w =>
            {
                w.WriteStartElement("workbook", NsMain);
                w.WriteAttributeString("xmlns", "r", null, NsRel);
                w.WriteStartElement("sheets", NsMain);
                for (int i = 0; i < sheets.Count; i++)
                {
                    w.WriteStartElement("sheet", NsMain);
                    w.WriteAttributeString("name", names[i]);
                    w.WriteAttributeString("sheetId", (i + 1).ToString(CultureInfo.InvariantCulture));
                    w.WriteAttributeString("id", NsRel, $"rId{i + 1}");
                    w.WriteEndElement();
                }
                w.WriteEndElement();
                w.WriteEndElement();
            });
            var rels = Enumerable.Range(1, sheets.Count).Select(i => ($"rId{i}", RelBase + "worksheet", $"worksheets/sheet{i}.xml")).ToList();
            rels.Add(($"rId{sheets.Count + 1}", RelBase + "styles", "styles.xml"));
            Rels(zip, "xl/_rels/workbook.xml.rels", rels);
            Raw(zip, "xl/styles.xml",
                $"<styleSheet xmlns=\"{NsMain}\"><fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
                "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>" +
                "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
                "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
                "<cellXfs count=\"2\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
                "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\"><alignment wrapText=\"1\" vertical=\"top\"/></xf></cellXfs>" +
                "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>");

            for (int i = 0; i < sheets.Count; i++)
            {
                var rows = sheets[i].Rows;
                int columns = rows.Count == 0 ? 0 : rows.Max(r => r.Length);
                char? group = TextLayout.InferGroupSeparator(rows.SelectMany(r => r).OfType<string>());
                Part(zip, $"xl/worksheets/sheet{i + 1}.xml", w =>
                {
                    w.WriteStartElement("worksheet", NsMain);
                    if (columns > 0)
                    {
                        w.WriteStartElement("cols", NsMain);
                        for (int c = 0; c < columns; c++)
                        {
                            int longest = rows.Select(r => c < r.Length && r[c] is { } t ? t.Length : 0).DefaultIfEmpty(0).Max();
                            double width = Math.Clamp(longest * 1.1 + 2, 6, 60);
                            w.WriteStartElement("col", NsMain);
                            w.WriteAttributeString("min", (c + 1).ToString(CultureInfo.InvariantCulture));
                            w.WriteAttributeString("max", (c + 1).ToString(CultureInfo.InvariantCulture));
                            w.WriteAttributeString("width", width.ToString("0.##", CultureInfo.InvariantCulture));
                            w.WriteAttributeString("customWidth", "1");
                            w.WriteEndElement();
                        }
                        w.WriteEndElement();
                    }
                    w.WriteStartElement("sheetData", NsMain);
                    for (int r = 0; r < rows.Count; r++)
                    {
                        w.WriteStartElement("row", NsMain);
                        w.WriteAttributeString("r", (r + 1).ToString(CultureInfo.InvariantCulture));
                        for (int c = 0; c < rows[r].Length; c++)
                        {
                            if (rows[r][c] is not { Length: > 0 } text) continue;
                            w.WriteStartElement("c", NsMain);
                            w.WriteAttributeString("r", CellName(c, r));
                            if (TextLayout.TryParseNumber(text, out double number, group))
                            {
                                w.WriteElementString("v", NsMain, number.ToString("R", CultureInfo.InvariantCulture));
                            }
                            else
                            {
                                w.WriteAttributeString("t", "inlineStr");
                                if (text.Length > 60) w.WriteAttributeString("s", "1");
                                w.WriteStartElement("is", NsMain);
                                w.WriteStartElement("t", NsMain);
                                w.WriteAttributeString("xml", "space", null, "preserve");
                                w.WriteString(Clean(text.Length > MaxCellChars ? text[..MaxCellChars] : text));
                                w.WriteEndElement();
                                w.WriteEndElement();
                            }
                            w.WriteEndElement();
                        }
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();
                    w.WriteEndElement();
                });
            }
        }
        return ms.ToArray();
    }

    public static string CellName(int column, int row)
    {
        var sb = new StringBuilder();
        int c = column + 1;
        while (c > 0)
        {
            int m = (c - 1) % 26;
            sb.Insert(0, (char)('A' + m));
            c = (c - 1) / 26;
        }
        return sb.Append(row + 1).ToString();
    }

    private static string[] UniqueSheetNames(IEnumerable<string> raw)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (string r in raw)
        {
            string name = new([.. Clean(r).Where(ch => ch is not ('[' or ']' or ':' or '*' or '?' or '/' or '\\'))]);
            name = name.Trim('\'', ' ');
            if (name.Length == 0) name = "Hoja";
            if (name.Length > 31) name = name[..31];
            string candidate = name;
            for (int n = 2; !used.Add(candidate); n++)
            {
                string suffix = $" ({n})";
                candidate = (name.Length + suffix.Length > 31 ? name[..(31 - suffix.Length)] : name) + suffix;
            }
            result.Add(candidate);
        }
        return [.. result];
    }

    // ------------------------------------------------------------------ Word

    public static byte[] Docx(IReadOnlyList<WordPage> pages)
    {
        if (pages.Count == 0) throw new ArgumentException("Se necesita al menos una página.", nameof(pages));
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Part(zip, "[Content_Types].xml", w =>
            {
                w.WriteStartElement("Types", NsCt);
                Default(w, "rels", "application/vnd.openxmlformats-package.relationships+xml");
                Default(w, "xml", "application/xml");
                if (pages.Any(p => p.Jpeg is not null)) Default(w, "jpg", "image/jpeg");
                Override(w, "/word/document.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml");
                w.WriteEndElement();
            });
            Rels(zip, "_rels/.rels", [("rId1", RelDoc, "word/document.xml")]);
            var pictures = Enumerable.Range(0, pages.Count).Where(p => pages[p].Jpeg is not null).ToList();
            if (pictures.Count > 0) Rels(zip, "word/_rels/document.xml.rels", pictures.Select(p => ($"rId{p + 1}", RelBase + "image", $"media/pagina{p + 1}.jpg")));
            foreach (int p in pictures)
            {
                using var image = zip.CreateEntry($"word/media/pagina{p + 1}.jpg", CompressionLevel.NoCompression).Open(); // ya viene comprimida
                image.Write(pages[p].Jpeg);
            }
            Part(zip, "word/document.xml", w =>
            {
                w.WriteStartElement("w", "document", NsW);
                w.WriteStartElement("w", "body", NsW);
                for (int p = 0; p < pages.Count; p++)
                {
                    if (pages[p].Jpeg is not null) WordPicture(w, pages[p], p + 1, pages[0].WidthPt, pages[0].HeightPt);
                    foreach (var block in pages[p].Blocks)
                    {
                        if (block.Table is { Count: > 0 } table) WordTable(w, table, block.FontSize, pages[p].WidthPt);
                        else if (block.Paragraph is { } para) WordParagraph(w, para.Text, para.FontSize, after: 120);
                    }
                    if (p < pages.Count - 1)
                    {
                        w.WriteStartElement("w", "p", NsW);
                        w.WriteStartElement("w", "r", NsW);
                        w.WriteStartElement("w", "br", NsW);
                        w.WriteAttributeString("w", "type", NsW, "page");
                        w.WriteEndElement();
                        w.WriteEndElement();
                        w.WriteEndElement();
                    }
                }
                // Tamaño de la primera página; márgenes de 1,27 cm.
                int pw = (int)Math.Clamp(pages[0].WidthPt * 20, 2880, 31680), ph = (int)Math.Clamp(pages[0].HeightPt * 20, 2880, 31680);
                w.WriteStartElement("w", "sectPr", NsW);
                w.WriteStartElement("w", "pgSz", NsW);
                w.WriteAttributeString("w", "w", NsW, pw.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("w", "h", NsW, ph.ToString(CultureInfo.InvariantCulture));
                if (pw > ph) w.WriteAttributeString("w", "orient", NsW, "landscape");
                w.WriteEndElement();
                w.WriteStartElement("w", "pgMar", NsW);
                foreach (string side in MarginSides) w.WriteAttributeString("w", side, NsW, "720");
                w.WriteAttributeString("w", "header", NsW, "360");
                w.WriteAttributeString("w", "footer", NsW, "360");
                w.WriteAttributeString("w", "gutter", NsW, "0");
                w.WriteEndElement();
                w.WriteEndElement();
                w.WriteEndElement();
                w.WriteEndElement();
            });
        }
        return ms.ToArray();
    }

    /// <summary>La página entera como imagen, lo más grande que cabe entre los márgenes sin empujar nada a la página siguiente.</summary>
    private static void WordPicture(XmlWriter w, WordPage page, int number, float paperWidth, float paperHeight)
    {
        const string NsWp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing", NsPic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
        const double Emu = 12700, Margins = 72, NextLine = 48; // el salto de página va en el renglón de abajo
        double width = Math.Clamp(page.WidthPt, 1, 14400), height = Math.Clamp(page.HeightPt, 1, 14400);
        double scale = Math.Min((Math.Clamp(paperWidth, 144, 1584) - Margins) / width, (Math.Clamp(paperHeight, 144, 1584) - Margins - NextLine) / height);
        string cx = ((long)(width * scale * Emu)).ToString(CultureInfo.InvariantCulture), cy = ((long)(height * scale * Emu)).ToString(CultureInfo.InvariantCulture);
        string name = L.F($"Página {number}");

        void Start(string prefix, string element, string ns, params (string Name, string Value)[] attributes)
        {
            w.WriteStartElement(prefix, element, ns);
            foreach (var (attribute, value) in attributes) w.WriteAttributeString(attribute, value);
        }
        void Empty(string prefix, string element, string ns, params (string Name, string Value)[] attributes)
        {
            Start(prefix, element, ns, attributes);
            w.WriteEndElement();
        }

        Start("w", "p", NsW);
        Start("w", "pPr", NsW);
        w.WriteStartElement("w", "spacing", NsW);
        w.WriteAttributeString("w", "after", NsW, "0");
        w.WriteEndElement();
        w.WriteStartElement("w", "jc", NsW);
        w.WriteAttributeString("w", "val", NsW, "center");
        w.WriteEndElement();
        w.WriteEndElement();
        Start("w", "r", NsW);
        Start("w", "drawing", NsW);
        Start("wp", "inline", NsWp, ("distT", "0"), ("distB", "0"), ("distL", "0"), ("distR", "0"));
        Empty("wp", "extent", NsWp, ("cx", cx), ("cy", cy));
        Empty("wp", "docPr", NsWp, ("id", number.ToString(CultureInfo.InvariantCulture)), ("name", name), ("descr", name));
        Start("a", "graphic", NsA);
        Start("a", "graphicData", NsA, ("uri", NsPic));
        Start("pic", "pic", NsPic);
        Start("pic", "nvPicPr", NsPic);
        Empty("pic", "cNvPr", NsPic, ("id", number.ToString(CultureInfo.InvariantCulture)), ("name", name), ("descr", name));
        Empty("pic", "cNvPicPr", NsPic);
        w.WriteEndElement();
        Start("pic", "blipFill", NsPic);
        w.WriteStartElement("a", "blip", NsA);
        w.WriteAttributeString("r", "embed", NsRel, $"rId{number}");
        w.WriteEndElement();
        Start("a", "stretch", NsA);
        Empty("a", "fillRect", NsA);
        w.WriteEndElement();
        w.WriteEndElement();
        Start("pic", "spPr", NsPic);
        Start("a", "xfrm", NsA);
        Empty("a", "off", NsA, ("x", "0"), ("y", "0"));
        Empty("a", "ext", NsA, ("cx", cx), ("cy", cy));
        w.WriteEndElement();
        Start("a", "prstGeom", NsA, ("prst", "rect"));
        Empty("a", "avLst", NsA);
        w.WriteEndElement();
        for (int i = 0; i < 8; i++) w.WriteEndElement(); // spPr, pic, graphicData, graphic, inline, drawing, r, p
    }

    private static void WordParagraph(XmlWriter w, string text, float size, int after)
    {
        int halfPoints = (int)Math.Clamp(Math.Round(size * 2), 12, 144);
        w.WriteStartElement("w", "p", NsW);
        w.WriteStartElement("w", "pPr", NsW);
        w.WriteStartElement("w", "spacing", NsW);
        w.WriteAttributeString("w", "after", NsW, after.ToString(CultureInfo.InvariantCulture));
        w.WriteEndElement();
        w.WriteEndElement();
        string[] parts = Clean(text).Split('\t');
        for (int i = 0; i < parts.Length; i++)
        {
            w.WriteStartElement("w", "r", NsW);
            w.WriteStartElement("w", "rPr", NsW);
            w.WriteStartElement("w", "sz", NsW);
            w.WriteAttributeString("w", "val", NsW, halfPoints.ToString(CultureInfo.InvariantCulture));
            w.WriteEndElement();
            w.WriteEndElement();
            if (i > 0) w.WriteElementString("w", "tab", NsW, null);
            w.WriteStartElement("w", "t", NsW);
            w.WriteAttributeString("xml", "space", null, "preserve");
            w.WriteString(parts[i]);
            w.WriteEndElement();
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    private static void WordTable(XmlWriter w, List<string[]> rows, float size, float pageWidthPt)
    {
        int columns = Math.Max(1, rows.Max(r => r.Length));
        int total = (int)Math.Max(2880, pageWidthPt * 20 - 1440);
        int colWidth = total / columns;
        w.WriteStartElement("w", "tbl", NsW);
        w.WriteStartElement("w", "tblPr", NsW);
        w.WriteStartElement("w", "tblW", NsW);
        w.WriteAttributeString("w", "w", NsW, "0");
        w.WriteAttributeString("w", "type", NsW, "auto");
        w.WriteEndElement();
        w.WriteStartElement("w", "tblBorders", NsW);
        foreach (string side in BorderSides)
        {
            w.WriteStartElement("w", side, NsW);
            w.WriteAttributeString("w", "val", NsW, "single");
            w.WriteAttributeString("w", "sz", NsW, "4");
            w.WriteAttributeString("w", "space", NsW, "0");
            w.WriteAttributeString("w", "color", NsW, "BFBFBF");
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteStartElement("w", "tblGrid", NsW);
        for (int c = 0; c < columns; c++)
        {
            w.WriteStartElement("w", "gridCol", NsW);
            w.WriteAttributeString("w", "w", NsW, colWidth.ToString(CultureInfo.InvariantCulture));
            w.WriteEndElement();
        }
        w.WriteEndElement();
        foreach (var row in rows)
        {
            w.WriteStartElement("w", "tr", NsW);
            for (int c = 0; c < columns; c++)
            {
                w.WriteStartElement("w", "tc", NsW);
                w.WriteStartElement("w", "tcPr", NsW);
                w.WriteStartElement("w", "tcW", NsW);
                w.WriteAttributeString("w", "w", NsW, colWidth.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("w", "type", NsW, "dxa");
                w.WriteEndElement();
                w.WriteEndElement();
                WordParagraph(w, c < row.Length ? row[c] ?? "" : "", size, after: 0); // una celda debe tener un párrafo
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();
        // Word exige un párrafo entre dos tablas seguidas; además separa la tabla del texto siguiente.
        WordParagraph(w, "", size, after: 0);
    }

    // ------------------------------------------------------------------ PowerPoint

    public static byte[] Pptx(IReadOnlyList<SlideData> slides)
    {
        if (slides.Count == 0) throw new ArgumentException("Se necesita al menos una diapositiva.", nameof(slides));
        const long Emu = 12700; // por punto
        // Tamaño de diapositiva: el de la primera página, dentro de los límites de PowerPoint (2,54 cm a 142 cm).
        double scale = Math.Min(1, 51_206_400.0 / (Math.Max(slides[0].WidthPt, slides[0].HeightPt) * Emu));
        long cx = Math.Clamp((long)(slides[0].WidthPt * Emu * scale), 914_400, 51_206_400);
        long cy = Math.Clamp((long)(slides[0].HeightPt * Emu * scale), 914_400, 51_206_400);

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            const string Pml = "application/vnd.openxmlformats-officedocument.presentationml.";
            Part(zip, "[Content_Types].xml", w =>
            {
                w.WriteStartElement("Types", NsCt);
                Default(w, "rels", "application/vnd.openxmlformats-package.relationships+xml");
                Default(w, "xml", "application/xml");
                Default(w, "png", "image/png");
                if (slides.Any(s => s.IsJpeg)) Default(w, "jpeg", "image/jpeg");
                Override(w, "/ppt/presentation.xml", Pml + "presentation.main+xml");
                Override(w, "/ppt/presProps.xml", Pml + "presProps+xml");
                Override(w, "/ppt/slideMasters/slideMaster1.xml", Pml + "slideMaster+xml");
                Override(w, "/ppt/slideLayouts/slideLayout1.xml", Pml + "slideLayout+xml");
                Override(w, "/ppt/notesMasters/notesMaster1.xml", Pml + "notesMaster+xml");
                Override(w, "/ppt/theme/theme1.xml", "application/vnd.openxmlformats-officedocument.theme+xml");
                Override(w, "/ppt/theme/theme2.xml", "application/vnd.openxmlformats-officedocument.theme+xml");
                for (int i = 1; i <= slides.Count; i++)
                {
                    Override(w, $"/ppt/slides/slide{i}.xml", Pml + "slide+xml");
                    Override(w, $"/ppt/notesSlides/notesSlide{i}.xml", Pml + "notesSlide+xml");
                }
                w.WriteEndElement();
            });
            Rels(zip, "_rels/.rels", [("rId1", RelDoc, "ppt/presentation.xml")]);

            string ns = $"xmlns:a=\"{NsA}\" xmlns:r=\"{NsRel}\" xmlns:p=\"{NsP}\"";
            var sb = new StringBuilder();
            sb.Append(CultureInfo.InvariantCulture, $"<p:presentation {ns} saveSubsetFonts=\"1\"><p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rId1\"/></p:sldMasterIdLst>");
            sb.Append("<p:notesMasterIdLst><p:notesMasterId r:id=\"rId2\"/></p:notesMasterIdLst><p:sldIdLst>");
            for (int i = 0; i < slides.Count; i++) sb.Append(CultureInfo.InvariantCulture, $"<p:sldId id=\"{256 + i}\" r:id=\"rId{10 + i}\"/>");
            sb.Append(CultureInfo.InvariantCulture, $"</p:sldIdLst><p:sldSz cx=\"{cx}\" cy=\"{cy}\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/></p:presentation>");
            Raw(zip, "ppt/presentation.xml", sb.ToString());
            var presRels = new List<(string, string, string)>
            {
                ("rId1", RelBase + "slideMaster", "slideMasters/slideMaster1.xml"),
                ("rId2", RelBase + "notesMaster", "notesMasters/notesMaster1.xml"),
                ("rId3", RelBase + "theme", "theme/theme1.xml"),
                ("rId4", RelBase + "presProps", "presProps.xml"),
            };
            for (int i = 0; i < slides.Count; i++) presRels.Add(($"rId{10 + i}", RelBase + "slide", $"slides/slide{i + 1}.xml"));
            Rels(zip, "ppt/_rels/presentation.xml.rels", presRels);
            Raw(zip, "ppt/presProps.xml", $"<p:presentationPr {ns}/>");

            const string EmptyTree = "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>" +
                                     "<p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>";
            const string ClrMap = "<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" " +
                                  "accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/>";
            Raw(zip, "ppt/slideMasters/slideMaster1.xml",
                $"<p:sldMaster {ns}><p:cSld><p:bg><p:bgRef idx=\"1001\"><a:schemeClr val=\"bg1\"/></p:bgRef></p:bg><p:spTree>{EmptyTree}</p:spTree></p:cSld>{ClrMap}" +
                "<p:sldLayoutIdLst><p:sldLayoutId id=\"2147483649\" r:id=\"rId1\"/></p:sldLayoutIdLst></p:sldMaster>");
            Rels(zip, "ppt/slideMasters/_rels/slideMaster1.xml.rels",
                [("rId1", RelBase + "slideLayout", "../slideLayouts/slideLayout1.xml"), ("rId2", RelBase + "theme", "../theme/theme1.xml")]);
            Raw(zip, "ppt/slideLayouts/slideLayout1.xml",
                $"<p:sldLayout {ns} type=\"blank\" preserve=\"1\"><p:cSld name=\"En blanco\"><p:spTree>{EmptyTree}</p:spTree></p:cSld>" +
                "<p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>");
            Rels(zip, "ppt/slideLayouts/_rels/slideLayout1.xml.rels", [("rId1", RelBase + "slideMaster", "../slideMasters/slideMaster1.xml")]);
            Raw(zip, "ppt/notesMasters/notesMaster1.xml",
                $"<p:notesMaster {ns}><p:cSld><p:bg><p:bgRef idx=\"1001\"><a:schemeClr val=\"bg1\"/></p:bgRef></p:bg><p:spTree>{EmptyTree}" +
                "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Notas\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"body\" idx=\"1\"/></p:nvPr></p:nvSpPr>" +
                "<p:spPr><a:xfrm><a:off x=\"685800\" y=\"4400550\"/><a:ext cx=\"5486400\" cy=\"3600450\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr>" +
                "<p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:endParaRPr lang=\"es-CL\"/></a:p></p:txBody></p:sp></p:spTree></p:cSld>" +
                ClrMap + "</p:notesMaster>");
            Rels(zip, "ppt/notesMasters/_rels/notesMaster1.xml.rels", [("rId1", RelBase + "theme", "../theme/theme2.xml")]);
            Raw(zip, "ppt/theme/theme1.xml", Theme);
            Raw(zip, "ppt/theme/theme2.xml", Theme);

            for (int i = 0; i < slides.Count; i++)
            {
                var s = slides[i];
                // La imagen se ajusta a la diapositiva conservando la proporción, centrada.
                double ratio = Math.Min(cx / (s.WidthPt * (double)Emu), cy / (s.HeightPt * (double)Emu));
                long iw = Math.Max(1, (long)(s.WidthPt * Emu * ratio)), ih = Math.Max(1, (long)(s.HeightPt * Emu * ratio));
                long ox = (cx - iw) / 2, oy = (cy - ih) / 2;
                string name = $"Página {i + 1}";
                Raw(zip, $"ppt/slides/slide{i + 1}.xml",
                    $"<p:sld {ns}><p:cSld><p:spTree>{EmptyTree}<p:pic><p:nvPicPr><p:cNvPr id=\"2\" name=\"{name}\" descr=\"{name}\"/>" +
                    "<p:cNvPicPr><a:picLocks noChangeAspect=\"1\"/></p:cNvPicPr><p:nvPr/></p:nvPicPr>" +
                    "<p:blipFill><a:blip r:embed=\"rId2\"/><a:stretch><a:fillRect/></a:stretch></p:blipFill>" +
                    $"<p:spPr><a:xfrm><a:off x=\"{ox}\" y=\"{oy}\"/><a:ext cx=\"{iw}\" cy=\"{ih}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr>" +
                    "</p:pic></p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>");
                Rels(zip, $"ppt/slides/_rels/slide{i + 1}.xml.rels",
                [
                    ("rId1", RelBase + "slideLayout", "../slideLayouts/slideLayout1.xml"),
                    ("rId2", RelBase + "image", $"../media/image{i + 1}.{(s.IsJpeg ? "jpeg" : "png")}"),
                    ("rId3", RelBase + "notesSlide", $"../notesSlides/notesSlide{i + 1}.xml"),
                ]);
                var entry = zip.CreateEntry($"ppt/media/image{i + 1}.{(s.IsJpeg ? "jpeg" : "png")}", CompressionLevel.NoCompression); // ya viene comprimida
                using (var es = entry.Open()) es.Write(s.Picture);

                var notes = new StringBuilder();
                notes.Append($"<p:notes {ns}><p:cSld><p:spTree>{EmptyTree}<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Notas\"/>" +
                             "<p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"body\" idx=\"1\"/></p:nvPr></p:nvSpPr><p:spPr/>" +
                             "<p:txBody><a:bodyPr/><a:lstStyle/>");
                string[] lines = Clean(s.Notes).Replace("\r\n", "\n").Split('\n');
                foreach (string line in lines.Take(2000))
                {
                    notes.Append(line.Length == 0
                        ? "<a:p><a:endParaRPr lang=\"es-CL\"/></a:p>"
                        : $"<a:p><a:r><a:rPr lang=\"es-CL\"/><a:t>{System.Security.SecurityElement.Escape(line)}</a:t></a:r></a:p>");
                }
                notes.Append("</p:txBody></p:sp></p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:notes>");
                Raw(zip, $"ppt/notesSlides/notesSlide{i + 1}.xml", notes.ToString());
                Rels(zip, $"ppt/notesSlides/_rels/notesSlide{i + 1}.xml.rels",
                    [("rId1", RelBase + "notesMaster", "../notesMasters/notesMaster1.xml"), ("rId2", RelBase + "slide", $"../slides/slide{i + 1}.xml")]);
            }
        }
        return ms.ToArray();
    }

    private const string Theme =
        "<a:theme xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" name=\"Office\"><a:themeElements>" +
        "<a:clrScheme name=\"Office\"><a:dk1><a:sysClr val=\"windowText\" lastClr=\"000000\"/></a:dk1><a:lt1><a:sysClr val=\"window\" lastClr=\"FFFFFF\"/></a:lt1>" +
        "<a:dk2><a:srgbClr val=\"44546A\"/></a:dk2><a:lt2><a:srgbClr val=\"E7E6E6\"/></a:lt2><a:accent1><a:srgbClr val=\"4472C4\"/></a:accent1>" +
        "<a:accent2><a:srgbClr val=\"ED7D31\"/></a:accent2><a:accent3><a:srgbClr val=\"A5A5A5\"/></a:accent3><a:accent4><a:srgbClr val=\"FFC000\"/></a:accent4>" +
        "<a:accent5><a:srgbClr val=\"5B9BD5\"/></a:accent5><a:accent6><a:srgbClr val=\"70AD47\"/></a:accent6><a:hlink><a:srgbClr val=\"0563C1\"/></a:hlink>" +
        "<a:folHlink><a:srgbClr val=\"954F72\"/></a:folHlink></a:clrScheme>" +
        "<a:fontScheme name=\"Office\"><a:majorFont><a:latin typeface=\"Calibri Light\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:majorFont>" +
        "<a:minorFont><a:latin typeface=\"Calibri\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:minorFont></a:fontScheme>" +
        "<a:fmtScheme name=\"Office\"><a:fillStyleLst><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>" +
        "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:fillStyleLst><a:lnStyleLst>" +
        "<a:ln w=\"6350\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln><a:ln w=\"12700\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln>" +
        "<a:ln w=\"19050\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln></a:lnStyleLst><a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle>" +
        "<a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst><a:bgFillStyleLst>" +
        "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>" +
        "</a:bgFillStyleLst></a:fmtScheme></a:themeElements><a:objectDefaults/><a:extraClrSchemeLst/></a:theme>";

    // ------------------------------------------------------------------ Comunes

    /// <summary>Quita caracteres que XML no admite (controles, sustitutos sueltos).</summary>
    public static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { sb.Append(c).Append(text[++i]); }
                continue;
            }
            if (char.IsLowSurrogate(c)) continue;
            if (c < 0x20 && c is not ('\t' or '\n' or '\r')) continue;
            if (c is '\uFFFE' or '\uFFFF') continue;
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static readonly XmlWriterSettings Settings = new() { Encoding = new UTF8Encoding(false), Indent = false };

    private static void Part(ZipArchive zip, string name, Action<XmlWriter> write)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var w = XmlWriter.Create(stream, Settings);
        w.WriteStartDocument(true);
        write(w);
        w.WriteEndDocument();
    }

    private static void Raw(ZipArchive zip, string name, string xml)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        byte[] head = Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n");
        stream.Write(head);
        stream.Write(Encoding.UTF8.GetBytes(xml));
    }

    private static void Rels(ZipArchive zip, string name, IEnumerable<(string Id, string Type, string Target)> rels) => Part(zip, name, w =>
    {
        w.WriteStartElement("Relationships", NsPkgRel);
        foreach (var (id, type, target) in rels)
        {
            w.WriteStartElement("Relationship", NsPkgRel);
            w.WriteAttributeString("Id", id);
            w.WriteAttributeString("Type", type);
            w.WriteAttributeString("Target", target);
            w.WriteEndElement();
        }
        w.WriteEndElement();
    });

    private static void Default(XmlWriter w, string ext, string type)
    {
        w.WriteStartElement("Default", NsCt);
        w.WriteAttributeString("Extension", ext);
        w.WriteAttributeString("ContentType", type);
        w.WriteEndElement();
    }

    private static void Override(XmlWriter w, string part, string type)
    {
        w.WriteStartElement("Override", NsCt);
        w.WriteAttributeString("PartName", part);
        w.WriteAttributeString("ContentType", type);
        w.WriteEndElement();
    }
}
