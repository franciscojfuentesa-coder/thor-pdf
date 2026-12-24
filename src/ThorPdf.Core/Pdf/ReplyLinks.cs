using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ThorPdf.Core.Pdf;

/// <summary>
/// El enlace de una respuesta con su comentario (/IRT 12 0 R). PDFium sabe leerlo, pero no escribirlo: solo admite textos. Mientras
/// el documento está abierto, los dos llevan una marca en el <b>nombre</b> de una clave, y en el PDF ya generado la marca de la respuesta
/// se cambia por el enlace y las demás por espacios, siempre con el mismo largo: nada más se mueve en el archivo. Sirve también con
/// contraseña, porque los nombres de las claves no se cifran.
/// </summary>
public static partial class ReplyLinks
{
    /// <summary>Al azar en cada proceso: ningún PDF puede traer una marca falsa. Empieza con 0 para quedar primera en el diccionario.</summary>
    private static readonly string Token = "0" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6));

    /// <summary>Clave con el número del comentario (para encontrarlo mientras está abierto).</summary>
    public static string IdKey { get; } = Token + "I";

    /// <summary>Clave, en la respuesta, con el número del comentario al que responde.</summary>
    public static string LinkKey { get; } = Token + "L";

    /// <summary>Clave, en la respuesta, con su propio número.</summary>
    public static string ChildKey { get; } = Token + "N";

    /// <summary>
    /// Clave, en un comentario que no dice que es una anotación (/Type es opcional, y algunos programas no lo escriben): PDFium no lee los
    /// enlaces hacia él, así que al guardar se le agrega.
    /// </summary>
    public static string TypeMark { get; } = Token + "T";

    public static string ParentMark(int parent) => string.Create(CultureInfo.InvariantCulture, $"{Token}P{parent:D7}");

    public static string ChildMark(int parent, int child) => string.Create(CultureInfo.InvariantCulture, $"{Token}C{parent:D7}{child:D7}");

    /// <summary>Lo que se guarda como valor de las marcas: con el nombre, deja lugar de sobra para el enlace.</summary>
    public const string Filler = "00000000";

    /// <summary>Cambia las marcas por los enlaces, en el mismo lugar.</summary>
    /// <param name="removed">Respuestas que ya no están en el documento, pero que PDFium puede escribir igual.</param>
    /// <exception cref="FormatException">Algo no está como se esperaba: ese resultado no se debe guardar.</exception>
    public static void Write(Span<byte> pdf, IReadOnlySet<int> removed)
    {
        byte[] mark = Encoding.ASCII.GetBytes("/" + Token);
        if (pdf.IndexOf(mark) < 0) return;
        var parents = new Dictionary<int, List<string>>();
        var children = new Dictionary<int, List<(int Child, int Start, int End)>>();
        string? owner = null;
        int previousEnd = -1;
        for (int at = pdf.IndexOf(mark); at >= 0;)
        {
            // Las marcas van juntas al principio de su objeto: «12 0 obj <<» justo antes, u otra marca.
            if (!Blank(pdf[Math.Max(0, previousEnd)..at]) || previousEnd < 0) owner = Owner(pdf, at);
            int name = at + mark.Length, end = name;
            while (end < pdf.Length && char.IsAsciiLetterOrDigit((char)pdf[end])) end++;
            string rest = Encoding.ASCII.GetString(pdf[name..end]);
            end = StringEnd(pdf, end);
            if (rest.Length == 8 && rest[0] == 'P')
            {
                int id = int.Parse(rest.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture);
                if (!parents.TryGetValue(id, out var list)) parents[id] = list = [];
                list.Add(owner!);
            }
            else if (rest.Length == 15 && rest[0] == 'C')
            {
                int id = int.Parse(rest.AsSpan(1, 7), NumberStyles.None, CultureInfo.InvariantCulture);
                if (!children.TryGetValue(id, out var list)) children[id] = list = [];
                list.Add((int.Parse(rest.AsSpan(8), NumberStyles.None, CultureInfo.InvariantCulture), at, end));
            }
            pdf[at..end].Fill((byte)' ');
            if (rest == "T")
            {
                if (end - at < s_type.Length) throw new FormatException("El tipo no cabe.");
                s_type.CopyTo(pdf[at..end]);
            }
            previousEnd = end;
            int next = pdf[end..].IndexOf(mark);
            at = next < 0 ? -1 : end + next;
        }

        foreach (var (id, list) in children)
        {
            if (!parents.TryGetValue(id, out var owners))
            {
                if (list.All(c => removed.Contains(c.Child))) continue;
                throw new FormatException("Una respuesta quedó sin su comentario.");
            }
            // La misma página puede ir varias veces en un documento nuevo: cada copia de la respuesta va con su copia del comentario.
            foreach (var copies in list.GroupBy(c => c.Child))
            {
                int k = 0, n = copies.Count();
                if (owners.Count % n != 0 && n % owners.Count != 0) throw new FormatException("Las copias de un comentario no coinciden.");
                foreach (var (_, start, end) in copies)
                {
                    byte[] link = Encoding.ASCII.GetBytes("/IRT " + owners[Math.Min(owners.Count - 1, k++ * owners.Count / n)] + " R");
                    if (link.Length > end - start) throw new FormatException("El enlace no cabe.");
                    link.CopyTo(pdf[start..end]);
                }
            }
        }
    }

    private static readonly byte[] s_type = "/Type /Annot"u8.ToArray();

    private static bool Blank(ReadOnlySpan<byte> bytes) => bytes.Length < 64 && bytes.IndexOfAnyExcept(" \r\n"u8) < 0;

    /// <summary>«12 0» del objeto que empieza justo antes. Un comentario escrito dentro de otro objeto no sirve: no se puede enlazar.</summary>
    private static string Owner(ReadOnlySpan<byte> pdf, int at)
    {
        int from = Math.Max(0, at - 48);
        var m = Header().Match(Encoding.Latin1.GetString(pdf[from..at]));
        return m.Success ? m.Groups[1].Value + " " + m.Groups[2].Value : throw new FormatException("Un comentario no está en su propio objeto.");
    }

    [GeneratedRegex(@"(?:^|[\r\n])(\d{1,10}) (\d{1,5}) obj\s*<<\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Header();

    /// <summary>El final del texto que sigue: «(…)» con escapes y paréntesis anidados, o «&lt;…&gt;».</summary>
    private static int StringEnd(ReadOnlySpan<byte> pdf, int at)
    {
        while (at < pdf.Length && pdf[at] is (byte)' ' or (byte)'\r' or (byte)'\n') at++;
        if (at < pdf.Length && pdf[at] == '<')
        {
            int close = pdf[at..].IndexOf((byte)'>');
            return close > 0 ? at + close + 1 : throw new FormatException("Texto sin terminar.");
        }
        if (at >= pdf.Length || pdf[at] != '(') throw new FormatException("Se esperaba un texto.");
        for (int depth = 0, limit = Math.Min(pdf.Length, at + 4096); at < limit; at++)
        {
            if (pdf[at] == '\\') at++;
            else if (pdf[at] == '(') depth++;
            else if (pdf[at] == ')' && --depth == 0) return at + 1;
        }
        throw new FormatException("Texto sin terminar.");
    }
}
