using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace ThorPdf.Core.Pdf;

/// <summary>
/// Al guardar agregando al final, PDFium vuelve a escribir todos los objetos que tuvo que leer, aunque no hayan cambiado: después de ver veinte páginas
/// con fotos, una sola nota sumaba 14 MB. Aquí se quitan de lo agregado los objetos que ya están, idénticos, en el original.
/// El original no se toca nunca. Ante cualquier duda el objeto se conserva, y si la estructura no es la esperada no se cambia nada.
/// </summary>
public static partial class IncrementalTrim
{
    private const int MaxTables = 256, MaxDepth = 64, MaxTable = 64 * 1024 * 1024, MaxText = 16 * 1024 * 1024;

    /// <summary>
    /// Con más objetos que estos solo se miran los que pesan. En un documento de miles de páginas casi todos son diccionarios de 200 bytes:
    /// compararlos ahorraba 3 MB de 100, pero sumaba medio segundo al primer guardado. Y si entre los que pesan no hay ni 1 MB, no se hace nada.
    /// </summary>
    private const int FewObjects = 1_500, Heavy = 2 * 1024, WorthIt = 1024 * 1024;

    /// <summary>
    /// Compacta <paramref name="pdf"/> en su lugar. <paramref name="original"/> es el largo del documento de partida, con el que empieza.
    /// </summary>
    /// <returns>El largo nuevo; el mismo si no había nada que quitar o no se entendió.</returns>
    public static int Trim(Span<byte> pdf, long original)
    {
        try
        {
            return original > 0 && original < pdf.Length && Plan(pdf, (int)original) is { } plan ? Apply(pdf, plan) : pdf.Length;
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            return pdf.Length; // Apply no lanza: hasta aquí no se cambió nada
        }
    }

    internal static bool IsUnreadable(Exception ex) => ex is FormatException or OverflowException or InvalidDataException or IOException;

    /// <param name="Moves">Tramos que se conservan, en orden: dónde están, dónde quedan y cuánto miden.</param>
    /// <param name="Tail">La tabla de referencias nueva, que va a continuación.</param>
    private sealed record TrimPlan(List<(int From, int To, int Length)> Moves, int End, byte[] Tail);

    private static int Apply(Span<byte> pdf, TrimPlan plan)
    {
        foreach (var (from, to, length) in plan.Moves) pdf.Slice(from, length).CopyTo(pdf[to..]); // siempre hacia atrás
        plan.Tail.CopyTo(pdf[plan.End..]);
        return plan.End + plan.Tail.Length;
    }

