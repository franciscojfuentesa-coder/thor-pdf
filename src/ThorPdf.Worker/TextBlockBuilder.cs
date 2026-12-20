using System.Text;

namespace ThorPdf.Worker;

/// <summary>
/// Agrupa los trozos de texto de una página (objetos de texto de PDFium) en líneas y las líneas en párrafos, y reparte
/// un texto nuevo en líneas de un ancho dado. Un PDF no guarda párrafos: se deducen por la posición, el tamaño de letra
/// y el interlineado. Sin dependencias de PDFium, para poder probarlo aparte.
/// </summary>
internal static class TextBlockBuilder
{
    /// <summary>Un objeto de texto: coordenadas de página (puntos, origen abajo a la izquierda).</summary>
    internal sealed record Piece(int Index, string Text, double X0, double X1, double Bottom, double Top, double Baseline,
        double Size, string FontKey);

    internal sealed class Line
    {
        public List<Piece> Pieces { get; } = [];
        public double Baseline;
        public double Size;
        public double X0 => Pieces.Min(p => p.X0);
        public double X1 => Pieces.Max(p => p.X1);
        public double Width => X1 - X0;

        public string Text
        {
            get
            {
                var sb = new StringBuilder();
                Piece? prev = null;
                foreach (var p in Pieces.OrderBy(p => p.X0))
                {
                    if (prev is not null && sb.Length > 0 && !char.IsWhiteSpace(sb[^1]) && p.Text.Length > 0 && !char.IsWhiteSpace(p.Text[0]) &&
                        p.X0 - prev.X1 > 0.15 * Math.Max(p.Size, prev.Size))
                    {
                        sb.Append(' ');
                    }
                    sb.Append(p.Text);
                    prev = p;
                }
                return Collapse(sb.ToString());
            }
        }
    }

    internal sealed class Block
    {
        public List<Line> Lines { get; } = [];
        public double Left => Lines.Min(l => l.X0);
        public double Right => Lines.Max(l => l.X1);
        public double Top => Lines.SelectMany(l => l.Pieces).Max(p => p.Top);
        public double Bottom => Lines.SelectMany(l => l.Pieces).Min(p => p.Bottom);
        public double FirstBaseline => Lines[0].Baseline;
        public double FirstX0 => Lines[0].X0;
        public double MaxWidth => Lines.Max(l => l.Width);

        /// <summary>Distancia entre líneas; con una sola línea, 1,2 veces la letra.</summary>
        public double LineGap => Lines.Count < 2 ? Size * 1.2 : (Lines[0].Baseline - Lines[^1].Baseline) / (Lines.Count - 1);

        /// <summary>Tamaño y fuente predominantes (por cantidad de letras).</summary>
        public double Size => Lines.SelectMany(l => l.Pieces).GroupBy(p => Math.Round(p.Size, 1))
            .OrderByDescending(g => g.Sum(p => p.Text.Length)).First().Key;

        public string FontKey => Lines.SelectMany(l => l.Pieces).GroupBy(p => p.FontKey)
            .OrderByDescending(g => g.Sum(p => p.Text.Length)).First().Key;

        public bool Mixed => Lines.SelectMany(l => l.Pieces).Where(p => p.Text.Trim().Length > 0).Select(p => p.FontKey).Distinct().Count() > 1;

        public IEnumerable<Piece> Pieces => Lines.SelectMany(l => l.Pieces);

        /// <summary>El texto del párrafo en una sola cadena (las palabras cortadas con guion al final de línea se unen).</summary>
        public string Text
        {
            get
            {
                var sb = new StringBuilder();
                foreach (var line in Lines)
                {
                    string t = line.Text;
                    if (t.Length == 0) continue;
                    if (sb.Length > 0)
                    {
                        if (sb[^1] == '-' && char.IsLower(t[0]) && sb.Length > 1 && char.IsLetter(sb[^2])) sb.Length--;
                        else sb.Append(' ');
                    }
                    sb.Append(t);
                }
                return Collapse(sb.ToString());
            }
        }
    }

