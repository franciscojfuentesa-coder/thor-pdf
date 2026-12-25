using System.Globalization;
using System.Text;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Conversion;

/// <summary>Un documento entero, listo para escribirlo en otro formato.</summary>
public sealed class DocumentModel
{
    public required List<PageModel> Pages { get; init; }

    /// <summary>El tamaño de letra más usado.</summary>
    public required float BodySize { get; init; }

    /// <summary>Cuánto hay que sumar al número físico de la página para tener el que lleva escrito. Null: no lleva.</summary>
    public int? NumberOffset { get; init; }
}

/// <summary>
/// Lo que solo se sabe mirando todas las páginas: qué se repite arriba y abajo (encabezados, pies y numeración), cuál es el tamaño de letra normal y, por eso,
/// cuáles son títulos.
/// </summary>
public static class DocumentReader
{
    public static DocumentModel Read(IReadOnlyList<PageContent> pages)
    {
        ArgumentNullException.ThrowIfNull(pages);
        var (headers, footers, offset) = Repeated(pages);
        var models = new List<PageModel>(pages.Count);
        for (int i = 0; i < pages.Count; i++)
        {
            var skip = headers[i].Concat(footers[i]).SelectMany(l => l.Words).ToHashSet();
            var model = PageReader.Read(pages[i], i, skip);
            model.Header.AddRange(headers[i].Select(l => Edge(pages[i], l, i, offset, pages.Count)));
            model.Footer.AddRange(footers[i].Select(l => Edge(pages[i], l, i, offset, pages.Count)));
            models.Add(model);
        }
        float body = BodySize(pages);
        Headings(models, body);
        return new DocumentModel { Pages = models, BodySize = body, NumberOffset = offset };
    }

    private static float BodySize(IReadOnlyList<PageContent> pages)
    {
        var letters = new Dictionary<float, int>();
        foreach (var w in pages.SelectMany(p => p.Words).Where(w => w.Angle == 0))
        {
            float size = MathF.Round(w.Size * 2) / 2;
            letters[size] = letters.GetValueOrDefault(size) + w.Text.Length;
        }
        return letters.Count == 0 ? 11 : letters.MaxBy(l => l.Value).Key;
    }

    // ---------------------------------------------------------------- Encabezados y pies

    private sealed record EdgeLine(int[] Words, float Y0, float Y1, float Baseline, string Key, string Text);

    /// <summary>Una línea del borde de la página es un encabezado (o un pie) si se repite, con los números cambiados, en muchas páginas y a la misma altura.</summary>
    private static (List<EdgeLine>[] Headers, List<EdgeLine>[] Footers, int? Offset) Repeated(IReadOnlyList<PageContent> pages)
    {
        var headers = new List<EdgeLine>[pages.Count];
        var footers = new List<EdgeLine>[pages.Count];
        for (int i = 0; i < pages.Count; i++) (headers[i], footers[i]) = ([], []);
        var texts = Enumerable.Range(0, pages.Count).Where(i => PageReader.KindOf(pages[i]) == PageKind.Text).ToList();
        if (texts.Count < 2) return (headers, footers, null);
        foreach (int i in texts)
        {
            var (top, bottom) = EdgeLines(pages[i]);
            headers[i] = top;
            footers[i] = bottom;
        }
        int needed = Math.Max(2, (int)Math.Ceiling(texts.Count * 0.3));
        foreach (var side in new[] { headers, footers })
        {
            var seen = side.SelectMany(l => l.Select(x => x.Key).Distinct()).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
            for (int i = 0; i < pages.Count; i++)
            {
                // Solo desde el borde hacia adentro: después de la primera línea que no se repite empieza el contenido.
                side[i] = [.. side[i].TakeWhile(l => seen[l.Key] >= needed)];
            }
        }

        // La numeración: el número que crece de a uno con las páginas.
        var votes = new Dictionary<int, int>();
        foreach (int i in texts)
        {
            foreach (int n in headers[i].Concat(footers[i]).SelectMany(l => Numbers(l.Text)).Distinct()) votes[n - (i + 1)] = votes.GetValueOrDefault(n - (i + 1)) + 1;
        }
        int? offset = votes.Count > 0 && votes.MaxBy(v => v.Value) is { Value: >= 2 } best && best.Value >= 0.6 * texts.Count(i => headers[i].Concat(footers[i]).Any(l => Numbers(l.Text).Any())) ? best.Key : null;
        return (headers, footers, offset);
    }

