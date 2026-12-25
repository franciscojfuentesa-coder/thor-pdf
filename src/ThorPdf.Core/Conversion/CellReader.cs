using System.Globalization;
using System.Text.RegularExpressions;

namespace ThorPdf.Core.Conversion;

/// <summary>Cómo escribe los números la región del equipo. Solo decide cuando el documento no da ninguna pista.</summary>
public sealed record NumberRegion(char DecimalMark, char GroupMark)
{
    public static NumberRegion Chile { get; } = new(',', '.');

    /// <summary>La de una configuración regional de Windows; si usa otros signos, null.</summary>
    public static NumberRegion? Of(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return culture.NumberFormat.NumberDecimalSeparator switch { "," => new(',', '.'), "." => new('.', ','), _ => null };
    }
}

public enum CellKind { Text, Number, Percent, Money, Date, Time }

/// <summary>Lo que va en una celda. <paramref name="Format"/>: el formato de Excel con que se ve igual que en el PDF. Un texto no lo lleva.</summary>
public readonly record struct CellValue(CellKind Kind, string Text, decimal Number = 0, string Format = "")
{
    public bool IsText => Kind == CellKind.Text;
}

/// <summary>Lo aprendido de una columna o del documento: el signo decimal y si el día va antes que el mes. Null: no hay cómo saberlo.</summary>
/// <param name="FromRegion">El signo decimal viene de la región del equipo, no del documento.</param>
public sealed record NumberRules(char? DecimalMark, bool? DayFirst, bool FromRegion = false);

/// <summary>
/// Decide si un texto es un número, un porcentaje, un monto, una fecha o una hora. Ante la duda queda como texto: un número mal leído es peor que uno sin convertir. Un RUT, un
/// código o un teléfono no son cantidades y nunca pierden sus ceros ni sus puntos. Nada se escribe como fórmula.
/// </summary>
public static partial class CellReader
{
    private const string Symbols = @"US\$|CLP\$?|USD|EUR|GBP|MXN|ARS|BRL|PEN|R\$|S/|UF|UTM|\$|€|£";

