using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace ThorPdf.Core.Conversion;

internal sealed partial class WordWriter
{
    private const string Head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n";

    /// <summary>Todo lo que en Word pertenece a una sección: si algo de esto cambia, empieza otra.</summary>
    private sealed record Section(float Width, float Height, float Left, float Top, float Right, float Bottom, float HeaderAt, float FooterAt, int Header, int Footer, string Columns, bool Continuous, int StartAt);

    private Section? _section;

    private byte[] Write()
    {
        ChooseStyles();
        if (_mode != WordMode.Layout) FindLists();
        if (_mode == WordMode.Layout) LayoutPages();
        else FlowPages();
        if (_body.Count == 0 || _body[^1].Table is not null) _body.Add(Spacer());

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var body = new StringBuilder(Head).Append("<w:document ").Append(Namespaces).Append(" mc:Ignorable=\"\"><w:body>");
            foreach (var item in _body) Append(body, item);
            body.Append(SectionXml(_section!)).Append("</w:body></w:document>");
            var kinds = _media.Select(m => m.Data.IsJpeg ? "jpeg" : "png").Distinct().Select(k => $"<Default Extension=\"{k}\" ContentType=\"image/{k}\"/>");
            const string Word = "application/vnd.openxmlformats-officedocument.wordprocessingml.";
            string Parts(int count, string kind) => string.Concat(Enumerable.Range(1, count).Select(i => $"<Override PartName=\"/word/{kind}{i}.xml\" ContentType=\"{Word}{kind}+xml\"/>"));
            Text(zip, "[Content_Types].xml", Head + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                $"<Default Extension=\"xml\" ContentType=\"application/xml\"/>{string.Concat(kinds)}<Override PartName=\"/word/document.xml\" ContentType=\"{Word}document.main+xml\"/>" +
                $"<Override PartName=\"/word/styles.xml\" ContentType=\"{Word}styles+xml\"/><Override PartName=\"/word/settings.xml\" ContentType=\"{Word}settings+xml\"/>" +
                (_lists.Count > 0 ? $"<Override PartName=\"/word/numbering.xml\" ContentType=\"{Word}numbering+xml\"/>" : "") + Parts(_headers.Count, "header") + Parts(_footers.Count, "footer") + "</Types>");
            const string Relations = "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">";
            Text(zip, "_rels/.rels", Head + Relations + $"<Relationship Id=\"rId1\" Type=\"{Rel}officeDocument\" Target=\"word/document.xml\"/></Relationships>");
            Text(zip, "word/document.xml", body.ToString());
            var rels = new StringBuilder(Head).Append(Relations).Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rStyles\" Type=\"{Rel}styles\" Target=\"styles.xml\"/><Relationship Id=\"rSettings\" Type=\"{Rel}settings\" Target=\"settings.xml\"/>");
            if (_lists.Count > 0) rels.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rNumbering\" Type=\"{Rel}numbering\" Target=\"numbering.xml\"/>");
            for (int i = 0; i < _headers.Count; i++) rels.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rHeader{i + 1}\" Type=\"{Rel}header\" Target=\"header{i + 1}.xml\"/>");
            for (int i = 0; i < _footers.Count; i++) rels.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rFooter{i + 1}\" Type=\"{Rel}footer\" Target=\"footer{i + 1}.xml\"/>");
            for (int i = 0; i < _media.Count; i++) rels.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rImage{i + 1}\" Type=\"{Rel}image\" Target=\"media/{_media[i].Name}\"/>");
            for (int i = 0; i < _links.Count; i++) rels.Append(CultureInfo.InvariantCulture, $"<Relationship Id=\"rLink{i + 1}\" Type=\"{Rel}hyperlink\" Target=\"{Esc(_links[i])}\" TargetMode=\"External\"/>");
            Text(zip, "word/_rels/document.xml.rels", rels.Append("</Relationships>").ToString());
            Text(zip, "word/styles.xml", Styles());
            Text(zip, "word/settings.xml", Head + "<w:settings xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:defaultTabStop w:val=\"708\"/><w:characterSpacingControl w:val=\"doNotCompress\"/>" +
                "<w:compat><w:compatSetting w:name=\"compatibilityMode\" w:uri=\"http://schemas.microsoft.com/office/word\" w:val=\"15\"/></w:compat></w:settings>");
            if (_lists.Count > 0) Text(zip, "word/numbering.xml", Numbering());
            for (int i = 0; i < _headers.Count; i++) Text(zip, $"word/header{i + 1}.xml", $"{Head}<w:hdr {Namespaces}>{_headers[i]}</w:hdr>");
            for (int i = 0; i < _footers.Count; i++) Text(zip, $"word/footer{i + 1}.xml", $"{Head}<w:ftr {Namespaces}>{_footers[i]}</w:ftr>");
            foreach (var (name, data) in _media)
            {
                using var stream = zip.CreateEntry("word/media/" + name, CompressionLevel.NoCompression).Open(); // ya vienen comprimidas
                stream.Write(data.Data);
            }
        }
        _report.Links = _links.Count;
        return ms.ToArray();

        static void Text(ZipArchive zip, string name, string xml)
        {
            using var stream = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.Write(xml);
        }
    }

    private string Styles()
    {
        var xml = new StringBuilder(Head).Append("<w:styles xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:docDefaults><w:rPrDefault><w:rPr>");
        // El valor por defecto de Word es otro: se dice todo una vez.
        Format(xml, _normal, new Look("", 0, false, false, 0));
        xml.Append("</w:rPr></w:rPrDefault><w:pPrDefault/></w:docDefaults><w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/><w:qFormat/><w:pPr><w:widowControl w:val=\"")
           .Append(_mode == WordMode.Editable ? 1 : 0).Append("\"/></w:pPr></w:style>");
        for (int level = 1; level <= 3; level++)
        {
            if (_headings[level] is not { } look) continue;
            xml.Append(CultureInfo.InvariantCulture, $"<w:style w:type=\"paragraph\" w:styleId=\"Heading{level}\"><w:name w:val=\"heading {level}\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:uiPriority w:val=\"9\"/><w:qFormat/><w:pPr><w:keepNext/><w:outlineLvl w:val=\"{level - 1}\"/></w:pPr><w:rPr>");
            Format(xml, look, _normal);
            xml.Append("</w:rPr></w:style>");
        }
        return xml.Append("</w:styles>").ToString();
    }

    private static string SectionXml(Section s)
    {
        var xml = new StringBuilder("<w:sectPr>");
        if (s.Header > 0) xml.Append(CultureInfo.InvariantCulture, $"<w:headerReference w:type=\"default\" r:id=\"rHeader{s.Header}\"/>");
        if (s.Footer > 0) xml.Append(CultureInfo.InvariantCulture, $"<w:footerReference w:type=\"default\" r:id=\"rFooter{s.Footer}\"/>");
        xml.Append(s.Continuous ? "<w:type w:val=\"continuous\"/>" : "<w:type w:val=\"nextPage\"/>");
        xml.Append(CultureInfo.InvariantCulture, $"<w:pgSz w:w=\"{Twips(s.Width)}\" w:h=\"{Twips(s.Height)}\"{(s.Width > s.Height ? " w:orient=\"landscape\"" : "")}/>");
        xml.Append(CultureInfo.InvariantCulture, $"<w:pgMar w:top=\"{Twips(s.Top)}\" w:right=\"{Twips(s.Right)}\" w:bottom=\"{Twips(s.Bottom)}\" w:left=\"{Twips(s.Left)}\" w:header=\"{Twips(s.HeaderAt)}\" w:footer=\"{Twips(s.FooterAt)}\" w:gutter=\"0\"/>");
        if (s.StartAt > 0) xml.Append(CultureInfo.InvariantCulture, $"<w:pgNumType w:start=\"{s.StartAt}\"/>");
        return xml.Append(s.Columns.Length > 0 ? s.Columns : "<w:cols w:space=\"708\"/>").Append("</w:sectPr>").ToString();
    }

    /// <summary>Cierra la sección en curso en lo último que se escribió.</summary>
    private void Begin(Section next)
    {
        if (_section is { } current)
        {
            if (_body.Count == 0 || _body[^1].Table is not null || _body[^1].Section.Length > 0) _body.Add(Spacer());
            _body[^1].Section = SectionXml(current);
        }
        _section = next;
    }

    // ---------------------------------------------------------------- Texto corrido y equilibrada

    /// <summary>Una hoja más grande de lo que Word admite se reduce entera.</summary>
    private static (float Width, float Height) Paper(PageModel page)
    {
        float scale = Math.Min(1, MaxPaper / Math.Max(page.Width, page.Height));
        return (MathF.Round(page.Width * scale * 2) / 2, MathF.Round(page.Height * scale * 2) / 2);
    }

    private static Box Content(PageModel p)
    {
        // La línea tiene el alto de su letra: lo que mide el recuadro del texto varía con cada fuente.
        static Box Of(PageBlock b) => b is ParagraphBlock t ? new Box(t.Box.X0, t.FirstBaseline + Below * t.Size - Math.Max(t.Pitch, Natural * t.Size), t.Box.X1, t.Box.Y1) : b.Box;
        return Box.Of(p.Blocks.Select(b => b is ColumnsBlock c ? Box.Of(c.Columns.SelectMany(x => x).Select(Of)) : Of(b)));
    }

    private void FlowPages()
    {
        var pages = _document.Pages;
        // Los márgenes son los mismos en todas las páginas de igual tamaño: si no, cada una sería una sección aparte.
        var margins = pages.Where(p => p.Blocks.Count > 0).GroupBy(Paper).ToDictionary(g => g.Key, g =>
        {
            var boxes = g.Select(Content).ToList();
            var (w, h) = g.Key;
            float footer = g.SelectMany(p => p.Footer).Select(f => f.Box.Y0).DefaultIfEmpty(h - 12).Min(), header = g.SelectMany(p => p.Header).Select(f => f.Box.Y1).DefaultIfEmpty(0).Max();
            float left = Math.Clamp(boxes.Min(b => b.X0), 0, w / 2), right = Math.Clamp(w - boxes.Max(b => b.X1), 0, w / 2 - 10), top = Math.Clamp(boxes.Min(b => b.Y0), Math.Min(header + 1, h / 2), h / 2);
            // Se deja libre todo el espacio de abajo: si la letra mide un poco más, el texto baja y no pasa a otra hoja.
            float bottom = Math.Clamp(h - footer + 2, 8, h / 3);
            if (_mode == WordMode.Editable) bottom = Math.Clamp(Math.Max(bottom, h - boxes.Max(b => b.Y1)), bottom, Math.Max(bottom, 72));
            return (Left: left, Right: right, Top: top, Bottom: bottom);
        });

        ParagraphBlock? open = null; // el último párrafo de la página anterior, que puede seguir en esta
        Item? openItem = null;
        for (int n = 0; n < pages.Count; n++)
        {
            var page = pages[n];
            var paper = Paper(page);
            var m = margins.TryGetValue(paper, out var known) ? known : (Left: 56f, Right: 56f, Top: 56f, Bottom: 40f);
            int header = Edge(_headers, page.Header, pages.Exists(p => p.Header.Count > 0), m.Left, paper.Width - m.Right, out float headerAt);
            int footer = Edge(_footers, page.Footer, pages.Exists(p => p.Footer.Count > 0), m.Left, paper.Width - m.Right, out float footerEnd);
            var next = new Section(paper.Width, paper.Height, m.Left, m.Top, m.Right, m.Bottom, headerAt, page.Footer.Count > 0 ? Math.Max(8, paper.Height - footerEnd) : 20, header, footer, "", false,
                n == 0 && _document.NumberOffset is { } offset && offset != 0 && offset > -2 ? 1 + offset : 0);
            bool same = _section is { } s && s with { Continuous = false, StartAt = 0 } == next with { StartAt = 0 };
            // Una hoja con fondo es una lámina: lo que sigue o lo anterior no puede correrse a ella.
            bool pinned = Pinned(page), pageBreak = same && (_mode != WordMode.Editable || pinned || Pinned(pages[n - 1]));
            if (!same) Begin(next);

            float left = m.Left, right = paper.Width - m.Right, y = m.Top;
            int first = _body.Count;
            float gapAtTop = page.Blocks.Count > 0 ? Content(page).Y0 - m.Top : 0;
            var blocks = page.Blocks;
            var fixedFigures = page.Fixed;
            if (_mode == WordMode.Editable) (blocks, fixedFigures) = Linear(page);
            foreach (var part in blocks)
            {
                if (part is ColumnsBlock columns)
                {
                    // Una página que empieza con columnas no necesita una sección vacía antes.
                    bool fresh = _body.Count == first && !same;
                    string cols = ColumnsXml(columns, left, right);
                    if (fresh) _section = _section! with { Columns = cols };
                    else
                    {
                        if (_body.Count == first)
                        {
                            _body.Add(Spacer());
                            _body[^1].PageBreak = pageBreak;
                        }
                        Begin(next with { Columns = cols, Continuous = true, StartAt = 0 });
                    }
                    float lowest = y;
                    for (int c = 0; c < columns.Columns.Count; c++)
                    {
                        var items = new List<Item>();
                        float at = y;
                        foreach (var b in columns.Columns[c]) Place(items, b, columns.Lefts[c], columns.Rights[c], ref at);
                        if (items.Count == 0) items.Add(Spacer());
                        if (c > 0)
                        {
                            if (items[0].Table is not null) items.Insert(0, Spacer());
                            items[0].ColumnBreak = true;
                        }
                        _body.AddRange(items);
                        lowest = Math.Max(lowest, at);
                    }
                    y = lowest;
                    Begin(next with { Continuous = true, StartAt = 0 });
                    continue;
                }
                int before = _body.Count;
                if (_mode == WordMode.Editable && before == first && open is not null && part is ParagraphBlock p && Continues(open, p))
                {
                    // El párrafo se cortó solo porque se acabó la hoja.
                    var joined = Join(open, p);
                    openItem!.Runs.Clear();
                    Runs(openItem.Runs, joined.Runs, joined.Size, _normal);
                    open = joined;
                    y = p.LastBaseline;
                    first = _body.Count;
                    continue;
                }
                Place(_body, part, left, right, ref y);
                (open, openItem) = part is ParagraphBlock last && _body.Count == before + 1 ? (last, _body[^1]) : (null, null);
            }

            // Lo que va en un lugar fijo, y el salto de página, se apoyan en el primer párrafo.
            var anchors = new StringBuilder();
            foreach (var f in fixedFigures)
            {
                if (PictureXml(f, f.Box) is not { } xml) continue;
                bool behind = f.Place == FigurePlace.Behind;
                anchors.Append("<w:r><w:drawing>").Append(Anchor(f.Box, xml, behind, !behind && _mode != WordMode.Balanced, _drawings)).Append("</w:drawing></w:r>");
            }
            foreach (var r in page.Rotated) anchors.Append(Turned(r));
            if (_body.Count == first && (anchors.Length > 0 || !same || pageBreak || page.Kind == PageKind.Blank)) _body.Add(Spacer());
            if (_body.Count > first)
            {
                if (_body[first].Table is not null && (anchors.Length > 0 || pageBreak)) _body.Insert(first, Spacer());
                else if ((_mode == WordMode.Balanced || pinned) && gapAtTop > 3)
                {
                    // Algunos programas no respetan el espacio antes del primer párrafo de una hoja: un renglón de ese alto sí.
                    _body[first].Before = 0;
                    _body.Insert(first, Spacer(gapAtTop));
                }
                if (page.Kind == PageKind.Blank && same) pageBreak = true;
                if (pageBreak) _body[first].PageBreak = true;
                if (anchors.Length > 0) _body[first].Runs.Insert(0, anchors.ToString());
            }
        }
    }

    private static string ColumnsXml(ColumnsBlock c, float left, float right)
    {
        int count = c.Columns.Count;
        var xml = new StringBuilder().Append(CultureInfo.InvariantCulture, $"<w:cols w:num=\"{count}\" w:equalWidth=\"0\">");
        for (int i = 0; i < count; i++)
        {
            // La primera empieza en el margen y la última termina en él.
            float from = i == 0 ? left : c.Lefts[i], to = i == count - 1 ? right : c.Rights[i];
            float space = i == count - 1 ? 0 : Math.Max(4, c.Lefts[i + 1] - to);
            xml.Append(CultureInfo.InvariantCulture, $"<w:col w:w=\"{Twips(Math.Max(20, to - from))}\" w:space=\"{Twips(space)}\"/>");
        }
        return xml.Append("</w:cols>").ToString();
    }

    /// <summary>En texto corrido no hay nada en un lugar fijo, salvo los fondos: una imagen al lado del texto pasa a su propio renglón.</summary>
    private static (List<PageBlock> Blocks, List<FigureBlock> Fixed) Linear(PageModel page)
    {
        var blocks = page.Blocks.ToList();
        var stay = new List<FigureBlock>();
        foreach (var f in page.Fixed)
        {
            if (f.Place == FigurePlace.Behind)
            {
                // El fondo de unas líneas acompaña a su texto.
                var over = f.Plain < 0 || Large(page, f) ? [] : PageModel.Walk(blocks).OfType<ParagraphBlock>().Where(p => f.Box.Grow(2).Has(p.Box.X0, p.Box.CenterY)).ToList();
                foreach (var p in over) for (int i = 0; i < p.Runs.Count; i++) p.Runs[i] = p.Runs[i] with { Back = f.Plain };
                if (over.Count == 0) stay.Add(f);
                continue;
            }
            int at = blocks.FindIndex(b => b.Box.CenterY > f.Box.CenterY);
            blocks.Insert(at < 0 ? blocks.Count : at, f);
        }
        return (blocks, stay);
    }

    private static bool Large(PageModel page, FigureBlock f) => f.Box.Area > 0.3f * page.Width * page.Height;

    private static bool Pinned(PageModel page) => page.Kind == PageKind.Picture || page.Fixed.Exists(f => f.Place == FigurePlace.Behind && Large(page, f));

    private static bool Continues(ParagraphBlock a, ParagraphBlock b)
    {
        if (a.Heading > 0 || b.Heading > 0 || b.Mark is not null || a.Lines < 2 || Math.Abs(a.Size - b.Size) > 0.3f || a.Tabs.Length > 0 || b.Tabs.Length > 0) return false;
        string before = a.Text.TrimEnd(), after = b.Text.TrimStart();
        return before.Length > 0 && after.Length > 0 && before[^1] is not ('.' or ':' or ';' or '!' or '?' or '…') && char.IsLower(after[0]);
    }

    private static ParagraphBlock Join(ParagraphBlock a, ParagraphBlock b)
    {
        var runs = a.Runs.ToList();
        bool cut = runs[^1].Text is { Length: > 1 } end && end[^1] == '-' && char.IsLetter(end[^2]);
        runs[^1] = runs[^1] with { Text = cut ? runs[^1].Text[..^1] : runs[^1].Text + " " };
        runs.AddRange(b.Runs);
        return new ParagraphBlock
        {
            Box = a.Box, Runs = runs, Size = a.Size, Pitch = a.Pitch, FirstBaseline = a.FirstBaseline, LastBaseline = b.LastBaseline, FirstX = a.FirstX, LeftX = a.LeftX, RightX = a.RightX, Lines = a.Lines + b.Lines,
            Align = a.Align, Mark = a.Mark,
        };
    }

    /// <summary>El número de la parte con ese encabezado o ese pie; 0 si el documento no tiene ninguno.</summary>
    private int Edge(List<string> parts, List<ParagraphBlock> lines, bool any, float left, float right, out float at)
    {
        bool header = ReferenceEquals(parts, _headers);
        at = lines.Count == 0 ? 20 : header ? Math.Max(4, lines.Min(l => l.Box.Y0)) : lines.Max(l => l.Box.Y1);
        if (!any) return 0;
        var xml = new StringBuilder();
        float y = lines.Count == 0 ? 0 : lines.Min(l => l.FirstBaseline + Below * l.Size - l.Pitch);
        foreach (var line in lines.OrderBy(l => l.FirstBaseline))
        {
            var item = Paragraph(line, left, right, ref y);
            item.Runs.Clear();
            item.Right = Math.Min(item.Right, 0);
            // En un encabezado no se guarda el número escrito, que es el de una sola página.
            Runs(item.Runs, line.Runs, line.Size, _normal, links: false);
            Append(xml, item);
        }
        if (lines.Count == 0) xml.Append("<w:p/>");
        string part = Numberless().Replace(xml.ToString(), "$1$2");
        int i = parts.IndexOf(part);
        if (i >= 0) return i + 1;
        parts.Add(part);
        return parts.Count;
    }

    /// <summary>El resultado escrito de un campo cambia en cada página: sin él, los encabezados iguales se reconocen como iguales. Word lo calcula al abrir.</summary>
    [System.Text.RegularExpressions.GeneratedRegex("(<w:fldSimple[^>]*><w:r>(?:<w:rPr>(?:(?!</w:rPr>).)*</w:rPr>)?<w:t[^>]*>)[^<]*(</w:t>)", System.Text.RegularExpressions.RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial System.Text.RegularExpressions.Regex Numberless();

    // ---------------------------------------------------------------- Conservar diseño

    /// <summary>Cada página es su fondo dibujado más el texto en cuadros, en el lugar exacto. Las tablas siguen siendo tablas, sin sus líneas, que ya están en el fondo.</summary>
    private void LayoutPages()
    {
        foreach (var page in _document.Pages)
        {
            var paper = Paper(page);
            var next = new Section(paper.Width, paper.Height, 36, 14, 36, 14, 14, 14, 0, 0, "", false, 0);
            bool same = _section == next;
            if (!same) Begin(next);
            var anchor = Spacer();
            anchor.PageBreak = same;
            foreach (var f in page.Fixed)
            {
                bool behind = f.Place == FigurePlace.Behind;
                if (PictureXml(f, f.Box) is { } xml) anchor.Runs.Append("<w:r><w:drawing>").Append(Anchor(f.Box, xml, true, false, behind ? 0 : _drawings)).Append("</w:drawing></w:r>");
            }
            foreach (var p in page.Header.Concat(page.Blocks.OfType<ParagraphBlock>()).Concat(page.Footer)) anchor.Runs.Append(Placed(p));
            foreach (var r in page.Rotated) anchor.Runs.Append(Turned(r));
            _body.Add(anchor);
            foreach (var t in page.Blocks.OfType<TableBlock>())
            {
                _body.Add(new Item { Table = TableXml(t, 0, 0, true) });
                _body.Add(Spacer());
            }
        }
    }

    private string Placed(ParagraphBlock p)
    {
        float pitch = p.Lines > 1 ? p.Pitch : Natural * p.Size;
        var item = new Item { Line = pitch, Rule = "exact", Align = p.Align switch { TextAlign.Center => "center", TextAlign.Right => "right", TextAlign.Justify => "both", _ => "" } };
        // Holgura para que una letra un poco más ancha no parta las líneas; en un texto justificado cada una ya llega justo al borde.
        float left = Math.Min(p.FirstX, p.LeftX), wide = p.Box.X1 - left, slack = p.Align == TextAlign.Justify ? 0.6f : 6 + 0.05f * wide;
        var (x0, x1) = p.Align switch { TextAlign.Center => (left - slack, p.Box.X1 + slack), TextAlign.Right => (left - slack, p.Box.X1), _ => (left, p.Box.X1 + slack) };
        if (p.Align is TextAlign.Left or TextAlign.Justify)
        {
            float rest = p.Mark is null || p.Lines == 1 ? Math.Max(p.LeftX, left) : p.LeftX;
            item.Left = Snap(rest - left);
            item.First = Snap(p.FirstX - left) - item.Left;
        }
        int[] starts = p.LineStarts;
        if (p.Mark is { } mark)
        {
            Runs(item.Runs, [p.Runs[0] with { Text = mark.Text + "\t", Link = null, Underline = false, Strike = false, Back = -1, Raise = 0 }], p.Size, _normal);
            if (item.First >= 0) item.Tabs = $"<w:tabs><w:tab w:val=\"left\" w:pos=\"{Twips(Math.Max(1, p.LeftX - left))}\"/></w:tabs>";
        }
        if (p.Tabs.Length > 0) item.Tabs = TabStops(p, left, p.RightX);
        Runs(item.Runs, p.Runs, p.Size, _normal, starts, fields: false);
        var xml = new StringBuilder();
        Append(xml, item);
        float top = p.FirstBaseline - 0.8f * pitch;
        return TextBox(new Box(x0, top, x1, top + p.Lines * pitch + 2), xml.ToString());
    }
}
