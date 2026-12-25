using System.Text;
using System.Text.RegularExpressions;

namespace ThorPdf.Core.Translation;

/// <param name="Missing">Cifras, correos y direcciones del original que no aparecen igual en la traducción, y conviene revisar.</param>
public sealed record TranslationOutcome(string Text, string[] Missing);

/// <summary>
/// Lo que va antes y después del traductor. El motor toma cada renglón por separado: un PDF corta las frases al llegar al margen, y traducir esos pedazos sueltos pierde el sentido. Aquí se arman
/// los párrafos, se dejan como están las cifras y los correos sueltos, se reparte lo largo y se comprueba que no se haya perdido ningún número.
/// </summary>
public static partial class TranslationText
{
    /// <summary>Cuánto se traduce de una vez: poco, para mostrar avance y no pedir demasiada memoria.</summary>
    public const int BatchChars = 4000;

    private readonly record struct Piece(string Text, bool Translate, string After);

    [GeneratedRegex(@"^\s*(?:[•·▪◦‣–—*\-]|\d{1,3}(?:\.\d{1,3})*[.)]|[A-Za-z][.)]|\([A-Za-z0-9]{1,3}\))\s+")]
    private static partial Regex ListMark();

    [GeneratedRegex(@"[^\s<>()""«»]+@[^\s<>()""«»]+\.[A-Za-z]{2,}|(?:https?://|www\.)[^\s<>()""«»]+", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    [GeneratedRegex(@"\d(?:[\d.,:/]*\d)?")]
    private static partial Regex Number();

    /// <summary>Une los renglones cortados por el margen y conserva los que son párrafos, puntos de una lista o filas.</summary>
    public static string Join(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] lines = [.. text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim(' ', '\u00A0'))];
        int longest = lines.Max(l => l.Length);
        var sb = new StringBuilder(text.Length);
        string previous = "";
        foreach (string line in lines)
        {
            if (line.Length == 0 && previous.Length > 0) sb.Append("\n\n");
            if (line.Length > 0 && previous.Length > 0)
            {
                if (Breaks(previous, line, longest)) sb.Append('\n');
                else if (previous.Length > 1 && (previous[^1] is '-' or '\u0002' or '\u00AD') && char.IsLetter(previous[^2]) && char.IsLower(line[0])) sb.Length--; // palabra cortada al final del renglón
                else sb.Append(' ');
            }
            sb.Append(line);
            previous = line;
        }
        return sb.ToString().Trim();
    }

    private static bool Breaks(string previous, string next, int longest)
    {
        if (previous.Contains('\t') || next.Contains('\t') || ListMark().IsMatch(next)) return true;
        bool small = previous.Length < 0.85 * longest;
        if (IsRow(next) && (small || IsRow(previous))) return true;
        if (char.IsLower(next[0])) return false;
        if (previous[^1] == ':') return true;
        if (previous[^1] is '.' or ';' or '?' or '!' or '…') return small;
        if (IsCapitals(previous) && !IsCapitals(next)) return true;
        return previous.Length < 0.6 * longest;
    }

    /// <summary>Más cifras que letras: una fila de números, no una frase.</summary>
    private static bool IsRow(string line) => line.Count(char.IsDigit) > line.Count(char.IsLetter);

    private static bool IsCapitals(string line) => line.Count(char.IsLetter) > 3 && !line.Any(char.IsLower);

