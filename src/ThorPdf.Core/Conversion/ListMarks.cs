using System.Globalization;

namespace ThorPdf.Core.Conversion;

/// <summary>Reconoce el comienzo de un elemento de lista por su primera palabra.</summary>
public static class ListMarks
{
    /// <summary>Las viñetas habituales, incluidas las de Symbol y Wingdings, que los PDF guardan en la zona privada.</summary>
    private const string Bullets = "•◦▪▫■□●○‣⁃∙·–-*►➢✓✔❖\uF0B7\uF0A7\uF0D8\uF0FC\uF076\uF0A8\uF02D\uF06F";

    /// <summary>Las viñetas de Symbol y Wingdings, en los caracteres que tiene cualquier fuente.</summary>
    public static string Readable(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (word.Length != 1 || word[0] is < '\uF000' or > '\uF0FF') return word;
        return word[0] switch { '\uF0B7' => "•", '\uF0A7' => "▪", '\uF0D8' => "➢", '\uF0FC' => "✓", '\uF076' => "❖", '\uF0A8' or '\uF06F' => "□", '\uF02D' => "–", _ => word };
    }

    public static ListMark? Parse(string word, bool privateFont = false)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (word.Length == 1 && (Bullets.Contains(word[0], StringComparison.Ordinal) || (privateFont && word is "o" or "§" or "Ø" or "ü" or "v")))
        {
            return new ListMark(ListKind.Bullet, 0, "", "", word);
        }
        if (word.Length is < 2 or > 7) return null;
        string prefix = word[0] == '(' ? "(" : "", core = word[prefix.Length..], suffix = "";
        if (core.EndsWith(".-", StringComparison.Ordinal) || core.EndsWith(".)", StringComparison.Ordinal)) (suffix, core) = (core[^2..], core[..^2]);
        else if (core[^1] is '.' or ')' or '°' or 'º') (suffix, core) = (core[^1..], core[..^1]);
        if (suffix.Length == 0 || core.Length == 0 || (prefix.Length > 0 && !suffix.Contains(')', StringComparison.Ordinal))) return null;
        if (core.All(char.IsAsciiDigit) && core.Length <= 3 && core[0] != '0')
        {
            return new ListMark(ListKind.Decimal, int.Parse(core, CultureInfo.InvariantCulture), prefix, suffix, word);
        }
        bool lower = core.All(char.IsAsciiLetterLower), upper = core.All(char.IsAsciiLetterUpper);
        if (!lower && !upper) return null;
        // «i», «v» y «x» son también letras: decide quien conoce al elemento anterior (Continue).
        if (core.Length == 1 && core is not ("i" or "I")) return new ListMark(lower ? ListKind.LowerLetter : ListKind.UpperLetter, core[0] - (lower ? 'a' : 'A') + 1, prefix, suffix, word);
        int roman = Roman(core);
        return roman is > 0 and < 60 ? new ListMark(lower ? ListKind.LowerRoman : ListKind.UpperRoman, roman, prefix, suffix, word) : null;
    }

    /// <summary>La marca como continuación de otra: «v)» después de «iv)» es cinco, y después de «u)» es la letra v. Null si no la continúa.</summary>
    public static ListMark? Continue(ListMark previous, ListMark mark)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(mark);
        if (previous.Prefix != mark.Prefix || previous.Suffix != mark.Suffix) return null;
        if (mark.Kind == ListKind.Bullet || previous.Kind == ListKind.Bullet) return mark.Kind == previous.Kind && mark.Text == previous.Text ? mark : null;
        string core = mark.Text[mark.Prefix.Length..^mark.Suffix.Length];
        foreach (var kind in (ReadOnlySpan<ListKind>)[mark.Kind, ListKind.LowerRoman, ListKind.UpperRoman, ListKind.LowerLetter, ListKind.UpperLetter])
        {
            if (kind != previous.Kind) continue;
            int value = kind switch
            {
                ListKind.LowerRoman when core.All(char.IsAsciiLetterLower) => Roman(core),
                ListKind.UpperRoman when core.All(char.IsAsciiLetterUpper) => Roman(core),
                ListKind.LowerLetter when core.Length == 1 && char.IsAsciiLetterLower(core[0]) => core[0] - 'a' + 1,
                ListKind.UpperLetter when core.Length == 1 && char.IsAsciiLetterUpper(core[0]) => core[0] - 'A' + 1,
                ListKind.Decimal => mark.Value,
                _ => 0,
            };
            if (value == previous.Value + 1) return mark with { Kind = kind, Value = value };
        }
        return null;
    }

    internal static int Roman(string text)
    {
        int total = 0, last = 0;
        foreach (char c in text.ToUpperInvariant().Reverse())
        {
            int v = c switch { 'I' => 1, 'V' => 5, 'X' => 10, 'L' => 50, 'C' => 100, _ => 0 };
            if (v == 0) return 0;
            total += v < last ? -v : v;
            last = Math.Max(last, v);
        }
        return Write(total) == text.ToUpperInvariant() ? total : 0;
    }

    private static string Write(int n)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var (v, s) in new[] { (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I") })
        {
            for (; n >= v; n -= v) sb.Append(s);
        }
        return sb.ToString();
    }
}
