using System.Text;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Conversion;

public sealed partial class PageReader
{
    /// <summary>Une las líneas de una columna en párrafos, con su alineación, sus sangrías y su marca de lista.</summary>
    private static List<PageBlock> Paragraphs(List<Line> lines, float left, float right)
    {
        var result = new List<PageBlock>();
        lines = [.. lines.OrderBy(l => l.Baseline).ThenBy(l => l.X0)];
        // La distancia habitual entre líneas de cada tamaño: más que eso abre un párrafo.
        var usual = lines.Zip(lines.Skip(1)).Where(p => Same(p.First.Size, p.Second.Size) && p.Second.Baseline - p.First.Baseline is > 1 and var d && d < 2.6f * p.First.Size)
            .GroupBy(p => MathF.Round(p.First.Size)).ToDictionary(g => g.Key, g => Usual(g.Select(p => p.Second.Baseline - p.First.Baseline)));

        for (int i = 0; i < lines.Count;)
        {
            // Un tramo: líneas seguidas de igual letra y a la misma distancia.
            int j = i + 1;
            while (j < lines.Count && (Follows(lines[j - 1], lines[j], j - i > 1 ? lines[j - 1].Baseline - lines[j - 2].Baseline : 0) || (j == i + 1 && Spaced(i)))) j++;
            Split(lines[i..j]);
            i = j;
        }
        return result;

        // Un párrafo con interlineado amplio: tres líneas a la misma distancia, y la primera llega hasta el borde.
        bool Spaced(int i)
        {
            if (i + 2 >= lines.Count) return false;
            var (a, b, c) = (lines[i], lines[i + 1], lines[i + 2]);
            float d = b.Baseline - a.Baseline;
            return d <= 2.6f * a.Size && Math.Abs(c.Baseline - b.Baseline - d) <= 0.05f * d && right - a.X1 <= b.Words[0].Box.Width + 0.6f * a.Size && right - b.X1 <= c.Words[0].Box.Width + 0.6f * a.Size &&
                   Follows(a, b, d) && Follows(b, c, d);
        }

        bool Follows(Line a, Line b, float pitch)
        {
            float d = b.Baseline - a.Baseline;
            if (!Same(a.Size, b.Size) || b.Mark is not null || d <= 0.5f * a.Size || d > 2.6f * a.Size || a.Tabs.Count > 0 || b.Tabs.Count > 0) return false;
            if (a.Style.Bold != b.Style.Bold && Uniform(a) && Uniform(b)) return false; // un título y su texto
            if (a.Style.Rgb != b.Style.Rgb && Uniform(a) && Uniform(b) && a.Words.TrueForAll(w => w.Link is null) && b.Words.TrueForAll(w => w.Link is null)) return false;
            if (pitch > 0) return Math.Abs(d - pitch) <= 0.12f * pitch;
            return d <= 1.18f * usual.GetValueOrDefault(MathF.Round(a.Size), 1.5f * a.Size);
        }

        void Split(List<Line> run)
        {
            float l = run.Min(x => x.X0), r = run.Max(x => x.X1), size = run[0].Size;
            // La sangría de la primera línea no cuenta para saber dónde empieza el resto.
            if (run.Count > 1) l = run[0].Mark is not null ? run.Skip(1).Min(x => x.X0) : run.Min(x => x.X0);
            if (run.Count > 1 && run[0].Mark is null)
            {
                var centers = run.Select(x => (x.X0 + x.X1) / 2).ToList();
                bool centered = centers.Max() - centers.Min() <= 0.35f * size && run.Max(x => x.X0) - run.Min(x => x.X0) > 0.6f * size;
                bool ragged = run.Max(x => x.X1) - run.Min(x => x.X1) <= 0.25f * size && run.Max(x => x.X0) - run.Min(x => x.X0) > 1.2f * size && !run.Skip(1).All(x => Math.Abs(x.X0 - run[1].X0) < 1);
                if (centered || ragged)
                {
                    result.Add(Make(run, centered ? TextAlign.Center : TextAlign.Right, l, r));
                    return;
                }
            }
            // Pocas líneas y todas cortas: nada las obligó a pasar a la siguiente, así que cada una es un renglón aparte (una dirección, unos datos).
            bool separate = run.Count <= 3 && run[0].Mark is null && r < left + 0.6f * (right - left);
            int from = 0;
            for (int k = 1; k <= run.Count; k++)
            {
                if (k < run.Count)
                {
                    var (a, b) = (run[k - 1], run[k]);
                    float first = b.Words[0].Box.Width + 0.35f * size;
                    bool endsShort = r - a.X1 > first + 0.6f * size; // la palabra siguiente habría cabido: el párrafo terminó
                    bool indented = b.X0 - l > 0.8f * size && a.X0 - l < 0.8f * size && k - from >= 1 && !(run[from].Mark is not null);
                    if (!endsShort && !indented && !(separate && !char.IsLower(b.Words[0].Source.Text[0]))) continue;
                }
                var part = run[from..k];
                result.Add(Make(part, null, l, r));
                from = k;
            }
        }

        ParagraphBlock Make(List<Line> part, TextAlign? known, float l, float r)
        {
            var first = part[0];
            float size = first.Size, rest = part.Count > 1 ? part.Skip(1).Min(x => x.X0) : first.X0;
            var align = known ?? TextAlign.Left;
            if (known is null && first.Mark is null && part.Count == 1 && first.Tabs.Count == 0)
            {
                float room = right - left, before = first.X0 - left, after = right - first.X1;
                if (before > 0.04f * room && after > 0.04f * room && Math.Abs(before - after) <= Math.Max(2.5f, 0.02f * room)) align = TextAlign.Center;
                else if (before > 0.3f * room && after < 0.02f * room) align = TextAlign.Right;
            }
            else if (known is null && part.Count > 1)
            {
                // Justificado: todas menos la última llegan al mismo borde, aunque sus espacios sean distintos.
                var full = part.SkipLast(1).ToList();
                float edge = full.Max(x => x.X1);
                int reach = full.Count(x => edge - x.X1 <= 0.12f * size);
                if (full.Count >= 2 && reach >= 0.85 * full.Count && full.Count + 1 >= 3) align = TextAlign.Justify;
                else if (full.Count == 1 && r - edge <= 0.12f * size && Uneven(full[0], part[^1])) align = TextAlign.Justify;
            }
            var words = first.Mark is null ? part.SelectMany(x => x.Words).ToList() : [.. first.Words.Skip(1), .. part.Skip(1).SelectMany(x => x.Words)];
            var starts = new List<int>();
            var tabs = new List<int>();
            foreach (var x in part)
            {
                int offset = starts.Count == 0 ? 0 : starts[^1];
                if (starts.Count == 0) starts.Add(0);
                else starts.Add(offset + part[starts.Count - 1].Words.Count);
                foreach (int t in x.Tabs) tabs.Add(starts[^1] + t - (first.Mark is not null ? 1 : 0));
            }
            if (words.Count == 0) words = [.. first.Words]; // una marca sola es texto
            float textX = first.Mark is not null && first.Words.Count > 1 ? first.Words[1].Box.X0 : first.X0;
            float pitch = part.Count > 1 ? (part[^1].Baseline - first.Baseline) / (part.Count - 1) : usual.GetValueOrDefault(MathF.Round(size), 1.2f * size);
            var runs = Runs(words, tabs, part.Count > 1 ? [.. part.Skip(1).Select(x => x.Words[0])] : null, out int[] lineStarts);
            return new ParagraphBlock
            {
                Box = Box.Of(part.Select(x => x.Box)), Runs = runs, Size = size, Pitch = Math.Clamp(pitch, 0.8f * size, 4 * size), FirstBaseline = first.Baseline, LastBaseline = part[^1].Baseline,
                Lines = part.Count, Align = align, FirstX = first.X0, LeftX = first.Mark is not null ? (part.Count > 1 ? rest : textX) : part.Count > 1 ? rest : first.X0,
                RightX = part.Max(x => x.X1), Mark = first.Words.Count > 1 ? first.Mark : null, LineStarts = lineStarts,
                Tabs = [.. part.SelectMany(x => x.Tabs.Select(t => x.Words[t].Box.X0))],
            };
        }
    }

