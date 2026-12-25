namespace ThorPdf.Core;

/// <summary>Cuáles de las páginas indicadas, según su número en el documento.</summary>
public enum PageParity
{
    All,
    Odd,
    Even,
}

/// <summary>
/// Interpreta listas de páginas escritas por el usuario, como «1-3, 5, 8-» o «todas».
/// Los números son de 1 en adelante; el resultado son índices desde 0, en el orden escrito y sin repetir.
/// </summary>
public static class PageRanges
{
    public static bool TryParse(string? text, int pageCount, out int[] indices, out string error)
    {
        indices = [];
        error = "";
        if (pageCount <= 0)
        {
            error = L.T("El documento no tiene páginas.");
            return false;
        }

        string t = (text ?? "").Trim();
        if (t.Length == 0)
        {
            error = L.T("Escriba qué páginas, por ejemplo: 1-3, 5, 8-10.");
            return false;
        }
        if (t.Equals("todas", StringComparison.OrdinalIgnoreCase) || t.Equals("all", StringComparison.OrdinalIgnoreCase) || t == "*")
        {
            indices = Enumerable.Range(0, pageCount).ToArray();
            return true;
        }

        var result = new List<int>();
        var seen = new HashSet<int>();
        foreach (string raw in t.Split([',', ';'], StringSplitOptions.TrimEntries))
        {
            if (raw.Length == 0) continue;
            string part = raw.Replace('–', '-').Replace('—', '-');
            int dash = part.IndexOf('-', StringComparison.Ordinal);
            int from, to;
            if (dash < 0)
            {
                if (!TryPage(part, pageCount, out from, out error)) return false;
                to = from;
            }
            else
            {
                string a = part[..dash].Trim(), b = part[(dash + 1)..].Trim();
                from = 1; to = pageCount;
                if (a.Length > 0 && !TryPage(a, pageCount, out from, out error)) return false;
                if (b.Length > 0 && !TryPage(b, pageCount, out to, out error)) return false;
                if (a.Length == 0 && b.Length == 0)
                {
                    error = L.F($"«{raw}» no es un intervalo válido.");
                    return false;
                }
            }

            int step = to >= from ? 1 : -1;
            for (int p = from; ; p += step)
            {
                if (seen.Add(p - 1)) result.Add(p - 1);
                if (p == to) break;
            }
        }

        if (result.Count == 0)
        {
            error = L.T("No se indicó ninguna página.");
            return false;
        }
        indices = [.. result];
        return true;
    }

    /// <summary>Como el anterior, pero solo las impares o solo las pares de lo indicado, sin cambiar su orden.</summary>
    public static bool TryParse(string? text, int pageCount, PageParity parity, out int[] indices, out string error)
    {
        if (!TryParse(text, pageCount, out indices, out error)) return false;
        if (parity == PageParity.All) return true;
        indices = [.. indices.Where(i => i % 2 == (parity == PageParity.Odd ? 0 : 1))]; // la página 1 es el índice 0
        if (indices.Length > 0) return true;
        error = parity == PageParity.Odd ? L.T("No hay páginas impares en lo que indicó.") : L.T("No hay páginas pares en lo que indicó.");
        return false;
    }

    private static bool TryPage(string s, int pageCount, out int page, out string error)
    {
        error = "";
        if (!int.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out page))
        {
            error = L.F($"«{s}» no es un número de página.");
            return false;
        }
        if (page < 1 || page > pageCount)
        {
            error = L.F($"La página {page} no existe (el documento tiene {pageCount}).");
            return false;
        }
        return true;
    }
}
