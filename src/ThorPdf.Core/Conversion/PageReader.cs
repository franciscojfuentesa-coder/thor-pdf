using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Conversion;

/// <summary>
/// Reconstruye una página a partir de lo que se ve en ella: tablas, columnas, párrafos, listas, figuras y texto girado, en orden de lectura. Todo es geometría y
/// estilo; no se interpreta lo que el texto dice. Ante la duda se elige lo que menos altera: dos cosas lado a lado siguen lado a lado, y un texto que no cumple
/// como tabla queda como párrafos.
/// </summary>
public sealed partial class PageReader
{
    /// <summary>Una palabra con sus adornos: el subrayado, el tachado, el fondo y el vínculo se dibujan aparte en un PDF.</summary>
    private sealed class Word(ContentWord source, ContentStyle style)
    {
        public readonly ContentWord Source = source;
        public readonly ContentStyle Style = style;
        public readonly Box Box = new(source.X0, source.Y0, source.X1, source.Y1);
        public bool Underline, Strike, Used;
        public int Back = -1, Raise;
        public string? Link;
        public float Size => Source.Size;
        public float Baseline => Source.Baseline;

        /// <summary>La parte que ocupa la letra, sin el aire de la fuente: así dos líneas seguidas no se tocan.</summary>
        public Box Core => new(Box.X0, Baseline - 0.7f * Size, Box.X1, Baseline + 0.1f * Size);
    }

    /// <summary>Palabras seguidas de una misma línea.</summary>
    private sealed class Line(List<Word> words)
    {
        public readonly List<Word> Words = words;
        public readonly float X0 = words.Min(w => w.Box.X0), X1 = words.Max(w => w.Box.X1);
        public readonly float Size = Main(words).Size, Baseline = Main(words).Baseline;
        public readonly ContentStyle Style = Main(words).Style;

        /// <summary>La marca de lista con que empieza, si es una.</summary>
        public ListMark? Mark;

        /// <summary>Posiciones (en <see cref="Words"/>) ante las que va un tabulador.</summary>
        public readonly List<int> Tabs = [];
        public Box Core => new(X0, Baseline - 0.7f * Size, X1, Baseline + 0.1f * Size);
        public Box Box => Box.Of(Words.Select(w => w.Box));

        private static Word Main(List<Word> words)
        {
            // La que más letras tiene: un número volado o una inicial grande no deciden la línea.
            var best = words[0];
            int most = 0;
            foreach (var g in words.GroupBy(w => (Size: MathF.Round(w.Size * 2), Line: MathF.Round(w.Baseline * 2))))
            {
                int letters = g.Sum(w => w.Source.Text.Length);
                if (letters <= most) continue;
                (most, best) = (letters, g.First());
            }
            return best;
        }
    }

    /// <summary>Una línea o un objeto (tabla, figura) que ocupa un lugar en la página.</summary>
    private sealed record Item(Box Box, Line? Line, PageBlock? Block);

    private readonly PageContent _content;
    private readonly Box _paper;
    private readonly List<Word> _words;
    private readonly List<ContentShape> _shapes;
    private readonly PageModel _page;

    private PageReader(PageContent content, int index, PageKind kind)
    {
        _content = content;
        _paper = new Box(0, 0, content.Width, content.Height);
        _words = [.. content.Words.Select(w => new Word(w with { Text = ListMarks.Readable(w.Text) }, content.Styles[w.Style]))];
        _shapes = [.. content.Shapes];
        _page = new PageModel { Index = index, Width = content.Width, Height = content.Height, Kind = kind, Covered = content.Covered, Truncated = content.Truncated };
    }

    /// <summary>Qué clase de página es, sin analizarla: lo que decide si hace falta dibujarla entera.</summary>
    public static PageKind KindOf(PageContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        int unseen = content.Words.Count(w => w.Unseen);
        if (content.Words.Length == 0) return content.Shapes.Any(s => s.Kind != ContentShapeKind.Fill || s.Rgb != 0xFFFFFF) ? PageKind.Picture : PageKind.Blank;
        // Un escaneo es texto invisible detrás de su foto. Sin una foto grande, ese texto no se ve en ninguna parte.
        bool photo = content.Shapes.Where(s => s.Kind is ContentShapeKind.Image or ContentShapeKind.Drawing).Sum(s => (s.X1 - s.X0) * (s.Y1 - s.Y0)) > 0.4f * content.Width * content.Height;
        return photo && unseen * 2 > content.Words.Length ? PageKind.Recognized : PageKind.Text;
    }