    [GeneratedRegex(@"^(?<open>\()?(?<sign>[-+])?\s?(?:(?<before>" + Symbols + @")(?<gap>\s?))?(?<sign2>[-+])?(?<body>\d[\d.,]*)(?:(?<gap2>\s?)(?<after>%|" + Symbols + @"))?(?<sign3>-)?(?<close>\))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex Amount();

    [GeneratedRegex(@"^(?<a>\d{1,2})(?<s>[/.-])(?<b>\d{1,2})\k<s>(?<y>\d{4})(?:[ ,]+(?<h>\d{1,2}):(?<m>\d{2})(?::(?<sec>\d{2}))?)?$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex NumericDate();

    [GeneratedRegex(@"^(?<y>\d{4})(?<s>[/-])(?<b>\d{2})\k<s>(?<a>\d{2})(?:[ T](?<h>\d{1,2}):(?<m>\d{2})(?::(?<sec>\d{2}))?)?$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex IsoDate();

    [GeneratedRegex(@"^(?<a>\d{1,2})(?<s1> de |[ /-])(?<name>\p{L}{3,10})\.?(?<s2> de | del |[ /-])(?<y>\d{4})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex DayName();

    [GeneratedRegex(@"^(?<name>\p{L}{3,10})\.? (?<a>\d{1,2}), (?<y>\d{4})$", RegexOptions.CultureInvariant, 100)]
    private static partial Regex NameDay();

    [GeneratedRegex(@"^(?<h>\d{1,2}):(?<m>\d{2})(?::(?<sec>\d{2}))?(?: ?(?<half>[ap])\.? ?m\.?)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex Clock();

    private static readonly string[] Spanish = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];
    private static readonly string[] English = ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    /// <summary>Títulos de columna cuyos números identifican algo: no se suman, y su primer cero importa.</summary>
    [GeneratedRegex(@"\b(c[oó]d(igo)?|code|sku|rut|run|dni|nit|folio|serie|serial|cuenta|account|tel[eé]fono|fono|phone|celular|m[oó]vil|patente|zip|postal|id|isbn|ean)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex Naming();

    public static bool NamesCodes(string heading) => heading.Length < 80 && Naming().IsMatch(heading);

    /// <summary>Un cero inicial en un número entero: es un código, y los demás de su columna también.</summary>
    public static bool IsPadded(string text) => text.Length > 1 && text[0] == '0' && text.All(char.IsAsciiDigit);

    // ---------------------------------------------------------------- Aprender

    /// <summary>Busca pistas en los textos. <paramref name="otherwise"/>: lo que vale si no las hay (lo aprendido del documento, o la región).</summary>
    public static NumberRules Learn(IEnumerable<string> texts, NumberRules otherwise)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(otherwise);
        int comma = 0, dot = 0, weakComma = 0, weakDot = 0, day = 0, month = 0;
        foreach (string raw in texts)
        {
            string text = Tidy(raw);
            if (text.Length is 0 or > 60) continue;
            if (Match(NumericDate(), text) is { } date)
            {
                int a = Int(date, "a"), b = Int(date, "b");
                if (a is > 12 and <= 31 && b is >= 1 and <= 12) day++;
                else if (b is > 12 and <= 31 && a is >= 1 and <= 12) month++;
                continue;
            }
            if (Match(Amount(), text) is not { } amount) continue;
            string body = amount.Groups["body"].Value;
            char? mark = DecimalOf(body, out bool strong);
            if (mark == ',') _ = strong ? comma++ : weakComma++;
            else if (mark == '.') _ = strong ? dot++ : weakDot++;
        }
        char? found = Majority(comma, dot) ?? (comma + dot == 0 ? Majority(weakComma, weakDot) : null);
        bool contradictory = found is null && comma + dot + weakComma + weakDot > 0;
        return new NumberRules(contradictory ? null : found ?? otherwise.DecimalMark,
            day > 0 && month > 0 ? null : day > 0 ? true : month > 0 ? false : otherwise.DayFirst, found is null && !contradictory && otherwise.FromRegion);

        static char? Majority(int comma, int dot) => comma > 0 && comma >= 9 * dot ? ',' : dot > 0 && dot >= 9 * comma ? '.' : null;
    }

    /// <summary>
    /// El signo decimal que delata un número, o null si no delata nada. Fuerte: «1.250,50» o «1.250.000» no admiten otra lectura; débil: «12,5» también podría ser una lista de dos números.
    /// </summary>
    private static char? DecimalOf(string body, out bool strong)
    {
        strong = false;
        int dots = body.Count(c => c == '.'), commas = body.Count(c => c == ',');
        if (dots == 0 && commas == 0) return null;
        foreach (var (group, mark) in new[] { ('.', ','), (',', '.') })
        {
            if (!Shape(body, group, mark, out bool grouped, out int decimals)) continue;
            int groups = group == '.' ? dots : commas;
            if (grouped && (decimals > 0 || groups > 1))
            {
                strong = true;
                return mark;
            }
            // Un solo signo: con tres cifras detrás puede ser cualquiera de los dos, salvo «0,125».
            if (!grouped && decimals > 0 && (decimals != 3 || body[0] == '0' || body.IndexOf(mark, StringComparison.Ordinal) > 3)) return mark;
        }
        return null;
    }

    /// <summary>Si el número está bien escrito con esos signos: grupos de tres cifras y, después, los decimales.</summary>
    private static bool Shape(string body, char group, char mark, out bool grouped, out int decimals)
    {
        grouped = false;
        decimals = 0;
        int cut = body.IndexOf(mark, StringComparison.Ordinal);
        string whole = cut < 0 ? body : body[..cut], rest = cut < 0 ? "" : body[(cut + 1)..];
        if (cut >= 0 && (rest.Length == 0 || !rest.All(char.IsAsciiDigit))) return false;
        decimals = rest.Length;
        string[] parts = whole.Split(group);
        grouped = parts.Length > 1;
        return parts[0].Length > 0 && whole.All(c => char.IsAsciiDigit(c) || c == group) && (!grouped || (parts[0].Length <= 3 && parts[0][0] != '0' && parts.Skip(1).All(p => p.Length == 3)));
    }

    // ---------------------------------------------------------------- Leer

    /// <param name="codes">Si está en una columna de códigos.</param>
    /// <param name="ambiguous">Parecía una fecha o un número, pero admitía dos lecturas y quedó como texto.</param>
    /// <param name="byRegion">Se leyó como lo escribe la región del equipo, porque el documento no lo aclaraba.</param>
    public static CellValue Read(string raw, NumberRules rules, bool codes, out bool ambiguous, out bool byRegion)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(rules);
        (ambiguous, byRegion) = (false, false);
        var asText = new CellValue(CellKind.Text, raw);
        string text = Tidy(raw);
        if (text.Length is 0 or > 60) return asText;
        // En una columna de códigos un número solo es un código, pero «$1.250.000» y «12,5 %» siguen siendo un monto y un porcentaje.
        if (Match(Amount(), text) is { } amount && (!codes || amount.Groups["before"].Length + amount.Groups["after"].Length > 0)) return ReadAmount(amount, raw, rules, out ambiguous, out byRegion);
        return ReadDate(text, raw, rules, out ambiguous) ?? ReadTime(text, raw) ?? asText;
    }

    private static CellValue ReadAmount(Match m, string raw, NumberRules rules, out bool ambiguous, out bool byRegion)
    {
        (ambiguous, byRegion) = (false, false);
        var asText = new CellValue(CellKind.Text, raw);
        string body = m.Groups["body"].Value, before = m.Groups["before"].Value.ToUpperInvariant(), after = m.Groups["after"].Value.ToUpperInvariant();
        bool open = m.Groups["open"].Success, close = m.Groups["close"].Success;
        int signs = new[] { "sign", "sign2", "sign3" }.Count(g => m.Groups[g].Success);
        if (open != close || signs > 1 || (open && signs > 0) || (before.Length > 0 && after.Length > 0)) return asText;
        bool percent = after == "%", money = before.Length > 0 || (after.Length > 0 && !percent);
        bool marked = body.Contains('.', StringComparison.Ordinal) || body.Contains(',', StringComparison.Ordinal);
        // «(1)» es una nota y «12-» puede ser cualquier cosa: solo son negativos con aspecto de cantidad.
        if ((open || m.Groups["sign3"].Success) && !marked && !money && !percent) return asText;
        if (body.Length > 1 && body[0] == '0' && char.IsAsciiDigit(body[1])) return asText; // 001234

        char mark = ',';
        if (marked)
        {
            char? own = DecimalOf(body, out bool strong);
            if (own is null && !Shape(body, '.', ',', out _, out _) && !Shape(body, ',', '.', out _, out _)) return asText; // 1.2.3, 10.250.1
            if (own is not null && !strong && rules.DecimalMark is { } usual && usual != own) return asText; // «1.3» en un documento con coma decimal: un punto de un índice
            if (own is null)
            {
                // «1.250»: mil doscientos cincuenta, o uno y cuarto. Lo dice el resto del documento o, si no, la región.
                if (rules.DecimalMark is null)
                {
                    ambiguous = true;
                    return asText;
                }
                byRegion = rules.FromRegion;
            }
            mark = own ?? rules.DecimalMark!.Value;
        }
        char group = mark == ',' ? '.' : ',';
        if (!Shape(body, group, mark, out bool grouped, out int decimals)) return asText;
        string plain = body.Replace(group.ToString(), "", StringComparison.Ordinal).Replace(mark, '.');
        int digits = plain.Count(char.IsAsciiDigit);
        // Excel guarda quince cifras: las demás se perderían. Y un entero largo sin separar es un número de cuenta o de teléfono.
        if (digits > 15 || (!marked && !money && !percent && digits > 11) || decimals > 10 || !decimal.TryParse(plain, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value)) return asText;
        bool negative = open || m.Groups["sign3"].Success || m.Groups["sign"].Value == "-" || m.Groups["sign2"].Value == "-";
        bool plus = m.Groups["sign"].Value == "+" || m.Groups["sign2"].Value == "+";

        string shape = (grouped ? "#,##0" : "0") + (decimals > 0 ? "." + new string('0', decimals) : "");
        if (percent) shape += m.Groups["gap2"].Length > 0 ? "\" \"%" : "%";
        else if (before.Length > 0) shape = $"\"{before}{(m.Groups["gap"].Length > 0 ? " " : "")}\"{shape}";
        else if (after.Length > 0) shape = $"{shape}\"{(m.Groups["gap2"].Length > 0 ? " " : "")}{after}\"";
        string format = open ? $"{shape};({shape})" : m.Groups["sign3"].Success ? $"{shape};{shape}-" : plus ? $"+{shape};-{shape}" : money ? $"{shape};-{shape}" : shape;
        if (percent) value /= 100;
        return new CellValue(percent ? CellKind.Percent : money ? CellKind.Money : CellKind.Number, raw, negative ? -value : value, format == "0" ? "" : format);
    }

    private static CellValue? ReadDate(string text, string raw, NumberRules rules, out bool ambiguous)
    {
        ambiguous = false;
        int day, month;
        string format;
        Match m;
        if (Match(IsoDate(), text) is { } iso)
        {
            (m, day, month) = (iso, Int(iso, "a"), Int(iso, "b"));
            string s = "\\" + iso.Groups["s"].Value;
            format = $"yyyy{s}mm{s}dd";
        }
        else if (Match(NumericDate(), text) is { } numeric)
        {
            m = numeric;
            int a = Int(m, "a"), b = Int(m, "b");
            bool? dayFirst = a > 12 ? true : b > 12 ? false : a == b ? true : rules.DayFirst;
            if (dayFirst is null)
            {
                ambiguous = a is >= 1 and <= 12 && b >= 1;
                return null;
            }
            (day, month) = dayFirst.Value ? (a, b) : (b, a);
            string s = "\\" + m.Groups["s"].Value, first = m.Groups["a"].Length == 1 ? "" : "0", second = m.Groups["b"].Length == 1 ? "" : "0";
            format = dayFirst.Value ? $"{(first.Length > 0 ? "dd" : "d")}{s}{(second.Length > 0 ? "mm" : "m")}{s}yyyy" : $"{(first.Length > 0 ? "mm" : "m")}{s}{(second.Length > 0 ? "dd" : "d")}{s}yyyy";
        }
        else if (Match(DayName(), text) is { } spelled)
        {
            m = spelled;
            (day, month) = (Int(m, "a"), Month(m.Groups["name"].Value, out bool full, out bool english));
            if (month == 0) return null;
            string Gap(string g) => m.Groups[g].Value is { Length: > 1 } words ? $"\"{words}\"" : "\\" + m.Groups[g].Value;
            format = $"[$-{(english ? "409" : "340A")}]{(m.Groups["a"].Length == 1 ? "d" : "dd")}{Gap("s1")}{(full ? "mmmm" : "mmm")}{Gap("s2")}yyyy";
        }
        else if (Match(NameDay(), text) is { } american)
        {
            m = american;
            (day, month) = (Int(m, "a"), Month(m.Groups["name"].Value, out bool full, out _));
            if (month == 0) return null;
            format = $"[$-409]{(full ? "mmmm" : "mmm")}\\ d\\,\\ yyyy";
        }
        else
        {
            return null;
        }
        int year = Int(m, "y");
        // Excel cree que 1900 fue bisiesto: antes de marzo de ese año, sus fechas están corridas.
        if (year is < 1901 or > 9999 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
        decimal serial = (new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Unspecified) - new DateTime(1899, 12, 30, 0, 0, 0, DateTimeKind.Unspecified)).Days;
        if (m.Groups["h"].Success)
        {
            if (Seconds(m) is not { } seconds) return null;
            serial += Math.Round(seconds / 86400m, 12);
            format += "\\ hh:mm" + (m.Groups["sec"].Success ? ":ss" : "");
        }
        return new CellValue(CellKind.Date, raw, serial, format);
    }

    private static CellValue? ReadTime(string text, string raw)
    {
        if (Match(Clock(), text) is not { } m || Seconds(m) is not { } seconds) return null;
        bool half = m.Groups["half"].Success;
        int hour = Int(m, "h");
        if (half)
        {
            if (hour is < 1 or > 12) return null;
            bool afternoon = m.Groups["half"].Value.Equals("p", StringComparison.OrdinalIgnoreCase);
            seconds += afternoon && hour < 12 ? 12 * 3600 : !afternoon && hour == 12 ? -12 * 3600 : 0;
        }
        string format = (m.Groups["h"].Length == 1 ? "h" : "hh") + ":mm" + (m.Groups["sec"].Success ? ":ss" : "") + (half ? "\\ AM/PM" : "");
        return new CellValue(CellKind.Time, raw, Math.Round(seconds / 86400m, 12), format);
    }

    private static int? Seconds(Match m)
    {
        int h = Int(m, "h"), min = Int(m, "m"), s = m.Groups["sec"].Success ? Int(m, "sec") : 0;
        return h < 24 && min < 60 && s < 60 ? h * 3600 + min * 60 + s : null;
    }

    private static int Month(string name, out bool full, out bool english)
    {
        string n = name.ToLowerInvariant();
        if (n == "setiembre") n = "septiembre";
        for (int i = 0; i < 12; i++)
        {
            english = Spanish[i] != n && (English[i] == n || (Spanish[i][..3] != n && English[i][..3] == n));
            full = Spanish[i] == n || English[i] == n;
            if (full || Spanish[i][..3] == n || English[i][..3] == n || (i == 8 && n == "sept")) return i + 1;
        }
        (full, english) = (false, false);
        return 0;
    }

    private static int Int(Match m, string group) => int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);

    /// <summary>El signo menos de imprenta y los espacios que no separan pasan a los corrientes.</summary>
    private static string Tidy(string text) => text.Trim().Replace('\u2212', '-').Replace('\u2013', '-').Replace('\u00A0', ' ').Replace('\u202F', ' ').Replace('\u2009', ' ');

    private static Match? Match(Regex regex, string text)
    {
        try
        {
            var m = regex.Match(text);
            return m.Success ? m : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null; // un texto rebuscado a propósito: queda como texto
        }
    }
}
