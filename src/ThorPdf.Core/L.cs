using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ThorPdf.Core;

/// <summary>
/// Textos de la interfaz en otro idioma. El texto en español del código es la clave: si no hay traducción (o la interfaz
/// va en español), se usa tal cual, así que nunca queda un hueco. El diccionario se carga una vez al iniciar y solo si
/// hace falta: en español no ocupa memoria. El motor aislado siempre responde en español y la ventana traduce con
/// <see cref="M"/> lo que recibe de él.
/// </summary>
public static class L
{
    private static Translator? s_current;

    /// <summary>La interfaz va traducida (no en español).</summary>
    public static bool IsTranslated => s_current is not null;

    /// <summary>
    /// Usa este diccionario español → otro idioma; null vuelve al español. Devuelve cómo pasar al idioma nuevo un texto que ya
    /// estaba escrito en la ventana con el anterior (lo que no reconoce lo deja igual).
    /// </summary>
    public static Func<string, string> Use(IReadOnlyDictionary<string, string>? map)
    {
        var previous = s_current;
        s_current = map is null ? null : new Translator(map);
        var back = previous?.Inverse();
        var next = s_current;
        return text =>
        {
            string spanish = back?.Message(text) ?? text;
            return next?.Message(spanish) ?? spanish;
        };
    }

    /// <summary>Texto fijo.</summary>
    public static string T(string text) => s_current?.Text(text) ?? text;

    /// <summary>Texto con datos: <c>L.F($"{n} páginas")</c> busca «{0} páginas» y pone los datos en la traducción.</summary>
    public static string F(LocalizedText text) => text.Build();

    /// <summary>
    /// Mensaje ya armado (del motor aislado): coincide entero o con una plantilla con datos, como «No se pudo cargar la
    /// página 12.».
    /// </summary>
    public static string M(string text) => string.IsNullOrEmpty(text) ? text : s_current?.Message(text) ?? text;

    private static readonly (string Many, string One)[] Nouns =
    [
        ("páginas", "página"), ("campos", "campo"), ("comentarios", "comentario"), ("caracteres", "carácter"), ("respuestas", "respuesta"), ("pendientes", "pendiente"), ("elegidos", "elegido"), ("elegidas", "elegida"), ("eliminadas", "eliminada"), ("insertadas", "insertada"), ("archivos", "archivo"),
        ("pages", "page"), ("fields", "field"), ("comments", "comment"), ("characters", "character"), ("replies", "reply"), ("files", "file"),
    ];

    /// <summary>«{0} páginas» con un 1 es «{0} página». No si sigue otra palabra, que también tendría que cambiar.</summary>
    internal static string Singular(string template, Func<int, string> value)
    {
        foreach (var (many, one) in Nouns)
        {
            for (int at = template.IndexOf("} " + many, StringComparison.Ordinal); at >= 0; at = template.IndexOf("} " + many, at + 1, StringComparison.Ordinal))
            {
                int open = template.LastIndexOf('{', at), end = at + 2 + many.Length;
                bool word = end < template.Length && (char.IsLetter(template[end]) || (template[end] == ' ' && end + 1 < template.Length && char.IsLetter(template[end + 1])));
                if (word || open < 0 || !int.TryParse(template.AsSpan(open + 1, at - open - 1), out int index) || value(index) != "1") continue;
                template = string.Concat(template.AsSpan(0, at + 2), one, template.AsSpan(end));
            }
        }
        return template;
    }

    /// <summary>«1 página» como lo escribe la plantilla («1 páginas»), para reconocer un texto ya armado.</summary>
    internal static string Plural(string text)
    {
        foreach (var (many, one) in Nouns) text = Regex.Replace(text, $@"(?<![\w.,])1 {one}(?!\w)", $"1 {many}", RegexOptions.None, TimeSpan.FromMilliseconds(50));
        return text;
    }

