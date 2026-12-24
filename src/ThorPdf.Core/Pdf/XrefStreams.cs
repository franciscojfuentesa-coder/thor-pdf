using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ThorPdf.Core.Pdf;

/// <summary>
/// Defecto de PDFium al guardar de forma incremental un PDF con la tabla de referencias en un flujo (lo normal desde PDF 1.5): la
/// que agrega no dice «/Type /XRef» ni termina con «endobj». Edge y Chrome la leen igual, pero los lectores estrictos dan el
/// archivo por dañado, y con eso su firma. Aquí se reemplaza esa cola por una correcta con los mismos datos.
/// </summary>
public static partial class XrefStreams
{
    private static readonly Encoding Latin1 = Encoding.Latin1;

    /// <summary>
    /// La cola que reemplaza a la defectuosa, desde <paramref name="start"/> hasta el final. Null si la tabla no es un flujo, ya
    /// está bien o no es como la escribe PDFium.
    /// </summary>
    public static byte[]? RepairedTail(ReadOnlySpan<byte> pdf, out int start)
    {
        start = 0;
        if (Start(pdf) is not { } offset || Read(pdf, offset) is not { WellFormed: false } table) return null;
        if (IntIn(table.Dictionary, "Length") is not { } length || length < 0 || length > pdf.Length - table.Data) return null;
        // Que los datos sean exactamente los que anuncia: si no, no es lo que se cree.
        var widths = Numbers(table.Dictionary, "W");
        var index = Numbers(table.Dictionary, "Index");
        if (widths.Count != 3 || index.Count == 0 || index.Count % 2 != 0) return null;
        long rows = index.Where((_, i) => i % 2 == 1).Sum();
        if (rows * widths.Sum() != length) return null;
        if (pdf[(table.Data + (int)length)..].TrimStart("\r\n"u8) is var rest && !rest.StartsWith("endstream"u8)) return null;

        start = (int)offset;
        // La tabla tiene que contarse también a sí misma.
        string dictionary = table.Dictionary;
        byte[] itself = [];
        if (widths[0] == 0 && widths[1] is >= 1 and <= 8)
        {
            itself = new byte[widths.Sum()];
            for (int i = 0; i < widths[1]; i++) itself[widths[1] - 1 - i] = (byte)(offset >> (8 * i));
            dictionary = Replace(dictionary, @"/Index\[[^\]]*", m => m.TrimEnd() + $" {table.Number} 1");
            dictionary = Replace(dictionary, @"/Length\s+\d+", _ => $"/Length {length + itself.Length}");
        }
        return
        [
            .. Latin1.GetBytes($"{table.Number} {table.Generation} obj\n<</Type/XRef{dictionary}>>\nstream\n"),
            .. pdf.Slice(table.Data, (int)length),
            .. itself,
            .. Latin1.GetBytes($"\nendstream\nendobj\nstartxref\n{offset.ToString(CultureInfo.InvariantCulture)}\n%%EOF\n"),
        ];
    }

    /// <summary>
    /// Todas las tablas del archivo, desde la última hacia atrás, están bien escritas. Falso en los que quedaron con ese defecto
    /// al guardarlos con una versión anterior: conviene reescribirlos enteros.
    /// </summary>
    public static bool ChainLooksValid(ReadOnlySpan<byte> pdf)
    {
        var visited = new HashSet<long>();
        for (var offset = Start(pdf); offset is { } at && at > 0 && at < pdf.Length && visited.Count < 256 && visited.Add(at);)
        {
            if (pdf[(int)at..].StartsWith("xref"u8))
            {
                var table = pdf[(int)at..];
                int trailer = table.IndexOf("trailer"u8);
                if (trailer < 0) return true; // raro: que decida quien lo abre
                string text = Latin1.GetString(table.Slice(trailer, Math.Min(8192, table.Length - trailer)));
                int end = text.IndexOf("startxref", StringComparison.Ordinal);
                offset = IntIn(end < 0 ? text : text[..end], "Prev");
                continue;
            }
            if (Read(pdf, at) is not { } stream) return true;
            if (!stream.WellFormed) return false;
            offset = IntIn(stream.Dictionary, "Prev");
        }
        return true;
    }

    private static string Replace(string text, string pattern, Func<string, string> change) =>
        new Regex(pattern, RegexOptions.CultureInvariant).Replace(text, m => change(m.Value), 1);

    private sealed record Table(int Number, int Generation, string Dictionary, int Data, bool WellFormed);

    private static long? Start(ReadOnlySpan<byte> pdf)
    {
        string tail = Latin1.GetString(pdf[Math.Max(0, pdf.Length - 1024)..]);
        int at = tail.LastIndexOf("startxref", StringComparison.Ordinal);
        return at >= 0 && FirstNumber().Match(tail, at) is { Success: true } m && long.TryParse(m.Value, NumberStyles.None, CultureInfo.InvariantCulture, out long offset) &&
               offset > 0 && offset < pdf.Length ? offset : null;
    }

    private static Table? Read(ReadOnlySpan<byte> pdf, long offset)
    {
        var from = pdf[(int)offset..];
        if (ObjectStart().Match(Latin1.GetString(from[..Math.Min(64, from.Length)])) is not { Success: true } head) return null;
        int body = head.Length;
        int close = from.IndexOf("stream"u8);
        if (close < body || close > 64 * 1024 * 1024) return null;
        string dictionary = Latin1.GetString(from[body..close]).TrimEnd();
        if (!dictionary.EndsWith(">>", StringComparison.Ordinal)) return null;
        dictionary = dictionary[..^2];
        int data = close + "stream".Length;
        if (data < from.Length && from[data] == '\r') data++;
        if (data < from.Length && from[data] == '\n') data++;
        return new Table(int.Parse(head.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(head.Groups[2].Value, CultureInfo.InvariantCulture),
            dictionary, (int)offset + data, IsXref().IsMatch(dictionary));
    }

    private static long? IntIn(string dictionary, string key) =>
        Regex.Match(dictionary, $@"/{key}\s+(\d{{1,18}})(?!\s+\d+\s+R)", RegexOptions.CultureInvariant) is { Success: true } m
            ? long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    private static List<long> Numbers(string dictionary, string key)
    {
        int at = dictionary.IndexOf("/" + key + "[", StringComparison.Ordinal), end = at < 0 ? -1 : dictionary.IndexOf(']', at);
        if (end < 0) return [];
        var parts = dictionary[(at + key.Length + 2)..end].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var list = new List<long>(parts.Length);
        foreach (string part in parts)
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return [];
            list.Add(n);
        }
        return list;
    }

    [GeneratedRegex(@"\d+", RegexOptions.CultureInvariant)]
    private static partial Regex FirstNumber();

    [GeneratedRegex(@"^(\d{1,9})\s+(\d{1,5})\s+obj\s*<<", RegexOptions.CultureInvariant)]
    private static partial Regex ObjectStart();

    [GeneratedRegex(@"/Type\s*/XRef\b", RegexOptions.CultureInvariant)]
    private static partial Regex IsXref();
}
