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
    private static IReadOnlyDictionary<string, string>? s_map;
    private static List<(Regex Pattern, string Key, string Text)>? s_templates;

    /// <summary>La interfaz va traducida (no en español).</summary>
    public static bool IsTranslated => s_map is not null;

    /// <summary>Usa este diccionario español → otro idioma; null vuelve al español.</summary>
    public static void Use(IReadOnlyDictionary<string, string>? map)
    {
        s_templates = null;
        s_map = map;
    }

    /// <summary>Texto fijo.</summary>
    public static string T(string text) => s_map is { } map && map.TryGetValue(text, out string? translated) ? translated : text;

    /// <summary>Texto con datos: <c>L.F($"{n} páginas")</c> busca «{0} páginas» y pone los datos en la traducción.</summary>
    public static string F(LocalizedText text) => text.Build();

    /// <summary>
    /// Mensaje ya armado (del motor aislado): coincide entero o con una plantilla con datos, como «No se pudo cargar la
    /// página 12.».
    /// </summary>
    public static string M(string text) => M(text, nested: false);

    private static string M(string text, bool nested)
    {
        if (s_map is not { } map || string.IsNullOrEmpty(text) || text.Length > 4096) return text;
        if (map.TryGetValue(text, out string? translated)) return translated;
        if (nested) return text;
        var templates = s_templates ??= BuildTemplates(map);
        long start = Environment.TickCount64;
        foreach (var (pattern, key, template) in templates)
        {
            if (Environment.TickCount64 - start > 200) break; // mensaje raro: sin traducir antes que esperar
            try
            {
                var match = pattern.Match(text);
                if (!match.Success) continue;
                return Fill(template, i =>
                {
                    if (i + 1 >= match.Groups.Count) return "";
                    string value = match.Groups[i + 1].Value;
                    // Un dato entre comillas es texto del documento o un nombre de archivo: nunca se traduce.
                    return key.Contains($"«{{{i}}}»", StringComparison.Ordinal) ? value : Inner(value, templates);
                });
            }
            catch (RegexMatchTimeoutException)
            {
                // El texto viene del motor (no confiable): sin traducir antes que esperar.
            }
        }
        return text;
    }

    /// <summary>Un dato que a su vez es un mensaje del motor («en el texto de la página 3»).</summary>
    private static string Inner(string value, List<(Regex Pattern, string Key, string Text)> templates)
    {
        if (value.Length < 3) return value;
        string whole = M(value, nested: true);
        if (!ReferenceEquals(whole, value)) return whole;
        foreach (var (pattern, _, template) in templates)
        {
            var match = pattern.Match(value);
            if (match.Success) return Fill(template, i => i + 1 < match.Groups.Count ? match.Groups[i + 1].Value : "");
        }
        return value;
    }

    private static List<(Regex, string, string)> BuildTemplates(IReadOnlyDictionary<string, string> map)
    {
        var list = new List<(int Fixed, Regex Pattern, string Key, string Text)>();
        foreach (var (key, value) in map)
        {
            string[] parts = Regex.Split(key, @"\{\d+\}");
            int fixedLength = parts.Sum(p => p.Length);
            if (parts.Length < 2 || fixedLength < 8) continue; // casi todo datos: coincidiría con cualquier cosa
            string pattern = "^" + string.Join("(.*?)", parts.Select(Regex.Escape)) + "$";
            list.Add((fixedLength, new Regex(pattern, RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50)), key, value));
        }
        return list.OrderByDescending(t => t.Fixed).Select(t => (t.Pattern, t.Key, t.Text)).ToList(); // la más específica primero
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

    internal string Build() => L.Fill(L.T(_key.ToString()), i => i < _values.Count ? _values[i] : "");
}