    internal static string Fill(string template, Func<int, string> value)
    {
        var sb = new StringBuilder(template.Length + 32);
        for (int i = 0; i < template.Length; i++)
        {
            int end;
            if (template[i] == '{' && (end = template.IndexOf('}', i)) > i + 1 &&
                int.TryParse(template.AsSpan(i + 1, end - i - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            {
                sb.Append(value(index));
                i = end;
            }
            else
            {
                sb.Append(template[i]);
            }
        }
        return sb.ToString();
    }
}

/// <summary>Un diccionario de textos y sus plantillas con datos.</summary>
internal sealed class Translator(IReadOnlyDictionary<string, string> map)
{
    /// <summary>Un texto con datos. Mirar primero cómo empieza y termina descarta casi todas sin usar la expresión, que es lo lento.</summary>
    private sealed record Template(string Start, string End, Regex Pattern, string Key, string Text)
    {
        public Match? Match(string text)
        {
            if (!text.StartsWith(Start, StringComparison.Ordinal) || !text.AsSpan().TrimEnd('\n').EndsWith(End.AsSpan().TrimEnd('\n'), StringComparison.Ordinal)) return null;
            return Pattern.Match(text) is { Success: true } match ? match : null;
        }
    }

    private List<Template>? _templates;

    public string Text(string text) => map.TryGetValue(text, out string? translated) ? translated : text;

    /// <summary>El camino de vuelta. Si dos textos se traducen igual, vale el primero.</summary>
    public Translator Inverse()
    {
        var inverse = new Dictionary<string, string>(map.Count);
        foreach (var (key, value) in map) inverse.TryAdd(value, key);
        return new Translator(inverse);
    }

    public string Message(string text)
    {
        string translated = Whole(text);
        if (translated != text || text.Length > 4096 || !text.Contains("1 ", StringComparison.Ordinal)) return translated;
        try
        {
            string many = L.Plural(text);
            return many != text && Whole(many) is var found && found != many ? found : text;
        }
        catch (RegexMatchTimeoutException)
        {
            return text;
        }
    }

    private string Whole(string text)
    {
        if (text.Length > 4096) return text;
        if (map.TryGetValue(text, out string? translated)) return translated;
        var templates = _templates ??= BuildTemplates();
        long start = Environment.TickCount64;
        foreach (var template in templates)
        {
            if (Environment.TickCount64 - start > 200) break; // mensaje raro: sin traducir antes que esperar
            try
            {
                if (template.Match(text) is not { } match) continue;
                return L.Fill(L.Singular(template.Text, i => i + 1 < match.Groups.Count ? match.Groups[i + 1].Value : ""), i =>
                {
                    if (i + 1 >= match.Groups.Count) return "";
                    string value = match.Groups[i + 1].Value;
                    // Un dato entre comillas es texto del documento o un nombre de archivo: nunca se traduce.
                    return template.Key.Contains($"«{{{i}}}»", StringComparison.Ordinal) || template.Key.Contains($"“{{{i}}}”", StringComparison.Ordinal) ? value : Inner(value, templates);
                });
            }
            catch (RegexMatchTimeoutException)
            {
                // El texto viene del motor (no confiable): sin traducir antes que esperar.
            }
        }
        return text;
    }

    /// <summary>Un dato que a su vez es un mensaje («en el texto de la página 3»).</summary>
    private string Inner(string value, List<Template> templates)
    {
        if (value.Length < 3) return value;
        if (map.TryGetValue(value, out string? whole)) return whole;
        foreach (var template in templates)
        {
            if (template.Match(value) is not { } match) continue;
            string Group(int i) => i + 1 < match.Groups.Count ? match.Groups[i + 1].Value : "";
            return L.Fill(L.Singular(template.Text, Group), Group);
        }
        return value;
    }

    private List<Template> BuildTemplates()
    {
        var list = new List<(int Fixed, Template Template)>();
        foreach (var (key, value) in map)
        {
            var holes = Regex.Matches(key, @"\{(\d+)\}");
            string[] parts = Regex.Split(key, @"\{\d+\}");
            int fixedLength = parts.Sum(p => p.Length);
            if (holes.Count == 0 || fixedLength < 6) continue; // casi todo datos: coincidiría con cualquier cosa
            // Cada hueco captura en el grupo de su número: en la traducción pueden ir en otro orden.
            var pattern = new StringBuilder("^");
            var seen = new HashSet<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                pattern.Append(Regex.Escape(parts[i]));
                if (i >= holes.Count) continue;
                string number = holes[i].Groups[1].Value, group = (int.Parse(number, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture);
                pattern.Append(seen.Add(number) ? $"(?<{group}>.*?)" : $"\\k<{group}>");
            }
            pattern.Append('$');
            var regex = new Regex(pattern.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
            list.Add((fixedLength, new Template(parts[0], parts[^1], regex, key, value)));
        }
        return list.OrderByDescending(t => t.Fixed).Select(t => t.Template).ToList(); // la más específica primero
    }
}

/// <summary>Recibe un texto interpolado separando lo fijo (la clave) de los datos, para <see cref="L.F"/>.</summary>
[InterpolatedStringHandler]
public sealed class LocalizedText(int literalLength, int formattedCount)
{
    private readonly StringBuilder _key = new(literalLength + formattedCount * 3);
    private readonly List<string> _values = new(formattedCount);

    public void AppendLiteral(string value) => _key.Append(value);

    public void AppendFormatted<T>(T value, int alignment = 0, string? format = null)
    {
        string text = value is IFormattable f ? f.ToString(format, CultureInfo.CurrentCulture) : value?.ToString() ?? "";
        if (alignment != 0) text = alignment > 0 ? text.PadLeft(alignment) : text.PadRight(-alignment);
        _key.Append(CultureInfo.InvariantCulture, $"{{{_values.Count}}}");
        _values.Add(text);
    }

    public void AppendFormatted<T>(T value, string? format) => AppendFormatted(value, 0, format);

    internal string Build()
    {
        string Value(int i) => i < _values.Count ? _values[i] : "";
        return L.Fill(L.Singular(L.T(_key.ToString()), Value), Value);
    }
}
