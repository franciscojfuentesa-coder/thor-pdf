using System.Text;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Conversion;

/// <summary>Convierte el nombre interno de una fuente de PDF («TimesNewRomanPS-BoldMT») en el que usan Word y Excel («Times New Roman»).</summary>
public static class FontNames
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Helvetica"] = "Arial", ["HelveticaNeue"] = "Arial", ["Arial"] = "Arial", ["Times"] = "Times New Roman", ["TimesNewRoman"] = "Times New Roman",
        ["TimesNewRomanPS"] = "Times New Roman", ["Courier"] = "Courier New", ["CourierNew"] = "Courier New", ["CourierNewPS"] = "Courier New", ["CourierStd"] = "Courier New",
        ["LiberationSans"] = "Arial", ["LiberationSerif"] = "Times New Roman", ["LiberationMono"] = "Courier New", ["NimbusSans"] = "Arial", ["NimbusSanL"] = "Arial",
        ["NimbusRomNo9L"] = "Times New Roman", ["NimbusRoman"] = "Times New Roman", ["NimbusMonL"] = "Courier New", ["Carlito"] = "Calibri", ["Caladea"] = "Cambria",
        ["CMR"] = "Cambria", ["ArialUnicodeMS"] = "Arial Unicode MS", ["SegoeUI"] = "Segoe UI", ["MSSansSerif"] = "Microsoft Sans Serif", ["CenturyGothic"] = "Century Gothic",
        ["BookAntiqua"] = "Book Antiqua", ["TrebuchetMS"] = "Trebuchet MS", ["ComicSansMS"] = "Comic Sans MS", ["LucidaConsole"] = "Lucida Console", ["Symbol"] = "Symbol",
        ["ZapfDingbats"] = "Wingdings", ["SymbolMT"] = "Symbol", ["DejaVuSans"] = "DejaVu Sans", ["DejaVuSerif"] = "DejaVu Serif",
    };

    private static readonly string[] Endings =
        ["PSMT", "MT", "PS", "Std", "Pro", "Regular", "Roman", "Bold", "Italic", "Oblique", "BoldItalic", "BoldOblique", "Medium", "SemiBold", "Semibold", "DemiBold", "Light", "Black", "Book"];

    /// <summary>La familia, como se vería en la lista de fuentes. Vacío si el PDF no la dice.</summary>
    public static string Family(string font)
    {
        ArgumentNullException.ThrowIfNull(font);
        string name = font.Trim();
        if (name.Length > 7 && name[6] == '+' && name[..6].All(char.IsAsciiLetterUpper)) name = name[7..];
        int cut = name.IndexOfAny([',', '-']);
        if (cut > 0) name = name[..cut];
        name = name.Replace("_", " ", StringComparison.Ordinal).Trim();
        if (Known.TryGetValue(name.Replace(" ", "", StringComparison.Ordinal), out string? known)) return known;
        for (bool again = true; again;)
        {
            again = false;
            foreach (string end in Endings)
            {
                if (name.Length <= end.Length + 2 || !name.EndsWith(end, StringComparison.Ordinal)) continue;
                name = name[..^end.Length].TrimEnd(' ');
                again = true;
                if (Known.TryGetValue(name.Replace(" ", "", StringComparison.Ordinal), out known)) return known;
            }
        }
        if (name.Length == 0 || name.Any(c => char.IsControl(c) || c is '<' or '>' or '&' or '"') || name.Length > 60) return "";
        if (name.Contains(' ', StringComparison.Ordinal)) return name;
        // «OpenSansCondensed» se escribe «Open Sans Condensed».
        var sb = new StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]) && !char.IsUpper(name[i - 1])))) sb.Append(' ');
            sb.Append(name[i]);
        }
        return sb.ToString();
    }

    /// <summary>La que se le parece entre las que trae Windows.</summary>
    public static string Nearest(ContentStyle style) => style.Mono ? "Courier New" : style.Serif ? "Times New Roman" : "Arial";
}
