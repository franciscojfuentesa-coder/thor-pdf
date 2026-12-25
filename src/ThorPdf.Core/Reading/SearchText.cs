using System.Text;

namespace ThorPdf.Core.Reading;

/// <summary>
/// El texto de una página preparado para buscar: junta los espacios y saltos de línea y, si se pide, iguala mayúsculas y tildes, sin
/// perder de qué carácter original salió cada letra (así el resaltado cae en su lugar).
/// <para>
/// La «ñ» no es una «n» con tilde: es otra letra, y sigue siéndolo aunque el PDF la dibuje en dos partes. «ano» no encuentra «año».
/// </para>
/// </summary>
public sealed class SearchText
{
    /// <summary>Marca con que PDFium señala un guion de corte al final de la línea: «pági-» + «na».</summary>
    private const char LineHyphen = '\u0002';

    // Letra sin su tilde para U+00C0–U+024F y U+1E00–U+1EFF; «.» es «sin cambio». Va escrita aquí porque la normalización de .NET
    // depende del sistema y la aplicación trabaja sin datos de idioma.
    private const string Latin =
        "AAAAAA.CEEEEIIII.ÑOOOOO..UUUUY..aaaaaa.ceeeeiiii.ñooooo..uuuuy.yAaAaAaCcCcCcCcDd..EeEeEeEeEeGgGgGgGgHh..IiIiIiIiI...JjKk.LlLlLl." +
        "...NnNnNn...OoOoOo..RrRrRrSsSsSsSsTtTt..UuUuUuUuUuUuWwYyYZzZzZz.................................Oo.............Uu..............." +
        ".............AaIiOoUuUuUuUuUu.AaAa....GgKkOoOo..j...Gg..NnAa....AaAaEeEeIiIiOoOoRrRrUuUuSsTt..Hh......AaEeOoOoOoOoYy............" +
        "................";
    private const string LatinMore =
        "AaBbBbBbCcDdDdDdDdDdEeEeEeEeEeFfGgHhHhHhHhHhIiIiKkKkKkLlLlLlLlMmMmMmNnNnNnNnOoOoOoOoPpPpRrRrRrRrSsSsSsSsSsTtTtTtTtUuUuUuUuUuVvVv" +
        "WwWwWwWwWwXxXxYyZzZzZzhtwy......AaAaAaAaAaAaAaAaAaAaAaAaEeEeEeEeEeEeEeEeIiIiOoOoOoOoOoOoOoOoOoOoOoOoUuUuUuUuUuUuUuYyYyYyYy......";

    private readonly int[] _start, _end;

    private SearchText(string text, int[] start, int[] end)
    {
        Text = text;
        _start = start;
        _end = end;
    }

    /// <summary>El texto preparado.</summary>
    public string Text { get; }

    /// <param name="chars">Caracteres de la página en su orden (puntos de código).</param>
    /// <param name="matchCase">Distinguir mayúsculas.</param>
    /// <param name="matchAccents">Distinguir tildes.</param>
    public static SearchText From(ReadOnlySpan<uint> chars, bool matchCase, bool matchAccents)
    {
        var text = new StringBuilder(chars.Length);
        var start = new List<int>(chars.Length);
        var end = new List<int>(chars.Length);
        for (int i = 0; i < chars.Length; i++)
        {
            uint code = chars[i];
            if (code is 0 or LineHyphen or 0xAD or 0xFEFF or 0xFFFE or 0xFFFF or (>= 0xD800 and <= 0xDFFF) or > 0x10FFFF)
            {
                // El guion de corte se salta con el salto de línea que lo sigue: la palabra queda entera.
                if (code == LineHyphen) while (i + 1 < chars.Length && chars[i + 1] is '\r' or '\n') i++;
                continue;
            }
            if (code <= 0xFFFF && char.IsWhiteSpace((char)code))
            {
                if (text.Length > 0 && text[^1] == ' ') end[^1] = i + 1;
                else Add(" ", i);
                continue;
            }
            if (!matchAccents)
            {
                if (code is >= 0x300 and <= 0x36F) // tilde aparte, después de su letra
                {
                    if (text.Length == 0 || text[^1] == ' ') continue;
                    if (code == 0x303 && text[^1] is 'n' or 'N') text[^1] = text[^1] == 'n' ? 'ñ' : 'Ñ';
                    end[^1] = i + 1;
                    continue;
                }
                // Tilde suelta antes de su letra, como la dibujan algunos PDF antiguos.
                if (code is 0xB4 or 0xA8 or 0x2C6 or 0x2DC && i + 1 < chars.Length && chars[i + 1] <= 0xFFFF && char.IsLetter((char)chars[i + 1]))
                {
                    if (code == 0x2DC && chars[i + 1] is 'n' or 'N')
                    {
                        Add(matchCase && chars[i + 1] == 'N' ? "Ñ" : "ñ", i);
                        end[^1] = ++i + 1;
                    }
                    continue;
                }
                if (Ligature(code) is { } letters)
                {
                    Add(letters, i);
                    continue;
                }
                code = Plain(code);
            }
            string piece = char.ConvertFromUtf32((int)code);
            Add(matchCase ? piece : piece.ToLowerInvariant(), i);
        }
        return new SearchText(text.ToString(), [.. start], [.. end]);

        void Add(string piece, int index)
        {
            foreach (char c in piece)
            {
                text.Append(c);
                start.Add(index);
                end.Add(index + 1);
            }
        }
    }

