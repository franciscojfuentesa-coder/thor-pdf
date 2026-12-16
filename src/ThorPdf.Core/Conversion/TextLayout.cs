using System.Globalization;
using System.Text;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Conversion;

/// <summary>Una línea de texto: segmentos separados por espacios grandes (columnas), de izquierda a derecha.</summary>
public sealed record TextLine(float Top, float Bottom, float FontSize, IReadOnlyList<TextSegment> Segments)
{
    public float Left => Segments[0].X0;
    public string Text => string.Join(" ", Segments.Select(s => s.Text));
}

/// <summary>Palabras contiguas de una línea, en puntos.</summary>
public sealed record TextSegment(string Text, float X0, float X1);

/// <summary>Párrafo para Word: texto y tamaño de letra.</summary>
public sealed record TextParagraph(string Text, float FontSize);

/// <summary>Bloque para Word: un párrafo o una tabla (filas de líneas seguidas con varias columnas).</summary>
public sealed record TextBlock(TextParagraph? Paragraph, List<string[]>? Table, float FontSize);

/// <summary>
/// Reconstruye líneas, columnas y párrafos a partir de las palabras con posición que entrega el motor. Todo es
/// geometría: no se interpreta el contenido. La fidelidad es buena en tablas con columnas separadas por espacio y en
/// texto corrido; las tablas con celdas combinadas o varias tablas distintas en una misma página se aproximan.
/// </summary>
public static class TextLayout
{
    /// <summary>Agrupa las palabras en líneas (por solapamiento vertical) y cada línea en segmentos.</summary>
    public static List<TextLine> Lines(PageLayout page)
    {
        float W = page.WidthPt, H = page.HeightPt;
        var words = page.Words
            .Where(w => !string.IsNullOrWhiteSpace(w.Text))
            .Select(w => (w.Text, X0: w.X0 * W, Y0: w.Y0 * H, X1: w.X1 * W, Y1: w.Y1 * H,
                          Size: w.FontSize > 0 ? w.FontSize : Math.Max(1f, (w.Y1 - w.Y0) * H)))
            .OrderBy(w => (w.Y0 + w.Y1) / 2)
            .ToList();

        var groups = new List<List<(string Text, float X0, float Y0, float X1, float Y1, float Size)>>();
        foreach (var w in words)
        {
            float center = (w.Y0 + w.Y1) / 2;
            float height = Math.Max(w.Y1 - w.Y0, 0.5f);
            var last = groups.Count > 0 ? groups[^1] : null;
            if (last is not null)
            {
                float top = last.Min(x => x.Y0), bottom = last.Max(x => x.Y1);
                float lineCenter = (top + bottom) / 2, lineHeight = Math.Max(bottom - top, 0.5f);
                if (Math.Abs(center - lineCenter) <= 0.5f * Math.Min(height, lineHeight) + 0.5f)
                {
                    last.Add(w);
                    continue;
                }
            }
            groups.Add([w]);
        }

        var lines = new List<TextLine>(groups.Count);
        foreach (var g in groups)
        {
            g.Sort((a, b) => a.X0.CompareTo(b.X0));
            float size = Median(g.Select(x => x.Size));
            float gapLimit = Math.Max(size * 1.0f, 2f); // más de ~2 espacios: otra columna
            var segments = new List<TextSegment>();
            var sb = new StringBuilder();
            float s0 = g[0].X0, s1 = g[0].X1;
            sb.Append(g[0].Text);
            for (int i = 1; i < g.Count; i++)
            {
                var w = g[i];
                if (w.X0 - s1 > gapLimit)
                {
                    segments.Add(new TextSegment(sb.ToString(), s0, s1));
                    sb.Clear();
                    s0 = w.X0;
                }
                else
                {
                    sb.Append(' ');
                }
                sb.Append(w.Text);
                s1 = Math.Max(s1, w.X1);
            }
            segments.Add(new TextSegment(sb.ToString(), s0, s1));
            lines.Add(new TextLine(g.Min(x => x.Y0), g.Max(x => x.Y1), size, segments));
        }
        return lines;
    }

    /// <summary>
    /// Tabla de la página: una fila por línea y columnas en los huecos verticales que comparten las líneas con varios
    /// segmentos. Se intercala una fila vacía donde hay mucho espacio vertical, como en el original.
    /// </summary>
    public static List<string[]> Grid(PageLayout page, int maxColumns = 60)
    {
        var lines = Lines(page);
        var rows = new List<string[]>();
        if (lines.Count == 0) return rows;

        float[] cuts = ColumnCuts(lines, maxColumns);
        int columns = cuts.Length + 1;
        TextLine? previous = null;
        foreach (var line in lines)
        {
            if (previous is not null)
            {
                float gap = line.Top - previous.Bottom;
                if (gap > 1.6f * Math.Max(previous.FontSize, line.FontSize)) rows.Add(new string[columns]);
            }
            var row = new string[columns];
            foreach (var seg in line.Segments)
            {
                int col = 0;
                while (col < cuts.Length && seg.X0 + 0.5f > cuts[col]) col++;
                row[col] = row[col] is null ? seg.Text : row[col] + " " + seg.Text;
            }
            rows.Add(row);
            previous = line;
        }

        // Columnas que quedaron vacías en todas las filas se quitan.
        var used = Enumerable.Range(0, columns).Where(c => rows.Any(r => r[c] is not null)).ToArray();
        if (used.Length < columns)
        {
            for (int i = 0; i < rows.Count; i++) rows[i] = [.. used.Select(c => rows[i][c])];
        }
        return rows;
    }