    private static TrimPlan? Plan(ReadOnlySpan<byte> pdf, int original)
    {
        int start = StartXref(pdf);
        if (start < original) return null;
        var added = ReadTable(pdf, start);
        if (added.Previous is not { } previous || previous >= original || added.Encrypted) return null;
        var old = new List<Table>();
        var seen = new HashSet<int>();
        for (int? at = previous; at is { } offset;)
        {
            if (offset <= 0 || offset >= original || old.Count == MaxTables || !seen.Add(offset)) return null;
            var table = ReadTable(pdf[..original], offset);
            if (table.Encrypted) return null;
            old.Add(table);
            at = table.Previous;
        }

        // Lo agregado, en el orden en que está escrito. La tabla en flujo se cuenta a sí misma: se vuelve a hacer aparte.
        var entries = new List<(int Number, Entry Entry)>();
        var kept = new List<(int Number, Entry Entry)>();
        for (int section = 0; section < added.Sections.Count; section++)
        {
            var (first, count) = added.Sections[section];
            for (int i = 0; i < count; i++)
            {
                var entry = added.Row(pdf, section, i);
                if (entry.Kind == EntryKind.Free) { kept.Add((first + i, entry)); continue; } // lo eliminado, tal cual
                if (entry.Kind != EntryKind.InUse || entry.Offset < original || entry.Offset > start) return null;
                if (entry.Offset == start) { if (!added.IsStream) return null; continue; }
                entries.Add((first + i, entry));
            }
        }
        if (entries.Count == 0) return null;
        entries.Sort((a, b) => a.Entry.Offset.CompareTo(b.Entry.Offset));

        int Length(int i) => (i + 1 < entries.Count ? entries[i + 1].Entry.Offset : start) - entries[i].Entry.Offset;
        if (entries.Count > FewObjects && Enumerable.Range(0, entries.Count).Sum(i => Length(i) >= Heavy ? (long)Length(i) : 0) < WorthIt) return null;

        var unused = entries.Count <= FewObjects ? Unused(pdf, original, old, added, entries, start) : [];
        var moves = new List<(int From, int To, int Length)>();
        int target = entries[0].Entry.Offset;
        if (pdf[original..target].TrimStart(" \t\r\n"u8).Length > 0) return null; // hay algo más que objetos
        for (int i = 0; i < entries.Count; i++)
        {
            var (number, entry) = entries[i];
            int from = entry.Offset, length = Length(i);
            if (length <= 0) return null;
            if (unused.Contains(number)) continue;
            if ((entries.Count <= FewObjects || length >= Heavy) && Unchanged(pdf, original, old, added, number, entry, length)) continue;
            moves.Add((from, target, length));
            kept.Add((number, entry with { Offset = target }));
            target += length;
        }
        if (moves.Count == entries.Count || moves.Count == 0) return null;
        kept.Sort((a, b) => a.Number.CompareTo(b.Number));
        byte[] tail = added.IsStream ? StreamTail(pdf, start, added, kept, target) : ClassicTail(pdf, start, kept, target, Math.Max(Number(old[0].Dictionary, "Size") ?? 0, kept[^1].Number + 1));
        return target + (long)tail.Length < pdf.Length ? new TrimPlan(moves, target, tail) : null;
    }

    /// <summary>El objeto agregado ya está, igual, en el original, y es el que vale allí.</summary>
    private static bool Unchanged(ReadOnlySpan<byte> pdf, int original, List<Table> old, Table added, int number, Entry entry, int length)
    {
        if (Latest(pdf[..original], old, number) is not { Kind: EntryKind.InUse } before || before.Generation != entry.Generation) return false;
        try
        {
            var a = ReadObject(pdf[..original], before.Offset, number, before.Generation, pdf[..original], old);
            var b = ReadObject(pdf[..(entry.Offset + length)], entry.Offset, number, entry.Generation, pdf, [added, .. old]);
            if (!pdf[b.End..(entry.Offset + length)].Trim(" \t\r\n"u8).IsEmpty || a.Data.Equals(default) != b.Data.Equals(default)) return false;
            if (a.Value == b.Value) return pdf[a.Data].SequenceEqual(pdf[b.Data]);
            // Lo que venía sin comprimir, PDFium lo escribe comprimido.
            return !a.Value.Contains("/Filter ", StringComparison.Ordinal) && a.Value == b.Value.Replace("/Filter /FlateDecode", "", StringComparison.Ordinal) &&
                   InflatesTo(pdf[b.Data], pdf[a.Data]);
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            return false; // no se entiende: se conserva
        }
    }

    /// <summary>
    /// Objetos nuevos a los que nada lleva. PDFium los escribe igual: al cambiar un cuadro de texto quedaría, sin verse, el dibujo de lo que decía antes.
    /// Un objeto del original no puede apuntar a uno nuevo, así que basta con seguir los enlaces de lo agregado. Si algo no se entiende, no se quita ninguno.
    /// </summary>
    private static HashSet<int> Unused(ReadOnlySpan<byte> pdf, int original, List<Table> old, Table added, List<(int Number, Entry Entry)> entries, int start)
    {
        var fresh = new Dictionary<int, List<int>>();
        var pending = new Stack<int>();
        try
        {
            foreach (var (_, value) in added.Dictionary) Links(value, pending.Push);
            for (int i = 0; i < entries.Count; i++)
            {
                var (number, entry) = entries[i];
                int end = i + 1 < entries.Count ? entries[i + 1].Entry.Offset : start;
                var (value, _, _) = ReadObject(pdf[..end], entry.Offset, number, entry.Generation, pdf, [added, .. old], directLength: true);
                if (Latest(pdf[..original], old, number) is { Kind: not EntryKind.Free })
                {
                    Links(value, pending.Push);
                    continue;
                }
                var links = new List<int>();
                Links(value, links.Add);
                if (!fresh.TryAdd(number, links)) return [];
            }
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            return [];
        }
        var unused = fresh.Keys.ToHashSet();
        while (pending.TryPop(out int number))
        {
            if (!unused.Remove(number)) continue;
            foreach (int link in fresh[number]) pending.Push(link);
        }
        return unused;
    }

