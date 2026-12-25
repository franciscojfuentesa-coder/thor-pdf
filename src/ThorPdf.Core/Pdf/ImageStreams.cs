using System.Globalization;
using System.IO.Compression;
using System.Text;
using static ThorPdf.Core.Pdf.IncrementalTrim;

namespace ThorPdf.Core.Pdf;

/// <summary>Una imagen (o la máscara de otra) dentro del archivo.</summary>
/// <param name="Data">Dónde están sus datos, tal como vienen guardados.</param>
public sealed record ImageStream(int Number, int Generation, IReadOnlyList<KeyValuePair<string, string>> Dictionary, Range Data)
{
    public string? this[string key] => Dictionary.FirstOrDefault(e => e.Key == key).Value;

    /// <summary>El objeto con su transparencia, o null.</summary>
    public int? Mask => this["SMask"] is { } link && link.EndsWith(" R", StringComparison.Ordinal) ? int.Parse(link.Split(' ')[0], CultureInfo.InvariantCulture) : null;

    /// <summary>Lo que dice de sus colores y su forma, sin la transparencia: si dos tienen los mismos datos y esto distinto, no se ven igual.</summary>
    public string Meaning => string.Concat(Dictionary.Where(e => e.Key is not ("SMask" or "Mask" or "Name")).OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"/{e.Key} {e.Value}"));

    /// <summary>El objeto escrito con otros datos. Conserva lo que no depende de ellos, como la transparencia.</summary>
    public (byte[] Head, byte[] Data) With(byte[] data, int width, int height, string colors, string filter)
    {
        ArgumentNullException.ThrowIfNull(data);
        var text = new StringBuilder().Append(CultureInfo.InvariantCulture, $"{Number} {Generation} obj\r\n<<");
        foreach (var (key, value) in Dictionary)
        {
            if (key is not ("Width" or "Height" or "ColorSpace" or "BitsPerComponent" or "Filter" or "DecodeParms" or "Decode" or "Length" or "SMaskInData")) text.Append('/').Append(key).Append(' ').Append(value);
        }
        text.Append(CultureInfo.InvariantCulture, $"/Width {width}/Height {height}/ColorSpace /{colors}/BitsPerComponent 8/Filter {filter}/Length {data.Length}>>stream\r\n");
        return (Encoding.Latin1.GetBytes(text.ToString()), data);
    }
}

/// <summary>
/// Las imágenes de un PDF recién escrito por PDFium, y cómo cambiar sus datos sin tocar nada más. PDFium solo puede poner una imagen nueva en cada página: pierde
/// la transparencia y repite las que se usan en varias. Aquí se cambia el objeto en su lugar. Si el archivo no tiene la forma esperada, <see cref="FormatException"/>.
/// </summary>
public static class ImageStreams
{
    private static ReadOnlySpan<byte> End => "\r\nendstream\r\nendobj\r\n"u8;

    /// <summary>Los objetos del archivo en el orden en que están escritos, y dónde termina el último.</summary>
    private static (List<(int Number, Entry Entry)> Objects, Table Table, int End) Objects(ReadOnlySpan<byte> pdf)
    {
        int start = StartXref(pdf);
        var table = ReadTable(pdf, start);
        if (table.IsStream || table.Previous is not null || table.Encrypted) throw new FormatException();
        var objects = new List<(int Number, Entry Entry)>();
        for (int s = 0; s < table.Sections.Count; s++)
        {
            for (int i = 0; i < table.Sections[s].Count; i++)
            {
                var entry = table.Row(pdf, s, i);
                if (entry.Kind == EntryKind.Free) continue;
                if (entry.Offset <= 0 || entry.Offset >= start) throw new FormatException();
                objects.Add((table.Sections[s].First + i, entry));
            }
        }
        objects.Sort((a, b) => a.Entry.Offset.CompareTo(b.Entry.Offset));
        return (objects, table, start);
    }

    /// <summary>Las imágenes que ocupan al menos <paramref name="atLeast"/> bytes.</summary>
    public static Dictionary<int, ImageStream> Find(ReadOnlySpan<byte> pdf, int atLeast)
    {
        try
        {
            var (objects, table, end) = Objects(pdf);
            var found = new Dictionary<int, ImageStream>();
            for (int i = 0; i < objects.Count; i++)
            {
                var (number, entry) = objects[i];
                int to = i + 1 < objects.Count ? objects[i + 1].Entry.Offset : end;
                if (to - entry.Offset < atLeast) continue;
                var (value, data, _) = ReadObject(pdf[..to], entry.Offset, number, entry.Generation, pdf, [table]);
                if (data.Equals(default)) continue;
                var reader = new Reader(Encoding.Latin1.GetBytes(value), 0);
                var image = new ImageStream(number, entry.Generation, reader.Dictionary(), data);
                if (image["Subtype"] == "/Image") found[number] = image;
            }
            return found;
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            throw new FormatException("El archivo no tiene la forma esperada.", ex);
        }
    }