    private static bool Same(float a, float b) => Math.Abs(a - b) <= 0.08f * Math.Max(a, b);

    private static bool Uniform(Line l) => l.Words.TrueForAll(w => w.Style.Bold == l.Style.Bold && w.Style.Rgb == l.Style.Rgb);

    /// <summary>Los espacios de una línea son claramente más anchos que los de la última: la estiraron para llegar al borde.</summary>
    private static bool Uneven(Line stretched, Line last)
    {
        static float Gap(Line l) => Median(l.Words.Zip(l.Words.Skip(1)).Where(p => !p.Second.Source.Joined).Select(p => p.Second.Box.X0 - p.First.Box.X1));
        float a = Gap(stretched), b = Gap(last);
        return a > 0 && b > 0 && a > 1.12f * b;
    }

    /// <summary>El valor que más se repite, con una tolerancia de medio punto; así un salto entre párrafos no lo mueve.</summary>
    private static float Usual(IEnumerable<float> values)
    {
        var groups = values.GroupBy(v => MathF.Round(v * 2)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToList();
        return groups.Count == 0 ? 0 : Median(groups[0]);
    }

    private static List<TextRun> Runs(List<Word> words, List<int> tabs) => Runs(words, tabs, null, out _);

    /// <summary>
    /// El texto con sus estilos. Las líneas se unen con un espacio, salvo una palabra cortada con guion: ahí se quita el guion si lo que sigue empieza en
    /// minúscula. <paramref name="lineStarts"/>: dónde empieza cada línea dentro del texto.
    /// </summary>
    private static List<TextRun> Runs(List<Word> words, List<int> tabs, HashSet<Word>? newLines, out int[] lineStarts)
    {
        var runs = new List<TextRun>();
        var text = new StringBuilder();
        var starts = new List<int> { 0 };
        int total = 0;
        TextRun? current = null;
        void Flush()
        {
            if (current is not null && text.Length > 0) runs.Add(current with { Text = text.ToString() });
            text.Clear();
        }
        for (int i = 0; i < words.Count; i++)
        {
            var w = words[i];
            string value = w.Source.Text;
            bool newLine = i > 0 && newLines is not null && newLines.Contains(w);
            var look = new TextRun("", w.Style, w.Size, w.Underline, w.Strike, w.Back, w.Raise, w.Link);
            if (i > 0)
            {
                string between = tabs.Contains(i) ? "\t" : w.Source.Joined && !newLine ? "" : " ";
                if (newLine && text.Length > 1 && text[^1] == '-' && char.IsLetter(text[^2]) && char.IsLower(value[0]))
                {
                    text.Length--;
                    total--;
                    between = "";
                }
                if (between.Length > 0)
                {
                    // El espacio va con el estilo de ambos lados: un subrayado no se corta entre palabras, ni se alarga al terminar.
                    if (current is not null && current != look && (current.Underline || current.Strike || current.Back >= 0 || current.Link is not null) && !(look.Underline == current.Underline && look.Link == current.Link && look.Back == current.Back))
                    {
                        Flush();
                        current = current with { Underline = false, Strike = false, Back = -1, Link = null };
                    }
                    text.Append(between);
                    total += between.Length;
                }
            }
            if (newLine) starts.Add(total);
            if (current is null || !Alike(current, look))
            {
                Flush();
                current = look;
            }
            text.Append(value);
            total += value.Length;
        }
        Flush();
        lineStarts = [.. starts];
        return runs;

        static bool Alike(TextRun a, TextRun b) => a.Style == b.Style && Math.Abs(a.Size - b.Size) < 0.3f && a.Underline == b.Underline && a.Strike == b.Strike && a.Back == b.Back && a.Raise == b.Raise && a.Link == b.Link;
    }
}
