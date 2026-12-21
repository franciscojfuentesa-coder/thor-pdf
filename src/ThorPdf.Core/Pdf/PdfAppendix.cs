using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ThorPdf.Core.Pdf;

/// <summary>Entrada del índice para el documento nuevo. TargetPage: índice de página en el documento nuevo, o -1 si ya no existe.</summary>
public sealed record OutlineNode(string Title, int Level, int TargetPage);

/// <summary>
/// Añade índice (marcadores) e información del documento a un PDF recién generado por PDFium, mediante una
/// actualización incremental: los bytes originales no se tocan y se agregan objetos nuevos, una tabla de
/// referencias y un tráiler al final. PDFium no ofrece API para escribir marcadores ni metadatos.
/// Solo admite la forma que produce PDFium al guardar (tabla xref clásica); ante cualquier otra cosa lanza
/// <see cref="FormatException"/> y quien llama conserva el PDF sin índice.
/// </summary>
public static partial class PdfAppendix
{
    private static readonly Encoding Latin1 = Encoding.Latin1;

    public static byte[] Append(byte[] pdf, IReadOnlyList<OutlineNode> outline, IReadOnlyList<KeyValuePair<string, string>> info)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        if (AppendTail(pdf, outline, info) is not { } tail) return pdf;
        byte[] result = new byte[pdf.Length + tail.Length];
        pdf.CopyTo(result, 0);
        tail.CopyTo(result, pdf.Length);
        return result;
    }

    /// <summary>
    /// Solo lo que hay que agregar al final del PDF (actualización incremental con el índice y la información), sin
    /// copiar el documento: con PDF de cientos de MB evita tener dos copias en memoria. Null si no hay nada que agregar.
    /// </summary>
    public static byte[]? AppendTail(ReadOnlySpan<byte> pdf, IReadOnlyList<OutlineNode> outline, IReadOnlyList<KeyValuePair<string, string>> info)
    {
        if (pdf.IsEmpty) throw new FormatException("PDF vacío.");
        ArgumentNullException.ThrowIfNull(outline);
        ArgumentNullException.ThrowIfNull(info);

        var xref = ReadXref(pdf, out long startXref, out string trailer);
        var root = RefIn(trailer, "Root") ?? throw new FormatException("El tráiler no tiene /Root.");
        int size = IntIn(trailer, "Size") ?? throw new FormatException("El tráiler no tiene /Size.");
        string? id = IdIn(trailer);

        string catalog = ObjectDict(pdf, xref, root.Num);
        if (catalog.Contains("/Outlines", StringComparison.Ordinal)) throw new FormatException("El catálogo ya tiene índice.");
        var pagesRef = RefIn(catalog, "Pages") ?? throw new FormatException("El catálogo no tiene /Pages.");
        var pages = CollectPages(pdf, xref, pagesRef.Num);

        var tree = BuildTree(outline, pages.Count);
        int next = size;
        var objects = new List<(int Num, int Gen, string Body)>();

        // Índice
        int? outlineRoot = null;
        if (tree.Count > 0)
        {
            outlineRoot = next++;
            AssignNumbers(tree, ref next);
            objects.Add((outlineRoot.Value, 0,
                $"<</Type/Outlines/First {tree[0].Num} 0 R/Last {tree[^1].Num} 0 R/Count {tree.Count}>>"));
            AddItems(tree, outlineRoot.Value, pages, objects);
        }

        // Información del documento
        int? infoNum = null;
        var infoEntries = info.Where(kv => !string.IsNullOrEmpty(kv.Value) && IsName(kv.Key)).ToList();
        if (infoEntries.Count > 0)
        {
            infoNum = next++;
            var sb = new StringBuilder("<<");
            foreach (var (key, value) in infoEntries) sb.Append('/').Append(key).Append(' ').Append(TextString(value, key.EndsWith("Date", StringComparison.Ordinal)));
            sb.Append(">>");
            objects.Add((infoNum.Value, 0, sb.ToString()));
        }

        if (outlineRoot is null && infoNum is null) return null;

        if (outlineRoot is not null)
        {
            objects.Add((root.Num, root.Gen, "<<" + catalog + $"/Outlines {outlineRoot} 0 R>>"));
        }

        // Escritura: objetos, tabla xref y tráiler.
        // Se escribe solo la cola; las posiciones se cuentan desde el inicio del archivo completo.
        using var ms = new MemoryStream(4096);
        if (pdf[^1] != (byte)'\n' && pdf[^1] != (byte)'\r') ms.WriteByte((byte)'\n');
        long baseOffset = pdf.Length;
        var offsets = new SortedDictionary<int, (long Offset, int Gen)>();
        foreach (var (num, gen, body) in objects)
        {
            offsets[num] = (baseOffset + ms.Position, gen);
            Write(ms, $"{num} {gen} obj\n{body}\nendobj\n");
        }

        long xrefPos = baseOffset + ms.Position;
        var x = new StringBuilder("xref\n");
        var nums = offsets.Keys.ToList();
        for (int i = 0; i < nums.Count;)
        {
            int j = i;
            while (j + 1 < nums.Count && nums[j + 1] == nums[j] + 1) j++;
            x.Append(CultureInfo.InvariantCulture, $"{nums[i]} {j - i + 1}\n");
            for (int k = i; k <= j; k++)
            {
                var (offset, gen) = offsets[nums[k]];
                x.Append(CultureInfo.InvariantCulture, $"{offset:D10} {gen:D5} n \n");
            }
            i = j + 1;
        }
        x.Append(CultureInfo.InvariantCulture, $"trailer\n<</Size {next}/Root {root.Num} {root.Gen} R");
        var oldInfo = RefIn(trailer, "Info");
        if (infoNum is not null) x.Append(CultureInfo.InvariantCulture, $"/Info {infoNum} 0 R");
        else if (oldInfo is not null) x.Append(CultureInfo.InvariantCulture, $"/Info {oldInfo.Value.Num} {oldInfo.Value.Gen} R");
        x.Append(CultureInfo.InvariantCulture, $"/Prev {startXref}");
        if (id is not null) x.Append("/ID").Append(id);
        x.Append(CultureInfo.InvariantCulture, $">>\nstartxref\n{xrefPos}\n%%EOF\n");
        Write(ms, x.ToString());
        return ms.ToArray();
    }

    /// <summary>
    /// Vacía en su lugar el diccionario de información (/Info) de un PDF recién guardado por PDFium (que anota
    /// «PDFium» y la fecha): el contenido se reemplaza por espacios del mismo largo, así la tabla de referencias
    /// sigue siendo válida. Devuelve una copia; lanza <see cref="FormatException"/> si la estructura no es la esperada.
    /// </summary>
    public static byte[] BlankInfo(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        var xref = ReadXref(pdf, out _, out string trailer);
        if (RefIn(trailer, "Info") is not { } info) return (byte[])pdf.Clone();
        if (!xref.TryGetValue(info.Num, out var entry)) throw new FormatException("/Info no está en la tabla.");
        int start = (int)entry.Offset;
        string text = Latin1.GetString(pdf, start, Math.Min(pdf.Length - start, 64 * 1024));
        var header = ObjHeaderRegex().Match(text);
        if (!header.Success || header.Index != 0) throw new FormatException("Cabecera de /Info inesperada.");
        int open = text.IndexOf("<<", header.Length, StringComparison.Ordinal);
        if (open < 0) throw new FormatException("/Info no es un diccionario.");
        int close = MatchDict(text, open);
        var copy = (byte[])pdf.Clone();
        for (int i = start + open + 2; i < start + close; i++) copy[i] = (byte)' ';
        return copy;
    }

    /// <summary>
    /// Comprueba que el último tráiler apunte a un catálogo que existe con ese número y generación. PDFium, al
    /// guardar de forma incremental un PDF cuyo catálogo tiene generación distinta de 0, escribe «/Root n 0 R»:
    /// Edge lo tolera, pero lectores estrictos (como qpdf o Acrobat en algunos casos) no encuentran el catálogo.
    /// </summary>
    public static bool RootLooksValid(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        return RootLooksValid((ReadOnlySpan<byte>)pdf);
    }

    /// <inheritdoc cref="RootLooksValid(byte[])"/>
    public static bool RootLooksValid(ReadOnlySpan<byte> pdf)
    {
        int tailStart = Math.Max(0, pdf.Length - 1024);
        string tail = Latin1.GetString(pdf[tailStart..]);
        int sx = tail.LastIndexOf("startxref", StringComparison.Ordinal);
        var m = sx < 0 ? null : StartXrefRegex().Match(tail, sx);
        if (m is not { Success: true }) return false;
        long offset = long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);

        (int Num, int Gen)? root = null;
        var latest = new Dictionary<int, (int Gen, bool InUse)>();
        var rootGens = new HashSet<int>();
        var visited = new HashSet<long>();
        // Se recorre la cadena de tablas clásicas (/Prev): la entrada más reciente de cada objeto manda.
        while (offset > 0 && offset < pdf.Length && visited.Add(offset) && visited.Count < 64)
        {
            int len = (int)Math.Min(pdf.Length - offset, 16L * 1024 * 1024);
            string text = Latin1.GetString(pdf.Slice((int)offset, len));
            if (!text.StartsWith("xref", StringComparison.Ordinal)) return true; // tabla en flujo: no se comprueba así
            int t = text.IndexOf("trailer", StringComparison.Ordinal);
            if (t < 0) return false;
            int tEnd = text.IndexOf("startxref", t, StringComparison.Ordinal);
            string trailer = tEnd < 0 ? text[t..] : text[t..tEnd];
            root ??= RefIn(trailer, "Root");

            int current = -1, remaining = 0;
            foreach (string line in text[4..t].Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (remaining == 0)
                {
                    if (parts.Length != 2 || !int.TryParse(parts[0], out current) || !int.TryParse(parts[1], out remaining)) return false;
                    continue;
                }
                if (parts.Length == 3 && int.TryParse(parts[1], out int gen))
                {
                    if (!latest.ContainsKey(current)) latest[current] = (gen, parts[2] == "n");
                    if (root is { } rr && rr.Num == current && parts[2] == "n") rootGens.Add(gen);
                }
                current++;
                remaining--;
            }
            offset = IntIn(trailer, "Prev") ?? 0;
        }
        // Además, el catálogo no debe aparecer con otra generación en revisiones anteriores: PDFium lo reescribe con
        // generación 0 aunque antes fuera 1, y lectores como qpdf no lo encuentran.
        return root is { } r && latest.TryGetValue(r.Num, out var e) && e.InUse && e.Gen == r.Gen && rootGens.Count <= 1;
    }

    // ---------------------------------------------------------------- Árbol del índice

    private sealed class Node(string title, int target)
    {
        public string Title { get; } = title;
        public int Target { get; } = target;
        public List<Node> Children { get; } = [];
        public int Num { get; set; }

        public int Descendants => Children.Count + Children.Sum(c => c.Descendants);
    }

    private static List<Node> BuildTree(IReadOnlyList<OutlineNode> flat, int pageCount)
    {
        var roots = new List<Node>();
        var stack = new List<(Node Node, int Level)>();
        foreach (var item in flat)
        {
            int target = item.TargetPage >= 0 && item.TargetPage < pageCount ? item.TargetPage : -1;
            var node = new Node(item.Title, target);
            while (stack.Count > 0 && stack[^1].Level >= item.Level) stack.RemoveAt(stack.Count - 1);
            if (stack.Count == 0) roots.Add(node);
            else stack[^1].Node.Children.Add(node);
            stack.Add((node, item.Level));
        }
        return Prune(roots);
    }

    /// <summary>Quita entradas que apuntan a páginas eliminadas, salvo que tengan hijos que sigan existiendo.</summary>
    private static List<Node> Prune(List<Node> nodes)
    {
        var kept = new List<Node>();
        foreach (var n in nodes)
        {
            var children = Prune(n.Children);
            n.Children.Clear();
            n.Children.AddRange(children);
            if (n.Target >= 0 || n.Children.Count > 0) kept.Add(n);
        }
        return kept;
    }

    private static void AssignNumbers(List<Node> nodes, ref int next)
    {
        foreach (var n in nodes)
        {
            n.Num = next++;
            AssignNumbers(n.Children, ref next);
        }
    }

    private static void AddItems(List<Node> nodes, int parent, List<(int Num, int Gen)> pages, List<(int, int, string)> objects)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            var n = nodes[i];
            var sb = new StringBuilder("<</Title ").Append(TextString(n.Title, false));
            sb.Append(CultureInfo.InvariantCulture, $"/Parent {parent} 0 R");
            if (i > 0) sb.Append(CultureInfo.InvariantCulture, $"/Prev {nodes[i - 1].Num} 0 R");
            if (i + 1 < nodes.Count) sb.Append(CultureInfo.InvariantCulture, $"/Next {nodes[i + 1].Num} 0 R");
            if (n.Children.Count > 0)
            {
                // Las entradas con hijos quedan cerradas (Count negativo), como en la mayoría de los lectores.
                sb.Append(CultureInfo.InvariantCulture, $"/First {n.Children[0].Num} 0 R/Last {n.Children[^1].Num} 0 R/Count -{n.Descendants}");
            }
            if (n.Target >= 0)
            {
                var (num, gen) = pages[n.Target];
                sb.Append(CultureInfo.InvariantCulture, $"/Dest[{num} {gen} R/XYZ null null null]");
            }
            sb.Append(">>");
            objects.Add((n.Num, 0, sb.ToString()));
            AddItems(n.Children, n.Num, pages, objects);
        }
    }

    // ---------------------------------------------------------------- Lectura mínima

    private static Dictionary<int, (long Offset, int Gen)> ReadXref(ReadOnlySpan<byte> pdf, out long startXref, out string trailer)
    {
        int tailStart = Math.Max(0, pdf.Length - 1024);
        string tail = Latin1.GetString(pdf[tailStart..]);
        int sx = tail.LastIndexOf("startxref", StringComparison.Ordinal);
        if (sx < 0) throw new FormatException("Falta startxref.");
        var m = StartXrefRegex().Match(tail, sx);
        if (!m.Success) throw new FormatException("startxref ilegible.");
        startXref = long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        if (startXref <= 0 || startXref >= pdf.Length - 4) throw new FormatException("startxref fuera del archivo.");

        int len = (int)Math.Min(pdf.Length - startXref, 64L * 1024 * 1024);
        string text = Latin1.GetString(pdf.Slice((int)startXref, len));
        if (!text.StartsWith("xref", StringComparison.Ordinal)) throw new FormatException("Tabla de referencias no clásica.");
        int t = text.IndexOf("trailer", StringComparison.Ordinal);
        if (t < 0) throw new FormatException("Falta el tráiler.");
        int tEnd = text.IndexOf("startxref", t, StringComparison.Ordinal);
        trailer = tEnd < 0 ? text[t..] : text[t..tEnd];
        if (trailer.Contains("/Prev", StringComparison.Ordinal) || trailer.Contains("/XRefStm", StringComparison.Ordinal))
        {
            throw new FormatException("El PDF ya tiene actualizaciones incrementales.");
        }

        var map = new Dictionary<int, (long, int)>();
        var lines = text[4..t].Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int current = -1, remaining = 0;
        foreach (string line in lines)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (remaining == 0)
            {
                if (parts.Length != 2) throw new FormatException("Subsección xref ilegible.");
                current = int.Parse(parts[0], CultureInfo.InvariantCulture);
                remaining = int.Parse(parts[1], CultureInfo.InvariantCulture);
                if (current < 0 || remaining < 0 || remaining > 10_000_000) throw new FormatException("Subsección xref fuera de rango.");
                continue;
            }
            if (parts.Length != 3) throw new FormatException("Entrada xref ilegible.");
            if (parts[2] == "n")
            {
                long offset = long.Parse(parts[0], CultureInfo.InvariantCulture);
                if (offset <= 0 || offset >= pdf.Length) throw new FormatException("Desplazamiento fuera del archivo.");
                map[current] = (offset, int.Parse(parts[1], CultureInfo.InvariantCulture));
            }
            current++;
            remaining--;
        }
        return map;
    }

    /// <summary>Contenido (sin los delimitadores «&lt;&lt;» y «&gt;&gt;») del diccionario del objeto indicado.</summary>
    private static string ObjectDict(ReadOnlySpan<byte> pdf, Dictionary<int, (long Offset, int Gen)> xref, int num)
    {
        if (!xref.TryGetValue(num, out var entry)) throw new FormatException($"El objeto {num} no está en la tabla.");
        int start = (int)entry.Offset;
        int len = Math.Min(pdf.Length - start, 1024 * 1024);
        string text = Latin1.GetString(pdf.Slice(start, len));
        var header = ObjHeaderRegex().Match(text);
        if (!header.Success || header.Index != 0 || int.Parse(header.Groups[1].Value, CultureInfo.InvariantCulture) != num)
        {
            throw new FormatException($"Cabecera del objeto {num} inesperada.");
        }
        int open = text.IndexOf("<<", header.Length, StringComparison.Ordinal);
        if (open < 0 || text[header.Length..open].Trim().Length > 0) throw new FormatException($"El objeto {num} no es un diccionario.");
        int close = MatchDict(text, open);
        return text[(open + 2)..close];
    }

    /// <summary>Posición del «&gt;&gt;» que cierra el diccionario que empieza en <paramref name="open"/>.</summary>
    private static int MatchDict(string s, int open)
    {
        int depth = 0;
        for (int i = open; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '%')
            {
                while (i < s.Length && s[i] != '\n' && s[i] != '\r') i++;
            }
            else if (c == '(')
            {
                int nest = 0;
                for (; i < s.Length; i++)
                {
                    if (s[i] == '\\') { i++; continue; }
                    if (s[i] == '(') nest++;
                    else if (s[i] == ')' && --nest == 0) break;
                }
            }
            else if (c == '<' && i + 1 < s.Length && s[i + 1] == '<') { depth++; i++; }
            else if (c == '<')
            {
                int end = s.IndexOf('>', i);
                if (end < 0) break;
                i = end;
            }
            else if (c == '>' && i + 1 < s.Length && s[i + 1] == '>')
            {
                if (--depth == 0) return i;
                i++;
            }
        }
        throw new FormatException("Diccionario sin cerrar.");
    }

    private static List<(int Num, int Gen)> CollectPages(ReadOnlySpan<byte> pdf, Dictionary<int, (long Offset, int Gen)> xref, int pagesNum)
    {
        var result = new List<(int, int)>();
        var seen = new HashSet<int>();
        Walk(pdf, xref, result, seen, pagesNum, xref.TryGetValue(pagesNum, out var e) ? e.Gen : 0, 0);
        if (result.Count == 0) throw new FormatException("El documento no tiene páginas.");
        return result;

        static void Walk(ReadOnlySpan<byte> pdf, Dictionary<int, (long Offset, int Gen)> xref, List<(int, int)> result, HashSet<int> seen,
            int num, int gen, int depth)
        {
            if (depth > 64 || !seen.Add(num)) throw new FormatException("Árbol de páginas inválido.");
            string dict = ObjectDict(pdf, xref, num);
            if (PagesTypeRegex().IsMatch(dict))
            {
                int k = dict.IndexOf("/Kids", StringComparison.Ordinal);
                int a = k < 0 ? -1 : dict.IndexOf('[', k);
                int b = a < 0 ? -1 : dict.IndexOf(']', a);
                if (b < 0) throw new FormatException("Nodo de páginas sin /Kids.");
                foreach (Match m in RefRegex().Matches(dict[(a + 1)..b]))
                {
                    Walk(pdf, xref, result, seen, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
                        int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), depth + 1);
                }
            }
            else
            {
                result.Add((num, gen));
            }
        }
    }

    private static (int Num, int Gen)? RefIn(string dict, string key)
    {
        var m = Regex.Match(dict, "/" + key + @"\s+(\d+)\s+(\d+)\s+R", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return m.Success ? (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) : null;
    }

    private static int? IntIn(string dict, string key)
    {
        var m = Regex.Match(dict, "/" + key + @"\s+(\d+)(?![\d\s]*R)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    private static string? IdIn(string trailer)
    {
        var m = IdRegex().Match(trailer);
        return m.Success ? m.Groups[1].Value : null;
    }

    // ---------------------------------------------------------------- Escritura

    private static bool IsName(string key) => key.Length is > 0 and < 64 && key.All(char.IsAsciiLetterOrDigit);

    /// <summary>Cadena de texto PDF: fechas en ASCII literal; el resto en UTF-16BE con BOM, en hexadecimal (sin escapes que fallen).</summary>
    private static string TextString(string value, bool isDate)
    {
        if (value.Length > 4096) value = value[..4096];
        if (isDate && value.All(c => c is >= ' ' and <= '~' and not '(' and not ')' and not '\\'))
        {
            return "(" + value + ")";
        }
        var bytes = Encoding.BigEndianUnicode.GetBytes(value);
        return "<FEFF" + Convert.ToHexString(bytes) + ">";
    }

    private static void Write(Stream s, string text) => s.Write(Latin1.GetBytes(text));

    [GeneratedRegex(@"startxref\s+(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex StartXrefRegex();

    [GeneratedRegex(@"^(\d+)\s+(\d+)\s+obj\s*", RegexOptions.CultureInvariant)]
    private static partial Regex ObjHeaderRegex();

    [GeneratedRegex(@"(\d+)\s+(\d+)\s+R", RegexOptions.CultureInvariant)]
    private static partial Regex RefRegex();

    [GeneratedRegex(@"/Type\s*/Pages(?![A-Za-z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex PagesTypeRegex();

    [GeneratedRegex(@"/ID\s*(\[\s*<[0-9A-Fa-f]*>\s*<[0-9A-Fa-f]*>\s*\])", RegexOptions.CultureInvariant)]
    private static partial Regex IdRegex();
}