    private static IEnumerable<int> Numbers(string text) =>
        text.Split(' ', '/', '-', '|', '·').Where(w => w.Length is > 0 and < 5 && w.All(char.IsAsciiDigit)).Select(w => int.Parse(w, CultureInfo.InvariantCulture));

    private static (List<EdgeLine> Top, List<EdgeLine> Bottom) EdgeLines(PageContent page)
    {
        var lines = new List<List<int>>();
        foreach (int i in Enumerable.Range(0, page.Words.Length).Where(i => page.Words[i].Angle == 0).OrderBy(i => page.Words[i].Baseline))
        {
            if (lines.Count > 0 && page.Words[i].Baseline - page.Words[lines[^1][0]].Baseline <= 0.25f * page.Words[i].Size) lines[^1].Add(i);
            else lines.Add([i]);
        }
        foreach (var l in lines) l.Sort((a, b) => page.Words[a].X0.CompareTo(page.Words[b].X0));
        float body = page.Words.Length == 0 ? 0 : page.Words.GroupBy(w => MathF.Round(w.Size)).MaxBy(g => g.Sum(w => w.Text.Length))!.Key;
        List<EdgeLine> Take(IEnumerable<List<int>> from, Func<float, bool> near) => [.. from.Where((_, n) => n < 6).ToList() is var next ? next.TakeWhile((l, n) => near(page.Words[l[0]].Baseline) && !Row(next, n)).Take(4).Select(l =>
        {
            string text = string.Join(' ', l.Select(i => page.Words[i].Text));
            float at = page.Words[l[0]].Baseline;
            // «Capítulo 1», «Capítulo 2»… arriba de cada hoja son títulos, no un encabezado numerado: en letra grande solo se repite lo que es idéntico.
            string key = page.Words[l[0]].Size >= 1.3f * body ? text : string.Concat(text.Select(c => char.IsAsciiDigit(c) ? '#' : c)).Replace("##", "#", StringComparison.Ordinal).Replace("##", "#", StringComparison.Ordinal);
            return new EdgeLine([.. l], l.Min(i => page.Words[i].Y0), l.Max(i => page.Words[i].Y1), at, $"{key}@{MathF.Round(at / 6)}", text);
        }) : []];
        // Los títulos de una tabla que sigue en cada página se repiten como un encabezado, pero debajo vienen sus filas.
        bool Row(List<List<int>> next, int n) => n + 2 < next.Count && next.Skip(n).Take(3).All(l => Parts(l) >= 3);
        int Parts(List<int> l) => 1 + Enumerable.Range(1, l.Count - 1).Count(k => page.Words[l[k]].X0 - page.Words[l[k - 1]].X1 > 1.2f * page.Words[l[k]].Size);
        return (Take(lines, y => y < 0.13f * page.Height), Take(Enumerable.Reverse(lines), y => y > 0.88f * page.Height));
    }

    /// <summary>Una línea de encabezado o de pie como párrafo, con el número de página como campo.</summary>
    private static ParagraphBlock Edge(PageContent page, EdgeLine line, int index, int? offset, int total)
    {
        var words = line.Words.Select(i => page.Words[i]).ToList();
        var runs = new List<TextRun>();
        var tabs = new List<float>();
        bool numbered = false;
        for (int i = 0; i < words.Count; i++)
        {
            var w = words[i];
            var style = page.Styles[w.Style];
            string before = i == 0 || w.Joined ? "" : w.X0 - words[i - 1].X1 > 2.5f * w.Size ? "\t" : " ";
            if (before == "\t") tabs.Add(w.X0);
            var field = PageField.None;
            if (offset is { } o && !numbered && w.Text == (index + 1 + o).ToString(CultureInfo.InvariantCulture)) (field, numbered) = (PageField.Page, true);
            else if (numbered && offset is 0 && w.Text == total.ToString(CultureInfo.InvariantCulture)) field = PageField.Total;
            if (field == PageField.None && runs.Count > 0 && runs[^1].Field == PageField.None && runs[^1].Style == style) runs[^1] = runs[^1] with { Text = runs[^1].Text + before + w.Text };
            else
            {
                if (before.Length > 0) runs.Add(new TextRun(before, style, w.Size));
                runs.Add(new TextRun(w.Text, style, w.Size, Field: field));
            }
        }
        var box = new Box(words[0].X0, line.Y0, words[^1].X1, line.Y1);
        float size = words[0].Size;
        bool middle = Math.Abs(box.CenterX - page.Width / 2) < 4 && tabs.Count == 0;
        return new ParagraphBlock
        {
            Box = box, Runs = runs, Size = size, Pitch = 1.2f * size, FirstBaseline = line.Baseline, LastBaseline = line.Baseline, FirstX = box.X0, LeftX = box.X0, RightX = box.X1, Tabs = [.. tabs],
            Align = middle ? TextAlign.Center : tabs.Count == 0 && box.X0 > 0.6f * page.Width ? TextAlign.Right : TextAlign.Left,
        };
    }