    /// <summary>Posiciones x (puntos) donde empieza una columna nueva.</summary>
    internal static float[] ColumnCuts(List<TextLine> lines, int maxColumns)
    {
        var multi = lines.Where(l => l.Segments.Count >= 2).ToList();
        if (multi.Count < 2) return [];

        float min = multi.Min(l => l.Segments[0].X0), max = multi.Max(l => l.Segments[^1].X1);
        int buckets = (int)Math.Ceiling(max - min) + 1;
        if (buckets <= 2 || buckets > 40_000) return [];
        var cover = new int[buckets];
        foreach (var seg in multi.SelectMany(l => l.Segments))
        {
            int a = Math.Clamp((int)(seg.X0 - min), 0, buckets - 1), b = Math.Clamp((int)Math.Ceiling(seg.X1 - min), 0, buckets - 1);
            for (int i = a; i <= b; i++) cover[i]++;
        }

        // Un hueco admite unos pocos segmentos que lo cruzan (títulos que abarcan dos columnas).
        int tolerance = multi.Count / 10;
        float minGap = Math.Max(0.5f * Median(multi.Select(l => l.FontSize)), 2f);
        var gaps = new List<(float Center, float Width)>();
        int start = -1;
        for (int i = 0; i < buckets; i++)
        {
            bool empty = cover[i] <= tolerance;
            if (empty && start < 0) start = i;
            if ((!empty || i == buckets - 1) && start >= 0)
            {
                int end = empty ? i : i - 1;
                if (start > 0 && end < buckets - 1 && end - start + 1 >= minGap)
                {
                    gaps.Add((min + (start + end + 1) / 2f, end - start + 1));
                }
                start = -1;
            }
        }
        if (gaps.Count >= maxColumns)
        {
            gaps = [.. gaps.OrderByDescending(g => g.Width).Take(maxColumns - 1)];
        }
        return [.. gaps.Select(g => g.Center).OrderBy(c => c)];
    }

    /// <summary>
    /// Bloques para Word: las líneas seguidas, de igual tamaño y con poco espacio entre ellas se unen en un párrafo.
    /// Dos o más líneas seguidas con varias columnas forman una tabla.
    /// </summary>
    public static List<TextBlock> Blocks(PageLayout page)
    {
        var lines = Lines(page);
        var result = new List<TextBlock>();
        var current = new StringBuilder();
        float currentSize = 0;
        TextLine? previous = null;
        var tableLines = new List<TextLine>();

        void FlushParagraph()
        {
            if (current.Length > 0) result.Add(new TextBlock(new TextParagraph(current.ToString(), currentSize), null, currentSize));
            current.Clear();
        }

        void FlushTable()
        {
            if (tableLines.Count == 0) return;
            float size = Median(tableLines.Select(l => l.FontSize));
            if (tableLines.Count == 1)
            {
                result.Add(new TextBlock(new TextParagraph(string.Join("\t", tableLines[0].Segments.Select(s => s.Text)), size), null, size));
            }
            else
            {
                float[] cuts = ColumnCuts(tableLines, 30);
                var rows = tableLines.Select(l =>
                {
                    var row = new string[cuts.Length + 1];
                    foreach (var seg in l.Segments)
                    {
                        int col = 0;
                        while (col < cuts.Length && seg.X0 + 0.5f > cuts[col]) col++;
                        row[col] = row[col] is null ? seg.Text : row[col] + " " + seg.Text;
                    }
                    return row;
                }).ToList();
                result.Add(new TextBlock(null, rows, size));
            }
            tableLines.Clear();
        }

        foreach (var line in lines)
        {
            if (line.Segments.Count >= 2)
            {
                FlushParagraph();
                tableLines.Add(line);
                previous = line;
                continue;
            }
            FlushTable();
            string text = line.Segments[0].Text;
            bool join = previous is not null && previous.Segments.Count == 1 && current.Length > 0 &&
                        line.Top - previous.Bottom < 0.8f * Math.Max(line.FontSize, previous.FontSize) &&
                        Math.Abs(line.FontSize - currentSize) <= 0.15f * Math.Max(line.FontSize, currentSize) &&
                        line.Left - previous.Left < 2f * line.FontSize; // una sangría grande abre párrafo
            if (join)
            {
                if (current[^1] == '-' && text.Length > 0 && char.IsLower(text[0]) && current.Length > 1 && char.IsLetter(current[^2]))
                {
                    current.Length--; // palabra cortada con guion al final de la línea
                }
                else
                {
                    current.Append(' ');
                }
                current.Append(text);
            }
            else
            {
                FlushParagraph();
                current.Append(text);
                currentSize = line.FontSize;
            }
            previous = line;
        }
        FlushParagraph();
        FlushTable();
        return result;
    }