    /// <param name="skip">Palabras que ya se tomaron como encabezado o pie, por su posición en <see cref="PageContent.Words"/>.</param>
    public static PageModel Read(PageContent content, int index, IReadOnlySet<int>? skip = null)
    {
        var kind = KindOf(content);
        var reader = new PageReader(content, index, kind);
        if (kind is PageKind.Picture)
        {
            reader._page.Fixed.Add(new FigureBlock { Box = reader._paper, Place = FigurePlace.Behind, Dpi = content.Shapes.Max(s => s.Dpi) });
            return reader._page;
        }
        if (kind is PageKind.Blank) return reader._page;
        if (skip is not null) foreach (int i in skip) reader._words[i].Used = true;
        reader.Build();
        return reader._page;
    }

    private void Build()
    {
        // En una página escaneada con OCR, la imagen es la foto del mismo texto: dejar las dos lo duplicaría.
        bool recognized = _page.Kind == PageKind.Recognized;
        if (recognized) _shapes.RemoveAll(s => s.Kind != ContentShapeKind.Overlay && new Box(s.X0, s.Y0, s.X1, s.Y1).Area > 0.5f * _paper.Area);
        else
        {
            // Texto invisible en una página que no es un escaneo: nadie lo ve, así que no pasa al documento.
            var unseen = _words.Where(w => !w.Used && w.Source.Unseen).ToList();
            foreach (var w in unseen) w.Used = true;
            _page.Covered += unseen.Count;
        }
        ReadRotated();
        ReadStacked();
        ReadLinks();
        ReadDrawnBullets();
        var tables = ReadRuledTables();
        ReadDecorations();
        var figures = ReadFigures(tables);
        foreach (var f in figures.Where(f => f.Place != FigurePlace.Inline)) _page.Fixed.Add(f);
        var objects = new List<PageBlock>(figures.Where(f => f.Place == FigurePlace.Inline));

        // De adentro hacia afuera: una tabla dentro de otra es contenido de su celda.
        foreach (var grid in tables.OrderBy(t => t.Box.Area))
        {
            objects = FillTable(grid, objects);
            objects.Add(grid.Block!);
        }
        foreach (var rule in LooseRules()) objects.Add(rule);
        _page.Blocks.AddRange(Flow([.. _words.Where(w => !w.Used)], objects, 0));
        // Los fondos que ninguna tabla tomó siguen estando detrás del texto.
        foreach (var s in _shapes.Where(s => s.Kind == ContentShapeKind.Fill && BoxOf(s) is { Width: > 6, Height: > 3 }))
        {
            if (!_page.Fixed.Exists(f => f.Place == FigurePlace.Behind && f.Box.Cut(BoxOf(s)).Area > 0.9f * BoxOf(s).Area)) _page.Fixed.Add(new FigureBlock { Box = BoxOf(s).Cut(_paper), Place = FigurePlace.Behind, Plain = s.Rgb });
        }
    }

    private static float Median(IEnumerable<float> values)
    {
        var list = values.Order().ToList();
        return list.Count == 0 ? 0 : list[list.Count / 2];
    }

    private static Box BoxOf(ContentShape s) => new(s.X0, s.Y0, s.X1, s.Y1);

    // ---------------------------------------------------------------- Palabras

    private void ReadRotated()
    {
        var turned = _words.Where(w => !w.Used && w.Source.Angle != 0).ToList();
        foreach (var w in turned) w.Used = true;
        for (int i = 0; i < turned.Count;)
        {
            int j = i + 1;
            while (j < turned.Count && turned[j].Source.Angle == turned[i].Source.Angle && Math.Abs(turned[j].Size - turned[i].Size) < 1 &&
                   turned[j].Box.Grow(turned[j].Size * 1.5f).Touches(turned[j - 1].Box)) j++;
            var part = turned[i..j];
            _page.Rotated.Add(new RotatedText { Box = Box.Of(part.Select(w => w.Box)), Angle = turned[i].Source.Angle, Runs = Runs(part, []) });
            i = j;
        }
    }