    /// <summary>Lo que escribió el usuario, preparado igual que la página y sin espacios en los extremos.</summary>
    public static string Query(string query, bool matchCase, bool matchAccents) =>
        From(CodePoints(query), matchCase, matchAccents).Text.Trim();

    /// <summary>Coincidencias en orden y sin montarse una sobre otra: primer carácter original y cuántos abarca.</summary>
    /// <param name="query">Preparado con <see cref="Query"/>.</param>
    /// <param name="wholeWord">Solo palabras completas.</param>
    /// <param name="most">Cuántas buscar como máximo.</param>
    public List<(int Start, int Count)> Find(string query, bool wholeWord, int most)
    {
        var found = new List<(int, int)>();
        if (query.Length == 0) return found;
        for (int at = 0; found.Count < most && (at = Text.IndexOf(query, at, StringComparison.Ordinal)) >= 0;)
        {
            int last = at + query.Length - 1;
            if (wholeWord && ((at > 0 && IsWord(Text[at - 1]) && IsWord(Text[at])) || (last + 1 < Text.Length && IsWord(Text[last + 1]) && IsWord(Text[last]))))
            {
                at++;
                continue;
            }
            found.Add((_start[at], _end[last] - _start[at]));
            at = last + 1;
        }
        return found;
    }

    /// <summary>Un trozo de la página alrededor de una coincidencia, en una sola línea y cortado entre palabras.</summary>
    /// <returns>El texto y dónde está la coincidencia dentro de él.</returns>
    public static (string Text, int Start, int Length) Excerpt(ReadOnlySpan<uint> chars, int start, int count, int before = 32, int after = 72, int most = 160)
    {
        start = Math.Clamp(start, 0, chars.Length);
        count = Math.Clamp(count, 0, chars.Length - start);
        int from = Math.Max(0, start - before), to = Math.Min(chars.Length, start + count + after);
        while (from > 0 && from < start && !IsSpace(chars[from - 1])) from++; // desde el comienzo de una palabra
        if (to < chars.Length)
        {
            int cut = to;
            while (cut > start + count && !IsSpace(chars[cut])) cut--;
            if (cut > start + count) to = cut;
        }
        string left = OneLine(chars[from..start]).TrimStart(), middle = OneLine(chars.Slice(start, count)), right = OneLine(chars[(start + count)..to]).TrimEnd();
        if (middle.Length > most) middle = Cut(middle, most) + "…";
        if (from > 0) left = "…" + left;
        if (to < chars.Length) right += "…";
        return (left + middle + right, left.Length, middle.Length);
    }

    public static uint[] CodePoints(string text)
    {
        var codes = new List<uint>(text.Length);
        foreach (var rune in text.EnumerateRunes()) codes.Add((uint)rune.Value);
        return [.. codes];
    }

    private static string Cut(string text, int length) => char.IsHighSurrogate(text[length - 1]) ? text[..(length - 1)] : text[..length];

    private static string OneLine(ReadOnlySpan<uint> chars)
    {
        var text = new StringBuilder(chars.Length);
        for (int i = 0; i < chars.Length; i++)
        {
            uint code = chars[i];
            if (code == LineHyphen)
            {
                while (i + 1 < chars.Length && chars[i + 1] is '\r' or '\n') i++;
                continue;
            }
            if (IsSpace(code))
            {
                if (text.Length == 0 || text[^1] != ' ') text.Append(' ');
            }
            else if (code is >= 0x20 and not (>= 0x7F and < 0xA0) and not 0xAD and not 0xFEFF and not (>= 0xFFFE and <= 0xFFFF) and not (>= 0xD800 and <= 0xDFFF) and <= 0x10FFFF &&
                     code is not ((>= 0x200B and <= 0x200F) or (>= 0x202A and <= 0x202E) or (>= 0x2060 and <= 0x2069))) // sin marcas invisibles ni de sentido
            {
                text.Append(char.ConvertFromUtf32((int)code));
            }
        }
        return text.ToString();
    }

    private static bool IsSpace(uint code) => code <= 0xFFFF && char.IsWhiteSpace((char)code);

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static string? Ligature(uint code) => code switch
    {
        0xFB00 => "ff", 0xFB01 => "fi", 0xFB02 => "fl", 0xFB03 => "ffi", 0xFB04 => "ffl", _ => null,
    };

    /// <summary>La letra sin su tilde. La «ñ» queda igual.</summary>
    private static uint Plain(uint code)
    {
        char plain = code switch
        {
            >= 0xC0 and <= 0x24F => Latin[(int)code - 0xC0],
            >= 0x1E00 and <= 0x1EFF => LatinMore[(int)code - 0x1E00],
            _ => '.',
        };
        return plain == '.' ? code : plain;
    }
}