    /// <summary>
    /// Deduce el separador de miles de un conjunto de celdas a partir de los casos sin duda: los dos separadores
    /// presentes («1.234,5»), uno repetido en grupos de tres («1.250.000») o uno solo con decimales que no son tres
    /// cifras («12,5»). Devuelve null si no hay evidencia o se contradice.
    /// </summary>
    public static char? InferGroupSeparator(IEnumerable<string> cells)
    {
        bool dot = false, comma = false;
        foreach (string raw in cells)
        {
            if (!LooksNumeric(raw, out string s)) continue;
            int dots = s.Count(c => c == '.'), commas = s.Count(c => c == ',');
            if (dots > 0 && commas > 0)
            {
                if (s.LastIndexOf('.') > s.LastIndexOf(',')) comma = true; else dot = true;
            }
            else if (dots + commas >= 2)
            {
                char sep = dots > 0 ? '.' : ',';
                if (ValidGroups(s.Split(sep))) { if (sep == '.') dot = true; else comma = true; }
            }
            else if (dots + commas == 1)
            {
                char sep = dots > 0 ? '.' : ',';
                if (s.Split(sep)[1].Length != 3) { if (sep == '.') comma = true; else dot = true; }
            }
        }
        return dot == comma ? null : dot ? '.' : ',';
    }

    /// <summary>
    /// Número sin ambigüedad: entero sin cero inicial, o con separadores claros. «1.234» solo se acepta si
    /// <paramref name="group"/> (de <see cref="InferGroupSeparator"/>) dice qué es el punto. Códigos con ceros a la
    /// izquierda, fechas y montos con símbolo quedan como texto.
    /// </summary>
    public static bool TryParseNumber(string text, out double value, char? group = null)
    {
        value = 0;
        if (!LooksNumeric(text, out string s)) return false;
        bool negative = text.TrimStart()[0] is '-' or '−';

        int dots = s.Count(c => c == '.'), commas = s.Count(c => c == ',');
        string normalized;
        if (dots == 0 && commas == 0)
        {
            if (s.Length > 1 && s[0] == '0') return false; // código con ceros a la izquierda
            if (s.Length > 15) return false;
            normalized = s;
        }
        else if (dots > 0 && commas > 0)
        {
            char dec = s.LastIndexOf('.') > s.LastIndexOf(',') ? '.' : ',';
            char grp = dec == '.' ? ',' : '.';
            if (s.Count(c => c == dec) != 1) return false;
            string[] parts = s.Split(dec);
            if (!ValidGroups(parts[0].Split(grp))) return false;
            normalized = parts[0].Replace(grp.ToString(), "", StringComparison.Ordinal) + "." + parts[1];
        }
        else
        {
            char sep = dots > 0 ? '.' : ',';
            string[] parts = s.Split(sep);
            if (parts.Length > 2)
            {
                if (!ValidGroups(parts)) return false; // «1.250.000»: miles
                normalized = string.Concat(parts);
            }
            else if (parts[1].Length == 3 && !(parts[0].Length > 1 && parts[0][0] == '0'))
            {
                if (group == sep && ValidGroups(parts)) normalized = string.Concat(parts);
                else if (group is { } g && g != sep) normalized = parts[0] + "." + parts[1];
                else return false; // «1.234» sin contexto: puede ser mil o uno coma dos
            }
            else
            {
                if (parts[0].Length > 1 && parts[0][0] == '0') return false;
                normalized = parts[0] + "." + parts[1];
            }
        }
        if (normalized.Replace(".", "", StringComparison.Ordinal).Length > 15) return false;
        if (!double.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)) return false;
        if (negative) value = -value;
        return true;
    }

    private static bool LooksNumeric(string text, out string digits)
    {
        digits = text.Trim();
        if (digits.Length is 0 or > 24) return false;
        if (digits[0] is '-' or '−') digits = digits[1..];
        if (digits.Length == 0 || !char.IsAsciiDigit(digits[0]) || !char.IsAsciiDigit(digits[^1])) return false;
        foreach (char c in digits)
        {
            if (!char.IsAsciiDigit(c) && c != '.' && c != ',') return false;
        }
        return true;
    }

    private static bool ValidGroups(string[] groups) =>
        groups[0].Length is >= 1 and <= 3 && !(groups[0].Length > 1 && groups[0][0] == '0') && groups.Skip(1).All(g => g.Length == 3);

    private static float Median(IEnumerable<float> values)
    {
        var list = values.OrderBy(v => v).ToList();
        return list.Count == 0 ? 10f : list[list.Count / 2];
    }
}