    /// <summary>Los objetos a los que apunta un valor. Uno que solo lo parece (dentro de un texto) también cuenta: el error es hacia conservar.</summary>
    private static void Links(string value, Action<int> found)
    {
        foreach (Match m in Reference().Matches(value)) found(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
    }

    [GeneratedRegex(@"/Size\s+\d+", RegexOptions.CultureInvariant)]
    private static partial Regex Total();

    [GeneratedRegex(@"(\d{1,9})\s+\d{1,5}\s+R", RegexOptions.CultureInvariant)]
    private static partial Regex Reference();

    private static bool InflatesTo(ReadOnlySpan<byte> data, ReadOnlySpan<byte> expected)
    {
        using var zlib = new ZLibStream(new MemoryStream(data.ToArray()), CompressionMode.Decompress);
        byte[] block = new byte[64 * 1024];
        for (int n; (n = zlib.Read(block)) > 0; expected = expected[n..])
        {
            if (!expected.StartsWith(block.AsSpan(0, n))) return false;
        }
        return expected.IsEmpty;
    }

    private static Entry? Latest(ReadOnlySpan<byte> pdf, List<Table> tables, int number)
    {
        foreach (var table in tables)
        {
            if (table.Find(pdf, number) is { } entry) return entry;
        }
        return null;
    }

    // ---------------------------------------------------------------- Escribir la tabla

    private static IEnumerable<(int First, int Count)> Runs(List<(int Number, Entry Entry)> kept)
    {
        for (int i = 0; i < kept.Count;)
        {
            int j = i + 1;
            while (j < kept.Count && kept[j].Number == kept[j - 1].Number + 1) j++;
            yield return (i, j - i);
            i = j;
        }
    }

    private static byte[] ClassicTail(ReadOnlySpan<byte> pdf, int start, List<(int Number, Entry Entry)> kept, int target, int size)
    {
        int trailer = pdf[start..].IndexOf("trailer"u8), end = pdf[start..].LastIndexOf("startxref"u8);
        if (trailer < 0 || end < trailer) throw new FormatException();
        var text = new StringBuilder("xref\r\n");
        foreach (var (first, count) in Runs(kept))
        {
            text.Append(CultureInfo.InvariantCulture, $"{kept[first].Number} {count}\r\n");
            foreach (var (_, entry) in kept.Skip(first).Take(count))
            {
                text.Append(CultureInfo.InvariantCulture, $"{entry.Offset:D10} {entry.Generation:D5} {(entry.Kind == EntryKind.Free ? 'f' : 'n')}\r\n");
            }
        }
        // Si se quitó el último objeto, el total que anotó PDFium ya no calza: qpdf lo delata.
        string rest = Encoding.Latin1.GetString(pdf[(start + trailer)..(start + end)]);
        text.Append(Total().Count(rest) == 1 ? Total().Replace(rest, $"/Size {size.ToString(CultureInfo.InvariantCulture)}") : rest);
        text.Append(CultureInfo.InvariantCulture, $"startxref\r\n{target}\r\n%%EOF\r\n");
        return Encoding.Latin1.GetBytes(text.ToString());
    }

    private static byte[] StreamTail(ReadOnlySpan<byte> pdf, int start, Table table, List<(int Number, Entry Entry)> kept, int target)
    {
        kept = [.. kept, (table.Number, new Entry(EntryKind.InUse, target, 0))];
        kept.Sort((a, b) => a.Number.CompareTo(b.Number));
        // Las claves de la tabla que escribió PDFium, menos las que describen sus datos.
        var dictionary = new StringBuilder();
        foreach (var (key, value) in table.Dictionary)
        {
            if (key is not ("Type" or "Length" or "Index" or "W" or "Filter" or "DecodeParms")) dictionary.Append('/').Append(key).Append(' ').Append(value);
        }
        var index = new StringBuilder();
        foreach (var (first, count) in Runs(kept)) index.Append(CultureInfo.InvariantCulture, $"{kept[first].Number} {count} ");
        byte[] rows = new byte[kept.Count * 7];
        for (int i = 0; i < kept.Count; i++)
        {
            var (kind, offset, generation) = kept[i].Entry;
            rows[i * 7] = (byte)(kind == EntryKind.Free ? 0 : 1);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(rows.AsSpan(i * 7 + 1), offset);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(rows.AsSpan(i * 7 + 5), checked((ushort)generation));
        }
        return
        [
            .. Encoding.Latin1.GetBytes($"{table.Number} 0 obj\n<</Type/XRef/W[1 4 2]/Index[{index.ToString().TrimEnd()}]/Length {rows.Length}{dictionary}>>\nstream\n"),
            .. rows,
            .. Encoding.Latin1.GetBytes($"\nendstream\nendobj\nstartxref\n{target.ToString(CultureInfo.InvariantCulture)}\n%%EOF\n"),
        ];
    }

    // ---------------------------------------------------------------- Leer las tablas

    internal enum EntryKind { Free, InUse, Compressed }

    internal readonly record struct Entry(EntryKind Kind, int Offset, int Generation);

    internal sealed class Table
    {
        public List<(int First, int Count)> Sections { get; } = [];
        public List<int> Positions { get; } = [];
        public byte[]? Rows { get; init; }
        public int[] Widths { get; init; } = [];
        public int Number { get; init; }
        public List<KeyValuePair<string, string>> Dictionary { get; init; } = [];
        public int? Previous { get; init; }
        public bool Encrypted { get; init; }
        public bool IsStream => Rows is not null;

        public Entry? Find(ReadOnlySpan<byte> pdf, int number)
        {
            for (int s = 0; s < Sections.Count; s++)
            {
                var (first, count) = Sections[s];
                if (number >= first && number < first + count) return Row(pdf, s, number - first);
            }
            return null;
        }

        /// <summary>Se va directo a la fila: un documento puede tener cientos de miles.</summary>
        public Entry Row(ReadOnlySpan<byte> pdf, int section, int index)
        {
            if (Rows is null)
            {
                var line = pdf.Slice(Positions[section] + index * 20, 20);
                if (line[10] != ' ' || line[16] != ' ' || line[17] is not ((byte)'n' or (byte)'f') || !line[18..].Trim(" \r\n"u8).IsEmpty) throw new FormatException();
                return new Entry(line[17] == 'n' ? EntryKind.InUse : EntryKind.Free, Digits(line[..10]), Digits(line.Slice(11, 5)));
            }
            int width = Widths[0] + Widths[1] + Widths[2];
            var row = Rows.AsSpan(Positions[section] + index * width, width);
            long kind = Widths[0] == 0 ? 1 : Big(row[..Widths[0]]), offset = Big(row.Slice(Widths[0], Widths[1])), generation = Big(row[(Widths[0] + Widths[1])..]);
            return kind switch
            {
                0 => new Entry(EntryKind.Free, checked((int)offset), checked((int)generation)),
                1 => new Entry(EntryKind.InUse, checked((int)offset), checked((int)generation)),
                2 => new Entry(EntryKind.Compressed, 0, 0),
                _ => throw new FormatException(),
            };
        }
    }

    private static long Big(ReadOnlySpan<byte> bytes)
    {
        long value = 0;
        foreach (byte b in bytes) value = checked(value * 256 + b);
        return value;
    }

    private static int Digits(ReadOnlySpan<byte> text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : throw new FormatException();

    internal static int StartXref(ReadOnlySpan<byte> pdf)
    {
        int from = Math.Max(0, pdf.Length - 1024), at = pdf[from..].LastIndexOf("startxref"u8);
        if (at < 0) throw new FormatException();
        var reader = new Reader(pdf, from + at + "startxref".Length);
        return reader.Integer();
    }

    internal static Table ReadTable(ReadOnlySpan<byte> pdf, int offset)
    {
        if (offset <= 0 || offset >= pdf.Length) throw new FormatException();
        return pdf[offset..].StartsWith("xref"u8) ? ReadClassic(pdf, offset) : ReadStream(pdf, offset);
    }

    private static Table ReadClassic(ReadOnlySpan<byte> pdf, int offset)
    {
        var reader = new Reader(pdf, offset + 4);
        var sections = new List<(int, int)>();
        var positions = new List<int>();
        while (!reader.Word("trailer"u8))
        {
            int first = reader.Integer(), count = reader.Integer();
            if (sections.Count > 1_000_000) throw new FormatException();
            reader.SkipSpace();
            if (count > (pdf.Length - reader.Position) / 20) throw new FormatException();
            _ = checked(first + count);
            sections.Add((first, count));
            positions.Add(reader.Position);
            reader.Position += count * 20;
        }
        var trailer = reader.Dictionary();
        if (Value(trailer, "XRefStm") is not null) throw new FormatException(); // las dos clases a la vez: no se toca
        var table = new Table { Previous = Number(trailer, "Prev"), Encrypted = Value(trailer, "Encrypt") is not null, Dictionary = trailer };
        table.Sections.AddRange(sections);
        table.Positions.AddRange(positions);
        return table;
    }

    private static Table ReadStream(ReadOnlySpan<byte> pdf, int offset)
    {
        var reader = new Reader(pdf, offset);
        int number = reader.Integer();
        if (reader.Integer() != 0 || !reader.Word("obj"u8)) throw new FormatException();
        var dictionary = reader.Dictionary();
        if (Value(dictionary, "Type") != "/XRef") throw new FormatException();
        var data = pdf[reader.Stream(Number(dictionary, "Length") ?? throw new FormatException())];
        int[] widths = Integers(Value(dictionary, "W"));
        if (widths.Length != 3 || widths.Any(w => w > 8) || widths[1] == 0) throw new FormatException();
        int[] index = Value(dictionary, "Index") is { } listed ? Integers(listed) : [0, Number(dictionary, "Size") ?? throw new FormatException()];
        if (index.Length % 2 != 0) throw new FormatException();
        byte[] rows = Value(dictionary, "Filter") switch
        {
            null => data.ToArray(),
            "/FlateDecode" or "[/FlateDecode]" => Unpredict(Inflate(data), Value(dictionary, "DecodeParms"), widths.Sum()),
            _ => throw new FormatException(),
        };
        var table = new Table
        {
            Rows = rows, Widths = widths, Number = number, Dictionary = dictionary, Previous = Number(dictionary, "Prev"), Encrypted = Value(dictionary, "Encrypt") is not null,
        };
        int position = 0;
        for (int i = 0; i < index.Length; i += 2)
        {
            _ = checked(index[i] + index[i + 1]);
            table.Sections.Add((index[i], index[i + 1]));
            table.Positions.Add(position);
            position = checked(position + index[i + 1] * widths.Sum());
        }
        if (position > rows.Length) throw new FormatException();
        return table;
    }

    internal static byte[] Inflate(ReadOnlySpan<byte> data)
    {
        using var zlib = new ZLibStream(new MemoryStream(data.ToArray()), CompressionMode.Decompress);
        using var result = new MemoryStream();
        byte[] block = new byte[64 * 1024];
        for (int n; (n = zlib.Read(block)) > 0;)
        {
            if (result.Length + n > MaxTable) throw new FormatException();
            result.Write(block, 0, n);
        }
        return result.ToArray();
    }

    /// <summary>Deshace el predictor PNG, que es como se guardan casi todas estas tablas.</summary>
    internal static byte[] Unpredict(byte[] data, string? parameters, int width)
    {
        if (parameters is null) return data;
        var reader = new Reader(Encoding.Latin1.GetBytes(parameters), 0);
        var values = reader.Dictionary();
        int predictor = Number(values, "Predictor") ?? 1;
        if (predictor == 1) return data;
        if (predictor < 10 || (Number(values, "Columns") ?? 1) != width || (Number(values, "Colors") ?? 1) != 1 || (Number(values, "BitsPerComponent") ?? 8) != 8 ||
            data.Length % (width + 1) != 0) throw new FormatException();
        byte[] rows = new byte[data.Length / (width + 1) * width];
        for (int r = 0; r < rows.Length / width; r++)
        {
            int kind = data[r * (width + 1)];
            for (int c = 0; c < width; c++)
            {
                int left = c > 0 ? rows[r * width + c - 1] : 0, up = r > 0 ? rows[(r - 1) * width + c] : 0, corner = c > 0 && r > 0 ? rows[(r - 1) * width + c - 1] : 0;
                int add = kind switch { 0 => 0, 1 => left, 2 => up, 3 => (left + up) / 2, 4 => Paeth(left, up, corner), _ => throw new FormatException() };
                rows[r * width + c] = (byte)(data[r * (width + 1) + 1 + c] + add);
            }
        }
        return rows;

        static int Paeth(int a, int b, int c)
        {
            int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }
    }

    // ---------------------------------------------------------------- Leer los objetos

    internal static string? Value(List<KeyValuePair<string, string>> dictionary, string key)
    {
        foreach (var (name, value) in dictionary)
        {
            if (name == key) return value;
        }
        return null;
    }

    internal static int? Number(List<KeyValuePair<string, string>> dictionary, string key) =>
        Value(dictionary, key) is not { } text ? null : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : throw new FormatException();

    private static int[] Integers(string? list) => list is { Length: > 2 } && list[0] == '['
        ? [.. list[1..^1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => int.Parse(n, NumberStyles.None, CultureInfo.InvariantCulture))]
        : throw new FormatException();

    /// <summary>El valor de un objeto en una forma única (claves ordenadas, sin /Length) y dónde están sus datos, si es un flujo.</summary>
    /// <param name="all">Todo lo que alcanzan <paramref name="tables"/>: el largo de un flujo puede estar en otro objeto.</param>
    internal static (string Value, Range Data, int End) ReadObject(ReadOnlySpan<byte> pdf, int offset, int number, int generation, ReadOnlySpan<byte> all, List<Table> tables,
        bool directLength = false)
    {
        var reader = new Reader(pdf, offset);
        if (reader.Integer() != number || reader.Integer() != generation || !reader.Word("obj"u8)) throw new FormatException();
        reader.SkipSpace();
        if (!pdf[reader.Position..].StartsWith("<<"u8))
        {
            string value = reader.Value();
            return reader.Word("endobj"u8) ? (value, default, reader.Position) : throw new FormatException();
        }
        var dictionary = reader.Dictionary();
        if (reader.Word("endobj"u8)) return (Reader.Join(dictionary), default, reader.Position);
        string length = Value(dictionary, "Length") ?? throw new FormatException();
        if (length.EndsWith('R'))
        {
            if (directLength) throw new FormatException(); // el largo aparte es otro enlace, y aquí no se ve
            string[] parts = length.Split(' ');
            int other = int.Parse(parts[0], CultureInfo.InvariantCulture);
            if (Latest(all, tables, other) is not { Kind: EntryKind.InUse } place) throw new FormatException();
            var at = new Reader(all, place.Offset);
            if (at.Integer() != other || at.Integer() != place.Generation || !at.Word("obj"u8)) throw new FormatException();
            length = at.Value();
        }
        var data = reader.Stream(int.Parse(length, NumberStyles.None, CultureInfo.InvariantCulture));
        if (!reader.Word("endobj"u8)) throw new FormatException();
        dictionary.RemoveAll(e => e.Key == "Length");
        return (Reader.Join(dictionary), data, reader.Position);
    }

    /// <summary>Lector mínimo de la sintaxis PDF. Lanza <see cref="FormatException"/> ante todo lo que no reconoce.</summary>
    internal ref struct Reader(ReadOnlySpan<byte> pdf, int position)
    {
        private readonly ReadOnlySpan<byte> _pdf = pdf;
        private int _budget = MaxText;

        public int Position { get; set; } = position;

        private readonly int Peek(int ahead = 0) => Position + ahead < _pdf.Length ? _pdf[Position + ahead] : -1;

        private static bool IsSpace(int b) => b is 0 or 9 or 10 or 12 or 13 or 32;

        private static bool IsEnd(int b) => b < 0 || IsSpace(b) || b is '(' or ')' or '<' or '>' or '[' or ']' or '{' or '}' or '/' or '%';

        public void SkipSpace()
        {
            for (; ; Position++)
            {
                if (Peek() == '%') while (Peek() is not (-1 or 10 or 13)) Position++;
                if (!IsSpace(Peek())) return;
            }
        }

        public bool Word(ReadOnlySpan<byte> word)
        {
            SkipSpace();
            if (!_pdf[Math.Min(Position, _pdf.Length)..].StartsWith(word) || !IsEnd(Peek(word.Length))) return false;
            Position += word.Length;
            return true;
        }

        public int Integer()
        {
            SkipSpace();
            int from = Position;
            while (Peek() is >= '0' and <= '9') Position++;
            return Digits(_pdf[from..Position]);
        }

        /// <summary>Los datos de un flujo, con el cursor después de «endstream».</summary>
        public Range Stream(int length)
        {
            if (!Word("stream"u8)) throw new FormatException();
            if (Peek() == '\r') Position++;
            if (Peek() != '\n') throw new FormatException();
            int from = ++Position;
            if (length > _pdf.Length - from) throw new FormatException();
            Position = from + length;
            while (IsSpace(Peek())) Position++; // sin saltar comentarios: serían datos
            if (Position - from - length > 2 || !Word("endstream"u8)) throw new FormatException();
            return from..(from + length);
        }

        public static string Join(List<KeyValuePair<string, string>> dictionary) =>
            "<<" + string.Concat(dictionary.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"/{e.Key} {e.Value}")) + ">>";

        public List<KeyValuePair<string, string>> Dictionary(int depth = 0)
        {
            SkipSpace();
            if (Peek() != '<' || Peek(1) != '<' || depth > MaxDepth) throw new FormatException();
            Position += 2;
            var entries = new List<KeyValuePair<string, string>>();
            var names = new HashSet<string>();
            while (true)
            {
                SkipSpace();
                if (Peek() == '>' && Peek(1) == '>') { Position += 2; return entries; }
                if (Peek() != '/') throw new FormatException();
                string name = Name()[1..], value = Value(depth + 1);
                if (!names.Add(name)) throw new FormatException(); // cuál vale depende del lector
                if (value != "null") entries.Add(new(name, value));
            }
        }

        private string Name()
        {
            int from = Position++;
            while (!IsEnd(Peek())) Position++;
            Spend(Position - from);
            // Con «#xx» se escribe lo que no cabe en un nombre: se deja siempre de una sola forma.
            var text = new StringBuilder("/");
            for (int i = from + 1; i < Position; i++)
            {
                int b = _pdf[i];
                if (b == '#' && i + 2 < Position && Hex(_pdf[i + 1]) is >= 0 and var high && Hex(_pdf[i + 2]) is >= 0 and var low)
                {
                    b = high * 16 + low;
                    i += 2;
                }
                if (b is > 32 and < 127 && b != '#' && !IsEnd(b)) text.Append((char)b);
                else text.Append(CultureInfo.InvariantCulture, $"#{b:X2}");
            }
            return text.ToString();
        }

        private static int Hex(int b) => b switch { >= '0' and <= '9' => b - '0', >= 'a' and <= 'f' => b - 'a' + 10, >= 'A' and <= 'F' => b - 'A' + 10, _ => -1 };

        private void Spend(int bytes)
        {
            if ((_budget -= bytes) < 0) throw new FormatException();
        }

        public string Value(int depth = 0)
        {
            if (depth > MaxDepth) throw new FormatException();
            SkipSpace();
            switch (Peek())
            {
                case '/':
                    return Name();
                case '(':
                    return Text();
                case '<' when Peek(1) == '<':
                    return Join(Dictionary(depth));
                case '<':
                    return HexText();
                case '[':
                {
                    Position++;
                    var items = new StringBuilder("[");
                    for (SkipSpace(); Peek() != ']'; SkipSpace())
                    {
                        if (items.Length > 1) items.Append(' ');
                        items.Append(Value(depth + 1));
                    }
                    Position++;
                    return items.Append(']').ToString();
                }
            }
            int from = Position;
            while (!IsEnd(Peek())) Position++;
            Spend(Position - from + 1);
            string word = Encoding.Latin1.GetString(_pdf[from..Position]);
            if (word is "true" or "false" or "null") return word;
            if (!word.Contains('.') && int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int whole))
            {
                return whole >= 0 && word[0] != '+' && Reference() is { } generation ? $"{whole} {generation} R" : whole.ToString(CultureInfo.InvariantCulture);
            }
            // PDFium guarda los decimales con precisión simple: con esa se comparan.
            return word.Trim("+-0123456789.".ToCharArray()).Length == 0 && float.TryParse(word, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out float real)
                ? (real == 0 ? 0f : real).ToString("R", CultureInfo.InvariantCulture) + "d" : throw new FormatException();
        }

        /// <summary>Si lo que sigue completa una referencia («n g R»), su generación. Si no, el cursor queda donde estaba.</summary>
        private int? Reference()
        {
            int back = Position;
            SkipSpace();
            int from = Position;
            while (Peek() is >= '0' and <= '9') Position++;
            if (Position > from && Position - from <= 5 && IsSpace(Peek()))
            {
                int generation = Digits(_pdf[from..Position]);
                if (Word("R"u8)) return generation;
            }
            Position = back;
            return null;
        }

        private string Text()
        {
            var bytes = new List<byte>();
            int nested = 0;
            for (Position++; ; Position++)
            {
                int b = Peek();
                if (b < 0) throw new FormatException();
                if (b == ')' && nested-- == 0) { Position++; break; }
                if (b == '(') nested++;
                if (b == '\r')
                {
                    if (Peek(1) == '\n') Position++;
                    b = '\n';
                }
                else if (b == '\\')
                {
                    Position++;
                    b = Peek();
                    if (b is >= '0' and <= '7')
                    {
                        int octal = b - '0';
                        for (int i = 0; i < 2 && Peek(1) is >= '0' and <= '7'; i++) octal = octal * 8 + _pdf[++Position] - '0';
                        b = octal & 255;
                    }
                    else if (b is '\r' or '\n')
                    {
                        if (b == '\r' && Peek(1) == '\n') Position++;
                        continue; // renglón cortado: no es parte del texto
                    }
                    else
                    {
                        b = b switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'b' => '\b', 'f' => '\f', -1 => throw new FormatException(), _ => b };
                    }
                }
                bytes.Add((byte)b);
            }
            Spend(bytes.Count * 2 + 2);
            return $"({Convert.ToHexString(bytes.ToArray())})";
        }

        private string HexText()
        {
            var digits = new StringBuilder("(");
            for (Position++; Peek() != '>'; Position++)
            {
                int b = Peek();
                if (IsSpace(b)) continue;
                if (Hex(b) < 0) throw new FormatException();
                digits.Append(char.ToUpperInvariant((char)b));
            }
            Position++;
            Spend(digits.Length + 1);
            if (digits.Length % 2 == 0) digits.Append('0');
            return digits.Append(')').ToString();
        }
    }
}