    // ---------------------------------------------------------------- Títulos

    /// <summary>Un título es corto y se distingue del texto normal por su tamaño, o por su negrita y su numeración. Tres niveles, del más grande al más chico.</summary>
    private static void Headings(List<PageModel> pages, float body)
    {
        var found = new List<(ParagraphBlock Block, float Size)>();
        foreach (var page in pages.Where(p => p.Kind == PageKind.Text))
        {
            foreach (var p in Outside(page.Blocks))
            {
                if (p.Lines > 3 || p.Mark is { Kind: ListKind.Bullet }) continue;
                string text = p.Text.Trim();
                int letters = text.Count(char.IsLetter);
                if (text.Length > 160 || letters < 2) continue;
                bool bold = p.Runs.Where(r => !string.IsNullOrWhiteSpace(r.Text)).All(r => r.Style.Bold);
                bool larger = p.Size >= 1.15f * body && (bold || p.Size >= 1.3f * body || p.Runs[0].Style.Rgb != 0);
                bool marked = bold && p.Lines == 1 && text.Length <= 90 && text[^1] is not ('.' or ',' or ';') && (p.Size >= 1.04f * body || (p.Mark is not null || Numbered(text)));
                if (larger || marked) found.Add((p, MathF.Round(p.Size * 2) / 2));
            }
        }
        var sizes = found.Select(f => f.Size).Distinct().OrderDescending().ToList();
        // Con más de tres tamaños, los que están muy cerca son del mismo nivel.
        while (sizes.Count > 3)
        {
            int close = Enumerable.Range(0, sizes.Count - 1).MinBy(i => sizes[i] / sizes[i + 1]);
            sizes.RemoveAt(close + 1);
        }
        foreach (var (block, size) in found) block.Heading = Math.Max(1, sizes.FindLastIndex(s => s >= size) + 1);

        static bool Numbered(string text)
        {
            string first = text.Split(' ')[0];
            return first.Length >= 2 && char.IsAsciiDigit(first[0]) && first.All(c => char.IsAsciiDigit(c) || c == '.') && first.Contains('.', StringComparison.Ordinal) && text.Length > first.Length;
        }
        static IEnumerable<ParagraphBlock> Outside(IEnumerable<PageBlock> blocks) => blocks.SelectMany(b => b switch
        {
            ParagraphBlock p => [p],
            ColumnsBlock c => c.Columns.SelectMany(Outside),
            TableBlock { Kind: TableKind.Layout } t => t.Cells.SelectMany(x => Outside(x.Blocks)),
            _ => Enumerable.Empty<ParagraphBlock>(),
        });
    }

    /// <summary>El texto del documento en orden de lectura, sin formato.</summary>
    public static string PlainText(DocumentModel document, Func<int, string>? pageBreak = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var sb = new StringBuilder();
        foreach (var page in document.Pages)
        {
            if (pageBreak is not null) sb.Append(pageBreak(page.Index));
            Append(page.Blocks);
            foreach (var r in page.Rotated) sb.AppendLine(string.Concat(r.Runs.Select(x => x.Text))).AppendLine();
        }
        return sb.ToString();

        void Append(IEnumerable<PageBlock> blocks)
        {
            foreach (var b in blocks)
            {
                switch (b)
                {
                    case ParagraphBlock p:
                        sb.Append(p.Mark is { } mark ? mark.Text + " " : "").AppendLine(p.Text).AppendLine();
                        break;
                    case ColumnsBlock c:
                        foreach (var column in c.Columns) Append(column);
                        break;
                    case TableBlock { IsData: true } t:
                        for (int r = 0; r < t.Rows; r++)
                        {
                            var cells = new string[t.Columns];
                            foreach (var cell in t.Cells.Where(x => x.Row == r)) cells[cell.Column] = cell.Text.ReplaceLineEndings(" ");
                            sb.AppendLine(string.Join('\t', cells.Select(x => x ?? "")).TrimEnd('\t'));
                        }
                        sb.AppendLine();
                        break;
                    case TableBlock t:
                        foreach (var cell in t.Cells) Append(cell.Blocks);
                        break;
                    case FigureBlock { Labels.Length: > 0 } f:
                        sb.AppendLine(f.Labels).AppendLine();
                        break;
                }
            }
        }
    }
}