    private static string Collapse(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            char ch = char.IsWhiteSpace(c) ? ' ' : c;
            if (ch == ' ' && (sb.Length == 0 || sb[^1] == ' ')) continue;
            sb.Append(ch);
        }
        return sb.ToString().TrimEnd();
    }

    public static List<Block> Build(IReadOnlyList<Piece> pieces)
    {
        // 1. Líneas: misma línea base, tamaño parecido y seguidas (no en otra columna).
        var lines = new List<Line>();
        foreach (var p in pieces.Where(p => p.Text.Trim().Length > 0).OrderByDescending(p => p.Baseline).ThenBy(p => p.X0))
        {
            Line? target = null;
            for (int i = lines.Count - 1; i >= 0 && i >= lines.Count - 8; i--)
            {
                var l = lines[i];
                double size = Math.Max(l.Size, p.Size);
                if (Math.Abs(l.Baseline - p.Baseline) > 0.3 * size) continue;
                if (Math.Max(l.Size, p.Size) > 1.35 * Math.Min(l.Size, p.Size)) continue;
                if (p.X0 - l.X1 > 2.5 * size || p.X0 < l.X0 - size) continue;
                target = l;
                break;
            }
            if (target is null)
            {
                target = new Line { Baseline = p.Baseline, Size = p.Size };
                lines.Add(target);
            }
            target.Pieces.Add(p);
            target.Size = target.Pieces.Max(x => x.Size);
        }

        // 2. Párrafos: líneas una bajo otra, alineadas a la izquierda, con el mismo tamaño e interlineado.
        var blocks = new List<Block>();
        foreach (var line in lines.OrderByDescending(l => l.Baseline).ThenBy(l => l.X0))
        {
            Block? best = null;
            double bestOverlap = 0;
            foreach (var b in blocks)
            {
                var last = b.Lines[^1];
                double size = Math.Max(last.Size, line.Size);
                if (Math.Max(last.Size, line.Size) > 1.15 * Math.Min(last.Size, line.Size)) continue;
                double gap = last.Baseline - line.Baseline;
                if (gap < 0.8 * size || gap > 1.9 * size) continue;
                if (b.Lines.Count >= 2 && Math.Abs(gap - b.LineGap) > 0.25 * b.LineGap) continue;
                bool aligned = Math.Abs(line.X0 - b.Left) <= Math.Max(2, 0.5 * size) ||
                               (b.Lines.Count == 1 && line.X0 < b.FirstX0 && b.FirstX0 - line.X0 <= 4 * size); // sangría de primera línea
                if (!aligned) continue;
                double overlap = Math.Min(line.X1, b.Right) - Math.Max(line.X0, b.Left);
                if (overlap < 0.5 * Math.Min(line.Width, b.MaxWidth)) continue;
                // Una línea corta que termina en punto cierra el párrafo.
                string lastText = last.Text;
                if (b.Lines.Count >= 1 && last.Width < 0.7 * b.MaxWidth && lastText.Length > 0 && ".:!?".Contains(lastText[^1])) continue;
                if (overlap > bestOverlap)
                {
                    best = b;
                    bestOverlap = overlap;
                }
            }
            if (best is null)
            {
                best = new Block();
                blocks.Add(best);
            }
            best.Lines.Add(line);
        }
        // Orden de lectura: de arriba abajo, de izquierda a derecha.
        return blocks.OrderByDescending(b => Math.Round(b.FirstBaseline)).ThenBy(b => b.Left).ToList();
    }

    /// <summary>
    /// Reparte el texto en líneas que caben en <paramref name="width"/> (la primera con la sangría indicada). Un salto de
    /// línea del usuario empieza una línea nueva; una palabra más larga que el ancho se corta por letras.
    /// </summary>
    public static List<string> Wrap(string text, double width, double firstIndent, Func<string, double> measure) =>
        [.. WrapWithBreaks(text, width, firstIndent, measure).Select(l => l.Text)];

    /// <summary>
    /// Como <see cref="Wrap"/>, pero marca las líneas que empiezan un párrafo nuevo (después de un Enter): ahí se deja el
    /// espacio entre párrafos de la página, no solo el interlineado.
    /// </summary>
    public static List<(string Text, bool NewParagraph)> WrapWithBreaks(string text, double width, double firstIndent, Func<string, double> measure)
    {
        var result = new List<(string Text, bool NewParagraph)>();
        bool startOfParagraph = false;
        void Add(string line)
        {
            result.Add((line, startOfParagraph && result.Count > 0));
            startOfParagraph = false;
        }
        foreach (string paragraph in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var words = paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
            {
                startOfParagraph = true; // una línea vacía solo separa párrafos
                continue;
            }
            string current = "";
            foreach (string word in words)
            {
                double available = result.Count == 0 ? width - firstIndent : width;
                string candidate = current.Length == 0 ? word : current + " " + word;
                if (measure(candidate) <= available)
                {
                    current = candidate;
                    continue;
                }
                if (current.Length > 0)
                {
                    Add(current);
                    current = "";
                    available = width;
                }
                // La palabra sola no cabe: se corta por letras.
                string rest = word;
                while (measure(rest) > available && rest.Length > 1)
                {
                    int cut = rest.Length - 1;
                    while (cut > 1 && measure(rest[..cut]) > available) cut--;
                    Add(rest[..cut]);
                    rest = rest[cut..];
                    available = width;
                }
                current = rest;
            }
            Add(current);
            startOfParagraph = true;
        }
        return result;
    }
}