    /// <summary>
    /// Una palabra escrita hacia abajo, letra por letra, en un margen o junto a un cuadro. Renglón por renglón, cada letra parecía un párrafo y se metía entre los del texto.
    /// Una columna de letras sueltas de una tabla no es eso: cada una tiene algo más en su renglón.
    /// </summary>
    private void ReadStacked()
    {
        const int Fewest = 4;
        var letters = _words.Where(w => !w.Used && w.Source.Angle == 0 && w.Source.Text.Length == 1 && char.IsLetter(w.Source.Text[0])).OrderBy(w => w.Baseline).ToList();
        if (letters.Count is < Fewest or > 2000) return;
        var taken = new HashSet<Word>();
        foreach (var first in letters)
        {
            if (taken.Contains(first)) continue;
            var stack = new List<Word> { first };
            float pitch = 0;
            foreach (var next in letters)
            {
                var last = stack[^1];
                float gap = next.Baseline - last.Baseline;
                if (gap <= 0.6f * first.Size || taken.Contains(next) || Math.Abs(next.Box.CenterX - first.Box.CenterX) > 0.4f * first.Size || Math.Abs(next.Size - first.Size) > 0.5f) continue;
                if (gap > 2 * first.Size || (pitch > 0 && Math.Abs(gap - pitch) > 0.15f * pitch)) break;
                if (pitch == 0) pitch = gap;
                stack.Add(next);
            }
            if (stack.Count < Fewest || IsSequence(stack) || stack.Exists(Accompanied) || stack.TrueForAll(InALine)) continue;
            foreach (var w in stack) w.Used = taken.Add(w);
            var runs = Runs(stack, []);
            string word = string.Concat(stack.Select(w => w.Source.Text));
            _page.Rotated.Add(new RotatedText { Box = Box.Of(stack.Select(w => w.Box)), Angle = 0, Stacked = pitch, Runs = [runs[0] with { Text = word }] });
        }

        // A, B, C, D… son las alternativas de una pregunta o las filas de un cuadro.
        static bool IsSequence(List<Word> stack) => Enumerable.Range(1, stack.Count - 1).All(i => char.ToUpperInvariant(stack[i].Source.Text[0]) == char.ToUpperInvariant(stack[i - 1].Source.Text[0]) + 1);

        bool Accompanied(Word w) => _words.Exists(o => o != w && !o.Used && o.Source.Angle == 0 && Math.Abs(o.Baseline - w.Baseline) < 0.6f * w.Size && o.Box.X0 - w.Box.X1 < 1.2f * w.Size && w.Box.X0 - o.Box.X1 < 1.2f * w.Size);

        bool InALine(Word w) => _words.Exists(o => o != w && o.Source.Angle == 0 && !letters.Contains(o) && Math.Abs(o.Baseline - w.Baseline) < 1.5f);
    }

