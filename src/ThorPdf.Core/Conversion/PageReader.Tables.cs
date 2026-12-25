using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Conversion;

public sealed partial class PageReader
{
    private const int MaxTableColumns = 63, MaxTableRows = 2_000;

    /// <summary>Una tabla con líneas, todavía sin su texto.</summary>
    private sealed class Grid
    {
        public required Box Box { get; init; }
        public required float[] Xs { get; init; }
        public required float[] Ys { get; init; }

        /// <summary>De cada celda, el índice de la que la contiene: una celda unida apunta a la de arriba a la izquierda.</summary>
        public required int[] Owner { get; init; }
        public required List<ContentShape> Rules { get; init; }
        public TableBlock? Block { get; set; }
    }

    private sealed class Edge(bool across, float at, float from, float to, int rgb)
    {
        public readonly bool Across = across;
        public readonly float At = at;
        public float From = from, To = to;
        public readonly int Rgb = rgb;
        public readonly List<ContentShape> Shapes = [];
        public int Group;
    }

    /// <summary>
    /// Busca tablas dibujadas con líneas. Un grupo de líneas que se cruzan es una tabla si forma una cuadrícula con su borde; un diagrama de cajas y flechas no lo
    /// cumple y queda como dibujo.
    /// </summary>
    private List<Grid> ReadRuledTables()
    {
        var edges = new List<Edge>();
        foreach (bool across in (bool[])[true, false])
        {
            var rules = _shapes.Where(s => s.Kind == ContentShapeKind.Rule && (across ? s.X1 - s.X0 >= s.Y1 - s.Y0 : s.Y1 - s.Y0 > s.X1 - s.X0))
                .Select(s => (Shape: s, At: across ? (s.Y0 + s.Y1) / 2 : (s.X0 + s.X1) / 2, From: across ? s.X0 : s.Y0, To: across ? s.X1 : s.Y1))
                .OrderBy(r => MathF.Round(r.At)).ThenBy(r => r.From).ToList();
            foreach (var r in rules)
            {
                Edge? same = null;
                for (int k = edges.Count - 1; k >= 0 && edges[k].Across == across && r.At - edges[k].At <= 3; k--)
                {
                    if (Math.Abs(edges[k].At - r.At) > 1.2f || r.From > edges[k].To + 2.5f || r.To < edges[k].From - 2.5f) continue;
                    same = edges[k];
                    break;
                }
                if (same is null) edges.Add(same = new Edge(across, r.At, r.From, r.To, r.Shape.Rgb));
                same.From = Math.Min(same.From, r.From);
                same.To = Math.Max(same.To, r.To);
                same.Shapes.Add(r.Shape);
            }
        }
        var flat = edges.Where(e => e.Across && e.To - e.From > 6).ToList();
        var tall = edges.Where(e => !e.Across && e.To - e.From > 5).ToList();
        if (flat.Count < 2 || tall.Count < 2 || (long)flat.Count * tall.Count > 4_000_000) return [];

        // Las líneas que se tocan son del mismo dibujo.
        var all = flat.Concat(tall).ToList();
        for (int i = 0; i < all.Count; i++) all[i].Group = i;
        var parent = Enumerable.Range(0, all.Count).ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        foreach (var h in flat)
        {
            foreach (var v in tall)
            {
                if (v.At >= h.From - 2.5f && v.At <= h.To + 2.5f && h.At >= v.From - 2.5f && h.At <= v.To + 2.5f) parent[Root(h.Group)] = Root(v.Group);
            }
        }

        var grids = new List<Grid>();
        foreach (var group in all.GroupBy(e => Root(e.Group)))
        {
            var hs = group.Where(e => e.Across).ToList();
            var vs = group.Where(e => !e.Across).ToList();
            if (hs.Count < 2 || vs.Count < 2) continue;
            float[] ys = Merge(hs.Select(e => e.At)), xs = Merge(vs.Select(e => e.At));
            if (xs.Length < 2 || ys.Length < 2 || xs.Length > MaxTableColumns + 1 || ys.Length > MaxTableRows + 1) continue;
            int columns = xs.Length - 1, rows = ys.Length - 1;

            bool Has(List<Edge> list, float at, float from, float to)
            {
                float covered = 0;
                foreach (var e in list) if (Math.Abs(e.At - at) <= 3) covered += Math.Max(0, Math.Min(e.To, to) - Math.Max(e.From, from));
                return covered >= 0.7f * (to - from);
            }
            // El borde exterior tiene que estar: si no, es un dibujo.
            int sides = 0;
            for (int c = 0; c < columns; c++) sides += (Has(hs, ys[0], xs[c], xs[c + 1]) ? 1 : 0) + (Has(hs, ys[^1], xs[c], xs[c + 1]) ? 1 : 0);
            for (int r = 0; r < rows; r++) sides += (Has(vs, xs[0], ys[r], ys[r + 1]) ? 1 : 0) + (Has(vs, xs[^1], ys[r], ys[r + 1]) ? 1 : 0);
            if (sides < 0.6 * 2 * (columns + rows)) continue;

            var owner = Enumerable.Range(0, rows * columns).ToArray();
            int Cell(int i)
            {
                while (owner[i] != i) i = owner[i];
                return i;
            }
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    int here = r * columns + c;
                    if (c + 1 < columns && !Has(vs, xs[c + 1], ys[r], ys[r + 1])) Unite(here, here + 1);
                    if (r + 1 < rows && !Has(hs, ys[r + 1], xs[c], xs[c + 1])) Unite(here, here + columns);
                }
            }
            void Unite(int a, int b)
            {
                (a, b) = (Cell(a), Cell(b));
                if (a != b) owner[Math.Max(a, b)] = Math.Min(a, b);
            }
            for (int i = 0; i < owner.Length; i++) owner[i] = Cell(i);
            // Una celda unida tiene que ser un rectángulo; si no lo es, se deja sin unir.
            foreach (var cell in Enumerable.Range(0, owner.Length).GroupBy(i => owner[i]).Where(g => g.Count() > 1).ToList())
            {
                int r0 = cell.Min(i => i / columns), r1 = cell.Max(i => i / columns), c0 = cell.Min(i => i % columns), c1 = cell.Max(i => i % columns);
                if ((r1 - r0 + 1) * (c1 - c0 + 1) == cell.Count()) continue;
                foreach (int i in cell) owner[i] = i;
            }
            grids.Add(new Grid { Box = new Box(xs[0], ys[0], xs[^1], ys[^1]), Xs = xs, Ys = ys, Owner = owner, Rules = [.. group.SelectMany(e => e.Shapes)] });
        }
        // Un recuadro vacío no es una tabla. Lo que sí lo es se quita de los dibujos.
        grids.RemoveAll(g => !_words.Exists(w => !w.Used && g.Box.Has(w.Box.CenterX, w.Box.CenterY)));
        foreach (var g in grids)
        {
            var used = g.Rules.ToHashSet(ReferenceEqualityComparer.Instance);
            _shapes.RemoveAll(used.Contains);
        }
        // Un fondo con texto encima y sin borde es un recuadro de una celda.
        foreach (var s in _shapes.Where(s => s.Kind == ContentShapeKind.Fill && s.Rgb != 0xFFFFFF).ToList())
        {
            var box = BoxOf(s);
            if (box.Area > 0.5f * _paper.Area || box.Width < 20 || box.Height < 9 || grids.Exists(g => g.Box.Grow(3).Has(box.CenterX, box.CenterY))) continue;
            var inside = _words.Where(w => !w.Used && w.Source.Angle == 0 && box.Has(w.Box.CenterX, w.Box.CenterY)).ToList();
            if (inside.Count == 0) continue;
            // Un fondo de una línea que mide lo que su texto es un resaltado; si tiene otros iguales cerca, son las filas de una tabla.
            if (box.Height <= 2.1f * inside.Max(w => w.Size) &&
                (inside.Max(w => w.Box.X1) - inside.Min(w => w.Box.X0) >= 0.8f * (box.Width - inside[0].Size) || Lines(inside).Count > 1 ||
                 _words.Exists(w => !inside.Contains(w) && w.Box.X0 < box.X1 && w.Box.X1 > box.X0 && w.Baseline > box.Y1 && w.Baseline < box.Y1 + 1.3f * box.Height && Cells(w)))) continue;
            bool Cells(Word near) => Lines([.. _words.Where(w => w.Source.Angle == 0 && Math.Abs(w.Baseline - near.Baseline) < 1 && w.Box.X0 < box.X1 && w.Box.X1 > box.X0)]).Count > 1;
            if (_shapes.Exists(o => o != s && o.Kind is ContentShapeKind.Drawing or ContentShapeKind.Image && BoxOf(o).Cut(box).Area > 0)) continue; // parte de un dibujo
            grids.Add(new Grid { Box = box, Xs = [box.X0, box.X1], Ys = [box.Y0, box.Y1], Owner = [0], Rules = [] });
        }
        return grids;

        static float[] Merge(IEnumerable<float> values)
        {
            var result = new List<(float Sum, int Count)>();
            foreach (float v in values.Order())
            {
                if (result.Count > 0 && v - result[^1].Sum / result[^1].Count <= 3) result[^1] = (result[^1].Sum + v, result[^1].Count + 1);
                else result.Add((v, 1));
            }
            return [.. result.Select(r => r.Sum / r.Count)];
        }
    }

    /// <summary>Pone en cada celda lo que tiene dentro. Devuelve los objetos que quedaron fuera de la tabla.</summary>
    private List<PageBlock> FillTable(Grid grid, List<PageBlock> objects)
    {
        int columns = grid.Xs.Length - 1, rows = grid.Ys.Length - 1;
        bool ruled = grid.Rules.Count > 0;
        var words = _words.Where(w => !w.Used && w.Source.Angle == 0 && grid.Box.Has(w.Box.CenterX, w.Baseline - 0.3f * w.Size)).ToLookup(w => At(w.Box.CenterX, w.Baseline - 0.3f * w.Size));
        var inside = objects.Where(o => grid.Box.Grow(1).Has(o.Box.CenterX, o.Box.CenterY) && o.Box.Area < grid.Box.Area).ToLookup(o => At(o.Box.CenterX, o.Box.CenterY));
        int At(float x, float y)
        {
            int c = 0, r = 0;
            while (c < columns - 1 && x > grid.Xs[c + 1]) c++;
            while (r < rows - 1 && y > grid.Ys[r + 1]) r++;
            return grid.Owner[r * columns + c];
        }
        var fills = _shapes.Where(s => s.Kind == ContentShapeKind.Fill && grid.Box.Grow(2).Has((s.X0 + s.X1) / 2, (s.Y0 + s.Y1) / 2)).ToList();
        var cells = new List<TableCell>();
        foreach (var cell in Enumerable.Range(0, rows * columns).GroupBy(i => grid.Owner[i]))
        {
            int r0 = cell.Min(i => i / columns), r1 = cell.Max(i => i / columns), c0 = cell.Min(i => i % columns), c1 = cell.Max(i => i % columns);
            var box = new Box(grid.Xs[c0], grid.Ys[r0], grid.Xs[c1 + 1], grid.Ys[r1 + 1]);
            // El último fondo dibujado es el que se ve.
            int back = fills.LastOrDefault(s => BoxOf(s).Cut(box).Area >= 0.75f * box.Area)?.Rgb ?? -1;
            var own = words[cell.Key].ToList();
            var blocks = Flow(own, [.. inside[cell.Key]], 3);
            AlignInCell(blocks, box);
            foreach (var w in own) w.Used = true;
            cells.Add(new TableCell
            {
                Row = r0, Column = c0, RowSpan = r1 - r0 + 1, ColumnSpan = c1 - c0 + 1, Box = box, Blocks = blocks, Back = back == 0xFFFFFF ? -1 : back,
                Borders = ruled ? (true, true, true, true) : default,
            });
        }
        foreach (var s in fills) _shapes.Remove(s);
        var kind = rows * columns == 1 || cells.Count == 1 ? TableKind.Panel : TableKind.Ruled;
        grid.Block = new TableBlock { Kind = kind, Box = grid.Box, Xs = grid.Xs, Ys = grid.Ys, Cells = cells, BorderRgb = ruled ? grid.Rules[0].Rgb : 0 };
        if (kind == TableKind.Ruled) AlignColumns(grid.Block);
        return [.. objects.Where(o => !inside.Any(g => g.Contains(o)))];
    }

    /// <summary>Alineación de un texto dentro de su celda, por el espacio que deja a cada lado.</summary>
    private static void AlignInCell(List<PageBlock> blocks, Box cell)
    {
        foreach (var p in blocks.OfType<ParagraphBlock>().Where(p => p.Mark is null && p.Align != TextAlign.Justify))
        {
            // Con varias líneas ya se sabe por sus comienzos.
            if (p.Lines > 1 && (p.Align != TextAlign.Left || Math.Abs(p.FirstX - p.LeftX) < 1.5f)) continue;
            float before = p.Box.X0 - cell.X0, after = cell.X1 - p.Box.X1;
            p.Align = Math.Abs(before - after) <= Math.Max(2, 0.04f * cell.Width) && before > 7 ? TextAlign.Center : after < 9 && before > 1.8f * after + 3 ? TextAlign.Right : TextAlign.Left;
        }
    }

    /// <summary>Un texto que llena su celda no dice cómo está alineado: lo dicen los demás de su columna.</summary>
    private static void AlignColumns(TableBlock table)
    {
        for (int c = 0; c < table.Columns; c++)
        {
            var own = table.Cells.Where(x => x.Column == c && x.ColumnSpan == 1 && x.Blocks.Count == 1 && x.Blocks[0] is ParagraphBlock { Lines: 1 }).ToList();
            if (own.Count < 3) continue;
            var paragraphs = own.ConvertAll(x => (ParagraphBlock)x.Blocks[0]);
            // Si todos los datos miden lo mismo, sus dos bordes coinciden: vale el lugar que ocupan en la celda.
            var align = Common(paragraphs.Skip(1).ToList(), paragraphs.Skip(1).GroupBy(p => p.Align).MaxBy(g => g.Count())!.Key);
            foreach (var p in paragraphs.Where((p, k) => k > 0 || Fits(p, align))) p.Align = align;

            bool Fits(ParagraphBlock p, TextAlign a) => a switch
            {
                TextAlign.Right => Math.Abs(p.Box.X1 - Median(paragraphs.Skip(1).Select(x => x.Box.X1))) < 2,
                TextAlign.Left => Math.Abs(p.Box.X0 - Median(paragraphs.Skip(1).Select(x => x.Box.X0))) < 2,
                _ => Math.Abs(p.Box.CenterX - Median(paragraphs.Skip(1).Select(x => x.Box.CenterX))) < 2,
            };
        }
    }

    /// <summary>El borde que comparten: izquierdo, derecho o ninguno (centrado).</summary>
    private static TextAlign Common(List<ParagraphBlock> cells, TextAlign tie)
    {
        static float Spread(IEnumerable<float> v)
        {
            var list = v.ToList();
            float m = Median(list);
            return list.Average(x => Math.Abs(x - m));
        }
        float left = Spread(cells.Select(p => p.Box.X0)), right = Spread(cells.Select(p => p.Box.X1)), center = Spread(cells.Select(p => p.Box.CenterX));
        if (left < 0.8f && right < 0.8f) return tie;
        return left <= right + 0.05f && left <= center + 0.3f ? TextAlign.Left : right <= center + 0.05f ? TextAlign.Right : TextAlign.Center;
    }

    /// <summary>
    /// Una tabla sin líneas: renglones con textos cortos que comparten sus columnas. Null si no se parece a una; por ejemplo, si solo un renglón tiene varias
    /// columnas.
    /// </summary>
    private TableBlock? OpenTable(List<Row> rows, List<(float X0, float X1)> gutters, List<Item>[] columns, Box[] boxes)
    {
        int count = columns.Length;
        // Renglones de verdad: los de un grupo pueden haberse juntado si las columnas no están a la misma altura.
        var lines = rows.SelectMany(r => r.Items).Select(i => i.Line!).OrderBy(l => l.Baseline).ToList();
        float size = Median(lines.Select(l => l.Size));
        var tableRows = new List<List<Line>>();
        foreach (var l in lines)
        {
            if (tableRows.Count > 0 && Math.Abs(l.Baseline - tableRows[^1][0].Baseline) <= 0.45f * size) tableRows[^1].Add(l);
            else tableRows.Add([l]);
        }
        int Column(Line l)
        {
            int c = 0;
            while (c < gutters.Count && (l.X0 + l.X1) / 2 > (gutters[c].X0 + gutters[c].X1) / 2) c++;
            return c;
        }
        int wide = tableRows.Count(r => r.Select(Column).Distinct().Count() >= 2);
        if (wide < 2 || wide < 0.45 * tableRows.Count || tableRows.Count > MaxTableRows || count > MaxTableColumns) return null;

        // Una línea sin nada en la primera columna, pegada a la anterior, sigue a la celda de arriba.
        float[] steps = [.. tableRows.Zip(tableRows.Skip(1)).Where(p => p.Second.Exists(l => Column(l) == 0)).Select(p => p.Second[0].Baseline - p.First[0].Baseline)];
        float usual = steps.Length > 0 ? Median(steps) : 0;
        var merged = new List<List<Line>>();
        foreach (var r in tableRows)
        {
            float step = merged.Count > 0 ? r[0].Baseline - merged[^1].Max(l => l.Baseline) : float.MaxValue;
            bool follows = merged.Count > 0 && !r.Exists(l => Column(l) == 0) && step < 1.5f * size && (step < 0.8f * usual || r.TrueForAll(l => merged[^1].Exists(o => Column(o) == Column(l) && o.X1 - o.X0 > 0.75f * boxes[Column(l)].Width)))
                           && r.Count < count;
            if (follows) merged[^1].AddRange(r);
            else merged.Add([.. r]);
        }
        if (merged.Count < 2) return null;

        var all = Box.Of(boxes);
        float[] xs = [all.X0 - 4, .. gutters.Select(g => (g.X0 + g.X1) / 2), all.X1 + 4];
        var ys = new float[merged.Count + 1];
        for (int r = 0; r < merged.Count; r++)
        {
            float top = merged[r].Min(l => l.Core.Y0);
            ys[r] = r == 0 ? top - 0.35f * size : (merged[r - 1].Max(l => l.Core.Y1) + top) / 2;
        }
        ys[^1] = merged[^1].Max(l => l.Core.Y1) + 0.35f * size;
        var under = _shapes.Where(s => s.Kind == ContentShapeKind.Rule && s.X1 - s.X0 > 0.3f * all.Width && s.Y1 - s.Y0 < 3 && s.Y0 > all.Y0 - size && s.Y1 < all.Y1 + 1.5f * size).ToList();
        var fills = _shapes.Where(s => s.Kind == ContentShapeKind.Fill && all.Grow(size).Has((s.X0 + s.X1) / 2, (s.Y0 + s.Y1) / 2)).ToList();
        var cells = new List<TableCell>();
        for (int r = 0; r < merged.Count; r++)
        {
            for (int c = 0; c < count; c++)
            {
                var own = merged[r].Where(l => Column(l) == c).ToList();
                var box = new Box(xs[c], ys[r], xs[c + 1], ys[r + 1]);
                int back = fills.LastOrDefault(s => BoxOf(s).Cut(box).Area >= 0.6f * box.Area)?.Rgb ?? -1;
                bool Line(float y) => under.Exists(s => Math.Abs((s.Y0 + s.Y1) / 2 - y) <= 0.45f * size && s.X0 <= box.CenterX && s.X1 >= box.CenterX);
                cells.Add(new TableCell
                {
                    Row = r, Column = c, Box = box, Back = back == 0xFFFFFF ? -1 : back, Borders = (false, Line(ys[r]), false, Line(ys[r + 1])),
                    Blocks = own.Count == 0 ? [] : Paragraphs(own, boxes[c].X0, boxes[c].X1),
                });
            }
        }
        foreach (var s in under.Concat(fills)) _shapes.Remove(s);
        var table = new TableBlock { Kind = TableKind.Open, Box = new Box(xs[0], ys[0], xs[^1], ys[^1]), Xs = xs, Ys = ys, Cells = cells, BorderRgb = under.FirstOrDefault()?.Rgb ?? 0 };
        foreach (var column in cells.GroupBy(c => c.Column))
        {
            var own = column.SelectMany(c => c.Blocks).OfType<ParagraphBlock>().ToList();
            if (own.Count == 0) continue;
            var align = own.Count == 1 ? TextAlign.Left : Common(own, TextAlign.Left);
            foreach (var p in own.Where(p => p.Align != TextAlign.Justify)) p.Align = align;
        }
        return table;
    }

    // ---------------------------------------------------------------- Figuras

    /// <summary>Junta imágenes y dibujos vecinos en figuras, y decide cuáles van detrás del texto.</summary>
    private List<FigureBlock> ReadFigures(List<Grid> tables)
    {
        var figures = new List<FigureBlock>();
        // Un sello o una firma va encima del texto y no lo mueve.
        foreach (var s in _shapes.Where(s => s.Kind == ContentShapeKind.Overlay)) figures.Add(new FigureBlock { Box = BoxOf(s).Cut(_paper), Place = FigurePlace.Floating, Overlay = true });
        _shapes.RemoveAll(s => s.Kind == ContentShapeKind.Overlay);
        // Lo que se repite detrás de todo, sin color, no es una figura.
        _shapes.RemoveAll(s => s.Kind == ContentShapeKind.Fill && s.Rgb == 0xFFFFFF);
        // Un fondo con texto encima puede ser de una tabla: se decide después de leerla.
        bool Background(ContentShape s) => s.Kind == ContentShapeKind.Fill && BoxOf(s) is var b && b.Area < 0.5f * _paper.Area &&
            (tables.Exists(t => t.Box.Grow(2).Has(b.CenterX, b.CenterY)) || _words.Exists(w => !w.Used && b.Has(w.Box.CenterX, w.Box.CenterY)));
        var parts = _shapes.Where(s => s.Kind != ContentShapeKind.Rule && !Background(s)).Select(s => (Shape: s, Box: BoxOf(s))).ToList();
        var groups = new List<(Box Box, List<ContentShape> Shapes)>();
        foreach (var (shape, box) in parts.OrderByDescending(p => p.Box.Area))
        {
            var (now, own) = (box, new List<ContentShape> { shape });
            for (int i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                if (!Together(g.Box, g.Shapes, now, own)) continue;
                (now, own) = (g.Box.Join(now), [.. g.Shapes, .. own]);
                groups.RemoveAt(i);
                i = -1; // creció: puede alcanzar a otras que ya se miraron
            }
            groups.Add((now, own));
        }
        // Las líneas sueltas que tocan un dibujo son parte de él: las flechas entre dos cajas, los ejes de un gráfico.
        foreach (var rule in _shapes.Where(s => s.Kind == ContentShapeKind.Rule).ToList())
        {
            int at = groups.FindIndex(g => g.Shapes.Exists(s => s.Kind == ContentShapeKind.Drawing) && g.Box.Grow(4).Touches(BoxOf(rule)));
            if (at < 0) continue;
            groups[at] = (groups[at].Box.Join(BoxOf(rule)), groups[at].Shapes);
            _shapes.Remove(rule);
        }

        foreach (var (raw, shapes) in groups)
        {
            var box = raw.Cut(_paper);
            // Un punto o una raya suelta es un adorno; un relleno sin nada que lo acompañe, también, salvo que sea grande.
            if (Math.Max(box.Width, box.Height) < 6 || Math.Min(box.Width, box.Height) < 1.5f) continue;
            foreach (var s in shapes) _shapes.Remove(s);
            var inside = _words.Where(w => !w.Used && box.Has(w.Box.CenterX, w.Box.CenterY)).ToList();
            bool behind = box.Area >= 0.5f * _paper.Area || inside.Count > 40 || (inside.Count > 8 && shapes.Exists(s => s.Kind == ContentShapeKind.Image)) ||
                          (inside.Count > 0 && inside.Average(w => w.Size) > 0.12f * box.Height && inside.Count > 3);
            var figure = new FigureBlock { Box = box, Place = behind ? FigurePlace.Behind : FigurePlace.Inline, Dpi = shapes.Max(s => s.Dpi) };
            if (!behind && inside.Count > 0)
            {
                // Los rótulos de un dibujo se quedan en él: sueltos no dirían nada, y puestos en los dos lados estarían repetidos.
                figure.WithText = true;
                figure.Labels = string.Join(" ", inside.OrderBy(w => w.Baseline).ThenBy(w => w.Box.X0).Select(w => w.Source.Text));
                foreach (var w in inside) w.Used = true;
            }
            figures.Add(figure);
        }
        // Una figura que cubre la página ya incluye a las que tiene encima.
        if (figures.Find(f => f.Box.Area >= 0.5f * _paper.Area) is { } ground)
        {
            figures.RemoveAll(f => f != ground && f.Place != FigurePlace.Floating && f.Box.Cut(ground.Box).Area >= 0.8f * f.Box.Area && !f.WithText);
        }
        return figures;

        static bool Together(Box a, List<ContentShape> inA, Box b, List<ContentShape> inB)
        {
            bool drawing = inA.Exists(s => s.Kind == ContentShapeKind.Drawing) && inB.Exists(s => s.Kind == ContentShapeKind.Drawing);
            if (drawing) return a.Grow(6).Touches(b);
            if (!a.Grow(1).Touches(b)) return false;
            float shared = a.Cut(b).Area, least = Math.Min(a.Area, b.Area);
            if (shared >= 0.25f * least) return true;
            // Una imagen cortada en franjas: comparten un lado entero.
            float side = Math.Max(Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0), 0), up = Math.Max(Math.Min(a.Y1, b.Y1) - Math.Max(a.Y0, b.Y0), 0);
            return side >= 0.9f * Math.Max(a.Width, b.Width) || up >= 0.9f * Math.Max(a.Height, b.Height);
        }
    }

    /// <summary>Las líneas horizontales que quedaron, si son largas: separan partes del texto.</summary>
    private List<RuleBlock> LooseRules()
    {
        var result = new List<RuleBlock>();
        foreach (var s in _shapes.Where(s => s.Kind == ContentShapeKind.Rule && s.X1 - s.X0 >= 40 && s.Y1 - s.Y0 <= 3).OrderBy(s => s.Y0))
        {
            var box = BoxOf(s);
            if (result.Exists(r => Math.Abs(r.Box.Y0 - box.Y0) < 2 && r.Box.X0 < box.X1 && box.X0 < r.Box.X1)) continue;
            result.Add(new RuleBlock { Box = box, Rgb = s.Rgb });
        }
        return result.Count > 200 ? [] : result;
    }
}