    /// <summary>Lo que medirá el archivo con esos objetos cambiados, como mucho.</summary>
    public static long Room(int length, IEnumerable<(byte[] Head, byte[] Data)> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        return length + changes.Sum(c => (long)c.Head.Length + c.Data.Length + 64) + 64;
    }

    /// <summary>Escribe el archivo con otros datos en esos objetos. Los demás se copian byte por byte.</summary>
    /// <returns>Cuánto mide.</returns>
    public static int Write(ReadOnlySpan<byte> pdf, IReadOnlyDictionary<int, (byte[] Head, byte[] Data)> changes, Span<byte> target)
    {
        ArgumentNullException.ThrowIfNull(changes);
        try
        {
            var (objects, table, end) = Objects(pdf);
            if (objects.Count == 0) throw new FormatException();
            var places = new Dictionary<int, int>(objects.Count);
            int at = objects[0].Entry.Offset;
            pdf[..at].CopyTo(target);
            for (int i = 0; i < objects.Count; i++)
            {
                var (number, entry) = objects[i];
                if (!places.TryAdd(number, at)) throw new FormatException();
                if (changes.TryGetValue(number, out var change))
                {
                    change.Head.CopyTo(target[at..]);
                    at += change.Head.Length;
                    change.Data.CopyTo(target[at..]);
                    at += change.Data.Length;
                    End.CopyTo(target[at..]);
                    at += End.Length;
                    continue;
                }
                var same = pdf[entry.Offset..(i + 1 < objects.Count ? objects[i + 1].Entry.Offset : end)];
                same.CopyTo(target[at..]);
                at += same.Length;
            }

            // La misma tabla, con las posiciones nuevas. Cada fila mide 20 bytes y las diez primeras son la posición.
            pdf[end..].CopyTo(target[at..]);
            int moved = at - end;
            Span<byte> digits = stackalloc byte[10];
            for (int s = 0; s < table.Sections.Count; s++)
            {
                for (int i = 0; i < table.Sections[s].Count; i++)
                {
                    if (!places.TryGetValue(table.Sections[s].First + i, out int place)) continue;
                    place.TryFormat(digits, out _, "D10", CultureInfo.InvariantCulture);
                    digits.CopyTo(target[(table.Positions[s] + i * 20 + moved)..]);
                }
            }
            int size = at + pdf.Length - end, link = pdf[end..].LastIndexOf("startxref"u8);
            if (link < 0) throw new FormatException();
            byte[] tail = Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"startxref\r\n{at}\r\n%%EOF\r\n"));
            size = at + link;
            tail.CopyTo(target[size..]);
            return size + tail.Length;
        }
        catch (Exception ex) when (IsUnreadable(ex) || ex is ArgumentException)
        {
            throw new FormatException("El archivo no tiene la forma esperada.", ex);
        }
    }

    /// <summary>Los valores de una máscara de transparencia de 8 bits sin pérdida, o null si es de otra clase.</summary>
    public static byte[]? Opacity(ReadOnlySpan<byte> pdf, ImageStream mask, out int width, out int height)
    {
        ArgumentNullException.ThrowIfNull(mask);
        width = height = 0;
        if (mask["ColorSpace"] != "/DeviceGray" || mask["BitsPerComponent"] != "8" || mask["Decode"] is not (null or "[0 1]") || mask["Matte"] is not null ||
            mask["Filter"] is not ("/FlateDecode" or "[/FlateDecode]") || !int.TryParse(mask["Width"], out width) || !int.TryParse(mask["Height"], out height) ||
            width < 1 || height < 1 || (long)width * height > Limits.MaxBitmapPixels) return null;
        try
        {
            string? parameters = mask["DecodeParms"];
            if (parameters is ['[', .. var one, ']']) parameters = one;
            byte[] values = Unpredict(Inflate(pdf[mask.Data]), parameters, width);
            return values.Length >= width * height ? values : null;
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            return null;
        }
    }

    /// <summary>Los mismos valores comprimidos sin pérdida, y el filtro con que se leen.</summary>
    public static (byte[] Data, string Filter) Pack(byte[] values, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(values);
        // Cada fila como diferencia con la de arriba: en una máscara, que cambia poco, suele ocupar menos.
        byte[] differences = new byte[(width + 1) * height];
        for (int y = 0; y < height; y++)
        {
            differences[y * (width + 1)] = 2;
            for (int x = 0; x < width; x++) differences[y * (width + 1) + 1 + x] = (byte)(values[y * width + x] - (y > 0 ? values[(y - 1) * width + x] : 0));
        }
        byte[] plain = Deflate(values.AsSpan(0, width * height)), other = Deflate(differences);
        return other.Length < plain.Length
            ? (other, $"/FlateDecode/DecodeParms<</Predictor 12/Columns {width.ToString(CultureInfo.InvariantCulture)}>>")
            : (plain, "/FlateDecode");

        static byte[] Deflate(ReadOnlySpan<byte> data)
        {
            using var result = new MemoryStream();
            using (var zlib = new ZLibStream(result, CompressionLevel.SmallestSize, leaveOpen: true)) zlib.Write(data);
            return result.ToArray();
        }
    }
}