    /// <summary>Muchos programas (los navegadores, entre ellos) dibujan la viñeta en vez de escribirla.</summary>
    private void ReadDrawnBullets()
    {
        var starts = _words.Where(w => !w.Used && w.Source.Angle == 0).OrderBy(w => w.Baseline).ToList();
        float[] lines = [.. starts.Select(w => w.Baseline)];
        for (int i = _shapes.Count - 1; i >= 0; i--)
        {
            var s = _shapes[i];
            var box = BoxOf(s);
            if (s.Kind is not (ContentShapeKind.Drawing or ContentShapeKind.Fill) || box.Width is < 1 or > 12 || box.Height is < 1 or > 12 || Math.Max(box.Width, box.Height) > 1.5f * Math.Min(box.Width, box.Height)) continue;
            int from = Array.BinarySearch(lines, box.CenterY);
            for (int k = from < 0 ? ~from : from; k < starts.Count && lines[k] <= box.CenterY + 20; k++)
            {
                var w = starts[k];
                if (Math.Max(box.Width, box.Height) > 0.75f * w.Size || w.Box.X0 - box.X1 < 0.1f * w.Size || w.Box.X0 - box.X1 > 2.5f * w.Size || (w.Baseline - box.CenterY) / w.Size is < 0.1f or > 0.6f || !Alike(s.Rgb, w.Style.Rgb)) continue;
                if (starts.Exists(o => o != w && Math.Abs(o.Baseline - w.Baseline) < 0.3f * w.Size && o.Box.X0 < w.Box.X0 && o.Box.X1 > box.X0 - 3 * w.Size)) continue;
                _words.Add(new Word(w.Source with { Text = s.Kind == ContentShapeKind.Fill ? "▪" : "•", X0 = box.X0, X1 = box.X1, Y0 = w.Source.Y0, Y1 = w.Source.Y1, Flags = ContentWordFlags.None }, w.Style));
                _shapes.RemoveAt(i);
                break;
            }
        }

        static bool Alike(int a, int b) => Math.Abs((a >> 16) - (b >> 16)) < 48 && Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) < 48 && Math.Abs((a & 255) - (b & 255)) < 48;
    }

    private void ReadLinks()
    {
        foreach (var link in _content.Links)
        {
            // Solo direcciones que un navegador o el correo abren; nada que inicie programas.
            if (!Uri.TryCreate(link.Uri, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https" or "mailto")) continue;
            var box = new Box(link.X0, link.Y0, link.X1, link.Y1).Grow(1);
            foreach (var w in _words) if (box.Has(w.Box.CenterX, w.Baseline - 0.3f * w.Size)) w.Link = uri.AbsoluteUri;
        }
    }

    /// <summary>Subrayados, tachados y fondos de palabras: en un PDF son dibujos sueltos.</summary>
    private void ReadDecorations()
    {
        var words = _words.Where(w => w.Source.Angle == 0).OrderBy(w => w.Baseline).ToList();
        float[] lines = [.. words.Select(w => w.Baseline)];
        for (int i = _shapes.Count - 1; i >= 0; i--)
        {
            var s = _shapes[i];
            var box = BoxOf(s);
            bool rule = s.Kind == ContentShapeKind.Rule && box.Height <= 2.5f && box.Width >= 3, fill = s.Kind == ContentShapeKind.Fill && box.Height < 60;
            if (!rule && !fill) continue;
            bool used = false;
            var marked = new List<Word>();
            int from = Array.BinarySearch(lines, box.Y0 - (rule ? 30 : 1));
            for (int k = from < 0 ? ~from : from; k < words.Count && lines[k] <= box.Y1 + 40; k++)
            {
                var w = words[k];
                float shared = Math.Min(box.X1, w.Box.X1) - Math.Max(box.X0, w.Box.X0);
                if (shared < 0.6f * w.Box.Width) continue;
                if (rule)
                {
                    float at = (box.CenterY - w.Baseline) / w.Size;
                    if (at is > 0.02f and < 0.28f) w.Underline = used = true;
                    else if (at is > -0.42f and < -0.18f) w.Strike = used = true;
                }
                else if (box.Has(w.Box.CenterX, w.Baseline - 0.3f * w.Size) && box.Height <= 2.1f * w.Size)
                {
                    marked.Add(w);
                }
            }
            // Un resaltado mide lo mismo que su texto; el fondo de una fila es mucho más ancho.
            if (marked.Count > 0 && marked.Max(w => w.Box.X1) - marked.Min(w => w.Box.X0) >= 0.8f * (box.Width - marked[0].Size))
            {
                used = true;
                if (s.Rgb != 0xFFFFFF) foreach (var w in marked) w.Back = s.Rgb;
            }
            if (used) _shapes.RemoveAt(i);
        }
    }

    /// <summary>
    /// Las separaciones de una línea que son anchas solo porque está justificada: iguales entre sí, y la línea mide lo mismo que otra vecina de texto corrido.
    /// </summary>
    private static HashSet<int> Stretched(List<List<Word>> rows, int at)
    {
        var row = rows[at];
        var found = new HashSet<int>();
        float Gap(List<Word> r, int i) => r[i].Box.X0 - r[i - 1].Box.X1;
        for (int i = 1; i < row.Count;)
        {
            float size = row[i].Size, gap = Gap(row, i);
            if (gap <= size || gap > 6 * size)
            {
                i++;
                continue;
            }
            int start = i, j = i + 1;
            while (start > 1 && Math.Abs(Gap(row, start - 1) - gap) <= 0.12f * size) start--;
            while (j < row.Count && (row[j].Source.Joined || Math.Abs(Gap(row, j) - gap) <= 0.12f * size)) j++;
            float x0 = row[start - 1].Box.X0, x1 = row[j - 1].Box.X1;
            if ((j - start >= 2 || gap < 2.5f * size) && Beside(at - 1, x0, x1, size) | Beside(at + 1, x0, x1, size)) for (int k = i; k < j; k++) found.Add(k);
            i = j;
        }
        return found;

        bool Beside(int other, float x0, float x1, float size)
        {
            if (other < 0 || other >= rows.Count || Math.Abs(rows[other][0].Baseline - row[0].Baseline) > 2.4f * size) return false;
            var r = rows[other];
            int from = r.FindIndex(w => Math.Abs(w.Box.X0 - x0) < 1.5f);
            if (from < 0) return false;
            for (int k = from; k < r.Count && (k == from || Gap(r, k) <= size); k++) if (k >= from + 2 && Math.Abs(r[k].Box.X1 - x1) < 1.5f) return true;
            return false;
        }
    }

    /// <summary>Junta palabras en líneas y corta cada una donde hay un espacio de columna.</summary>
    private static List<Line> Lines(List<Word> words)
    {
        var rows = new List<List<Word>>();
        foreach (var w in words.OrderBy(w => w.Baseline).ThenBy(w => w.Box.X0))
        {
            var row = rows.Count > 0 ? rows[^1] : null;
            if (row is not null && w.Baseline - row[0].Baseline <= 0.2f * Math.Min(w.Size, row[0].Size)) row.Add(w);
            else rows.Add([w]);
        }
        var parts = new List<List<Word>>();
        foreach (var row in rows) row.Sort((a, b) => a.Box.X0.CompareTo(b.Box.X0));
        for (int r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            var part = new List<Word> { row[0] };
            var stretched = Stretched(rows, r);
            for (int i = 1; i < row.Count; i++)
            {
                if (row[i].Box.X0 - part.Max(w => w.Box.X1) > Math.Max(row[i].Size, part[^1].Size) * 1.0f && !stretched.Contains(i))
                {
                    parts.Add(part);
                    part = [];
                }
                part.Add(row[i]);
            }
            parts.Add(part);
        }
        // Un número volado (o un subíndice) tiene otra base y letra más chica: vuelve con la palabra que tiene al lado.
        for (int i = parts.Count - 1; i >= 0; i--)
        {
            var small = parts[i];
            if (small.Sum(w => w.Source.Text.Length) > 8) continue;
            float size = small[0].Size, x0 = small[0].Box.X0, x1 = small[^1].Box.X1, at = small[0].Baseline;
            var host = parts.Where(p => p != small && p[0].Size > size * 1.2f && Math.Abs(p[0].Baseline - at) <= 0.6f * p[0].Size && Math.Abs(p[0].Baseline - at) > 0.02f * p[0].Size)
                .FirstOrDefault(p => p.Any(w => Math.Abs(x0 - w.Box.X1) <= 0.25f * w.Size || Math.Abs(w.Box.X0 - x1) <= 0.25f * w.Size));
            if (host is null) continue;
            foreach (var w in small) w.Raise = w.Baseline < host[0].Baseline ? 1 : -1;
            host.AddRange(small);
            host.Sort((a, b) => a.Box.X0.CompareTo(b.Box.X0));
            parts.RemoveAt(i);
        }
        var lines = parts.Select(p => new Line(p)).OrderBy(l => l.Baseline).ThenBy(l => l.X0).ToList();
        // «1.» y su texto van juntos, aunque el espacio entre ellos parezca el de una columna.
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var first = l.Words[0];
            var mark = ListMarks.Parse(first.Source.Text, first.Style.Font.Contains("Wingdings", StringComparison.OrdinalIgnoreCase) || first.Style.Font.Contains("Symbol", StringComparison.OrdinalIgnoreCase));
            if (mark is null) continue;
            if (l.Words.Count > 1)
            {
                if (!l.Words[1].Source.Joined) l.Mark = mark;
                continue;
            }
            int next = lines.FindIndex(o => o != l && Math.Abs(o.Baseline - l.Baseline) <= 0.25f * o.Size && o.X0 > l.X0 && o.X0 - l.X1 < 4.5f * o.Size);
            if (next < 0) continue;
            lines[Math.Min(i, next)] = new Line([.. l.Words, .. lines[next].Words]) { Mark = mark };
            lines.RemoveAt(Math.Max(i, next));
            if (next < i) i--;
        }
        return lines;
    }

    // ---------------------------------------------------------------- Orden de lectura

    /// <summary>Reparte lo que hay en una zona en bloques, de arriba abajo; donde hay columnas, primero una y después la otra.</summary>
    private List<PageBlock> Flow(List<Word> words, List<PageBlock> objects, int depth)
    {
        var items = Lines(words).Select(l => new Item(l.Core, l, null)).Concat(objects.Select(o => new Item(o.Box, null, o))).OrderBy(i => i.Box.Y0).ThenBy(i => i.Box.X0).ToList();
        return Arrange(items, depth);
    }

    private sealed class Row(Item first)
    {
        public readonly List<Item> Items = [first];
        public float Y0 = first.Box.Y0, Y1 = first.Box.Y1;
    }

    private List<PageBlock> Arrange(List<Item> items, int depth)
    {
        var blocks = new List<PageBlock>();
        if (items.Count == 0) return blocks;
        var rows = new List<Row>();
        foreach (var item in items)
        {
            var last = rows.Count > 0 ? rows[^1] : null;
            if (last is not null && Math.Min(last.Y1, item.Box.Y1) - Math.Max(last.Y0, item.Box.Y0) > 0.15f * Math.Min(item.Box.Height, last.Y1 - last.Y0))
            {
                last.Items.Add(item);
                last.Y1 = Math.Max(last.Y1, item.Box.Y1);
            }
            else rows.Add(new Row(item));
        }

        float size = Median(items.Where(i => i.Line is not null).Select(i => i.Line!.Size));
        if (size <= 0) size = 10;
        var pending = new List<Item>(); // renglones de una sola columna
        var area = Box.Of(items.Select(i => i.Box));
        void Flush()
        {
            if (pending.Count > 0) blocks.AddRange(Single(pending, area));
            pending.Clear();
        }

        for (int i = 0; i < rows.Count;)
        {
            var gutters = Gutters(rows[i], size);
            if (gutters.Count == 0)
            {
                if (rows[i].Items.Count > 1 && rows[i].Items.Exists(x => x.Block is not null)) Overlapped(rows[i]);
                pending.AddRange(rows[i].Items.OrderBy(x => x.Box.Y0));
                i++;
                continue;
            }
            int j = i + 1;
            var gaps = new List<float>();
            while (j < rows.Count)
            {
                float gap = rows[j].Y0 - rows[j - 1].Y1;
                float limit = Math.Max(2.4f * size, gaps.Count > 0 ? 1.7f * Median(gaps) : 0);
                if (gap > limit) break;
                var left = Shared(gutters, rows[j], size);
                // Un renglón que solo cruza algunas separaciones (el título de dos columnas) no puede borrar las demás.
                if (left.Count == 0 || (rows[j].Items.Count == 1 && gap > 1.6f * Median(gaps.Append(gap)) && gap > size)) break;
                gutters = left;
                gaps.Add(gap);
                j++;
            }
            // El título que viene después de una tabla está solo en su renglón y tiene otra letra: no es su última fila.
            while (j - i > 2 && rows[j - 1].Items is [{ Line: { } alone }] && Median(rows.Skip(i).Take(j - i - 1).SelectMany(x => x.Items).Where(x => x.Line is not null).Select(x => x.Line!.Size)) is > 0 and var usual && Math.Abs(alone.Size - usual) > 0.06f * usual) j--;
            // Los renglones sueltos del final, si están más separados que el resto, no son de este grupo.
            var group = rows[i..j];
            if (group.Count == 1 && group[0].Items.TrueForAll(x => x.Line is not null) && group[0].Items.Count <= 1 + gutters.Count && IsOneLine(group[0], size))
            {
                pending.Add(OneLine(group[0]));
                i = j;
                continue;
            }
            Flush();
            blocks.AddRange(SideBySide(group, gutters, size, depth));
            i = j;
        }
        Flush();
        return blocks;
    }

    /// <summary>Las separaciones verticales que nada cruza en un renglón.</summary>
    private static List<(float X0, float X1)> Gutters(Row row, float size)
    {
        var result = new List<(float, float)>();
        float end = float.MaxValue;
        foreach (var item in row.Items.OrderBy(i => i.Box.X0))
        {
            if (end != float.MaxValue && item.Box.X0 - end >= Math.Max(6, 0.8f * size)) result.Add((end, item.Box.X0));
            end = end == float.MaxValue ? item.Box.X1 : Math.Max(end, item.Box.X1);
        }
        return result;
    }

    private static List<(float X0, float X1)> Shared(List<(float X0, float X1)> gutters, Row row, float size)
    {
        var result = new List<(float X0, float X1)>();
        foreach (var gutter in gutters)
        {
            // Lo que queda libre de cada separación al sumar este renglón: el tramo más ancho.
            var free = new List<(float X0, float X1)> { gutter };
            foreach (var item in row.Items)
            {
                var next = new List<(float, float)>();
                foreach (var (a, b) in free)
                {
                    if (item.Box.X1 <= a || item.Box.X0 >= b)
                    {
                        next.Add((a, b));
                        continue;
                    }
                    if (item.Box.X0 > a) next.Add((a, item.Box.X0));
                    if (item.Box.X1 < b) next.Add((item.Box.X1, b));
                }
                free = next;
            }
            var wide = free.Where(f => f.X1 - f.X0 >= Math.Max(5, 0.6f * size)).ToList();
            // Una columna que estaba vacía en los renglones de arriba parte una separación en dos.
            result.AddRange(wide);
        }
        return result;
    }

    /// <summary>Una figura encimada con texto no puede ir en el mismo renglón: queda fija en su lugar.</summary>
    private void Overlapped(Row row)
    {
        for (int i = row.Items.Count - 1; i >= 0 && row.Items.Count > 1; i--)
        {
            if (row.Items[i].Block is not FigureBlock f) continue;
            f.Place = row.Items.Exists(o => o.Line is { } l && l.Core.Touches(f.Box)) ? FigurePlace.Behind : FigurePlace.Floating;
            _page.Fixed.Add(f);
            row.Items.RemoveAt(i);
        }
    }

    /// <summary>Dos trozos de texto en un mismo renglón, sin nada parecido arriba ni abajo: una línea con un espacio grande.</summary>
    private static bool IsOneLine(Row row, float size) => row.Items.Max(i => i.Line!.Baseline) - row.Items.Min(i => i.Line!.Baseline) <= 0.25f * size;

    private static Item OneLine(Row row)
    {
        var parts = row.Items.OrderBy(i => i.Box.X0).Select(i => i.Line!).ToList();
        var line = new Line([.. parts.SelectMany(p => p.Words)]) { Mark = parts[0].Mark };
        int at = 0;
        for (int i = 0; i < parts.Count - 1; i++)
        {
            at += parts[i].Words.Count;
            if (parts[i + 1].X0 - parts[i].X1 > 2.5f * line.Size) line.Tabs.Add(at);
        }
        return new Item(line.Core, line, null);
    }

    private IEnumerable<PageBlock> SideBySide(List<Row> rows, List<(float X0, float X1)> gutters, float size, int depth)
    {
        int count = gutters.Count + 1;
        var columns = new List<Item>[count];
        for (int c = 0; c < count; c++) columns[c] = [];
        int ColumnOf(Item item)
        {
            int c = 0;
            while (c < gutters.Count && item.Box.CenterX > (gutters[c].X0 + gutters[c].X1) / 2) c++;
            return c;
        }
        foreach (var item in rows.SelectMany(r => r.Items)) columns[ColumnOf(item)].Add(item);
        if (columns.Any(c => c.Count == 0))
        {
            // Una separación que quedó sin nada a un lado no separa.
            var keep = Enumerable.Range(0, gutters.Count).Where(g => columns[g].Count > 0 && columns.Skip(g + 1).Any(c => c.Count > 0)).Select(g => gutters[g]).ToList();
            if (keep.Count == gutters.Count || keep.Count == 0) return Single([.. rows.SelectMany(r => r.Items)], Box.Of(rows.SelectMany(r => r.Items).Select(i => i.Box)));
            return SideBySide(rows, keep, size, depth);
        }
        var boxes = columns.Select(c => Box.Of(c.Select(i => i.Box))).ToArray();
        bool[] prose = [.. columns.Select((c, k) => IsProse(c, boxes[k]))];
        bool[] pictures = [.. columns.Select(c => c.TrueForAll(i => i.Block is FigureBlock))];

        if (prose.Count(p => p) >= 2 && Enumerable.Range(0, count).All(k => prose[k] || pictures[k] || columns[k].Count(i => i.Line is not null) >= 3) && count <= 6)
        {
            return
            [
                new ColumnsBlock
                {
                    Box = Box.Of(boxes), Lefts = [.. boxes.Select(b => b.X0)], Rights = [.. boxes.Select(b => b.X1)],
                    Columns = [.. columns.Select(c => Arrange([.. c.OrderBy(i => i.Box.Y0)], depth + 1))],
                },
            ];
        }
        if (columns.All(c => c.TrueForAll(i => i.Line is not null)) && !prose.Any(p => p) && OpenTable(rows, gutters, columns, boxes) is { } table) return [table];
        if (depth > 6) return Single([.. rows.SelectMany(r => r.Items)], Box.Of(boxes));

        // Ni tabla ni columnas de texto: cosas puestas una al lado de la otra.
        var all = Box.Of(boxes);
        float[] xs = [all.X0, .. gutters.Select((g, k) => Math.Max(boxes[k].X1 + 1, boxes[k + 1].X0 - 4)), all.X1];
        return
        [
            new TableBlock
            {
                Kind = TableKind.Layout, Box = all, Xs = xs, Ys = [all.Y0, all.Y1],
                Cells = [.. columns.Select((c, k) => new TableCell
                {
                    Row = 0, Column = k, Box = new Box(xs[k], all.Y0, xs[k + 1], all.Y1),
                    Blocks = [.. Arrange([.. c.OrderBy(i => i.Box.Y0)], depth + 1).SelectMany(b => b is ColumnsBlock inner ? inner.Columns.SelectMany(x => x) : [b])],
                })],
            },
        ];
    }

    /// <summary>Texto corrido: varias líneas que llenan el ancho de su columna. Una columna de datos no lo hace.</summary>
    private static bool IsProse(List<Item> column, Box box)
    {
        var lines = column.Where(i => i.Line is not null).Select(i => i.Line!).ToList();
        if (lines.Count < 4) return false;
        double words = lines.Average(l => l.Words.Count(w => !w.Source.Joined));
        return words >= 3.5 && Median(lines.Select(l => (l.X1 - l.X0) / Math.Max(1, box.Width))) >= 0.7f && lines.Count(l => l.Mark is not null) * 2 < lines.Count;
    }

    // ---------------------------------------------------------------- Una sola columna

    private List<PageBlock> Single(List<Item> items, Box area)
    {
        var blocks = new List<PageBlock>();
        var lines = new List<Line>();
        void Flush()
        {
            if (lines.Count > 0) blocks.AddRange(Paragraphs(lines, area.X0, area.X1));
            lines.Clear();
        }
        foreach (var item in items.OrderBy(i => i.Box.Y0))
        {
            if (item.Line is { } line)
            {
                lines.Add(line);
                continue;
            }
            if (item.Block is RuleBlock or FigureBlock or TableBlock or ColumnsBlock)
            {
                Flush();
                blocks.Add(item.Block);
            }
        }
        Flush();
        return blocks;
    }
}