    /// <param name="translate">Traduce un texto y conserva sus saltos de línea.</param>
    /// <param name="progress">Parte que se está traduciendo, desde 1, y cuántas son.</param>
    public static async Task<TranslationOutcome> RunAsync(string text, Func<string, Task<string>> translate, IProgress<(int Part, int Parts)>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(translate);
        var pieces = Split(text);
        var batches = new List<List<int>>();
        int size = 0;
        for (int i = 0; i < pieces.Count; i++)
        {
            if (!pieces[i].Translate) continue;
            if (batches.Count == 0 || size + pieces[i].Text.Length > BatchChars)
            {
                batches.Add([]);
                size = 0;
            }
            batches[^1].Add(i);
            size += pieces[i].Text.Length + 1;
        }
        var done = pieces.Select(p => p.Text).ToArray();
        for (int n = 0; n < batches.Count; n++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report((n + 1, batches.Count));
            var batch = batches[n];
            string[] lines = Lines(await translate(string.Join('\n', batch.Select(i => pieces[i].Text))).ConfigureAwait(false));
            if (lines.Length == batch.Count)
            {
                for (int k = 0; k < lines.Length; k++) done[batch[k]] = lines[k];
                continue;
            }
            foreach (int i in batch) // no se sabe qué renglón corresponde a cuál: de a uno no hay duda
            {
                ct.ThrowIfCancellationRequested();
                done[i] = string.Join(' ', Lines(await translate(pieces[i].Text).ConfigureAwait(false)));
            }
        }
        var sb = new StringBuilder();
        for (int i = 0; i < pieces.Count; i++) sb.Append(done[i]).Append(i == pieces.Count - 1 ? "" : pieces[i].After);
        string result = sb.ToString();
        return new TranslationOutcome(result, Missing(text, result));

        static string[] Lines(string s) => [.. s.ReplaceLineEndings("\n").Trim('\n').Split('\n').Select(l => l.Trim())];
    }

    private static List<Piece> Split(string text)
    {
        var pieces = new List<Piece>();
        string[] lines = text.ReplaceLineEndings("\n").Trim('\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string[] cells = lines[i].Split('\t');
            for (int c = 0; c < cells.Length; c++)
            {
                string after = c < cells.Length - 1 ? "\t" : "\n", cell = cells[c].Trim();
                while (cell.Length > BatchChars) // un párrafo enorme se parte al final de una frase
                {
                    int cut = cell.LastIndexOf(". ", BatchChars - 1, StringComparison.Ordinal);
                    if (cut < BatchChars / 4) cut = cell.LastIndexOf(' ', BatchChars - 1);
                    if (cut < BatchChars / 4) cut = BatchChars - (char.IsHighSurrogate(cell[BatchChars - 1]) ? 2 : 1);
                    pieces.Add(new Piece(cell[..(cut + 1)].Trim(), true, " "));
                    cell = cell[(cut + 1)..].Trim();
                }
                pieces.Add(new Piece(cell, HasWords(cell), after));
            }
        }
        return pieces;
    }

    /// <summary>Si hay algo que traducir: una cifra, una fecha, un código o un correo solos quedan tal cual.</summary>
    private static bool HasWords(string text)
    {
        int run = 0;
        foreach (string word in Address().Replace(text, " ").Split(' '))
        {
            if (word.Any(char.IsDigit)) continue;
            run = Math.Max(run, word.Count(char.IsLetter));
        }
        return run > 1;
    }

    /// <summary>
    /// Lo que debía quedar igual y no está: correos, direcciones y números de dos o más cifras. Los puntos y las comas pueden cambiar de lugar entre idiomas; los dígitos, no. Un número de una cifra
    /// puede quedar escrito con letras sin que sea un error.
    /// </summary>
    public static string[] Missing(string source, string target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        var lost = new List<string>();
        foreach (Match m in Address().Matches(source))
        {
            string address = m.Value.TrimEnd('.', ',', ';', ':');
            if (!target.Contains(address, StringComparison.OrdinalIgnoreCase)) lost.Add(address);
        }
        var found = new Dictionary<string, int>();
        foreach (Match m in Number().Matches(Address().Replace(target, " "))) found[Digits(m.Value)] = found.GetValueOrDefault(Digits(m.Value)) + 1;
        foreach (Match m in Number().Matches(Address().Replace(source, " ")))
        {
            string digits = Digits(m.Value);
            if (digits.Length < 2) continue;
            if (found.GetValueOrDefault(digits) > 0) found[digits]--;
            else lost.Add(m.Value);
        }
        return [.. lost.Distinct()];

        static string Digits(string s) => string.Concat(s.Where(char.IsAsciiDigit));
    }
}
