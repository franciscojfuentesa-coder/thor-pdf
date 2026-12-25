using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Pages;

/// <summary>Una parte de un documento dividido: desde qué página (de 0), cuántas y cómo se llama su sección.</summary>
public sealed record SplitPart(int From, int Count, string Title = "");

/// <summary>Una parte ya generada. Demasiado grande: es una sola página que por sí misma supera el máximo.</summary>
public sealed record BuiltPart(SplitPart Part, byte[] Pdf, bool TooBig);

/// <summary>Cómo repartir un documento en varios archivos. Las páginas nunca cambian de orden y ninguna se pierde ni se repite.</summary>
public static class SplitPlan
{
    public static List<SplitPart> Every(int pageCount, int pages)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pages, 1);
        var parts = new List<SplitPart>();
        for (int from = 0; from < pageCount; from += pages) parts.Add(new SplitPart(from, Math.Min(pages, pageCount - from)));
        return parts;
    }

    /// <summary>Los niveles del índice que sirven para dividir (con marcadores que llevan a una página), del principal al más profundo.</summary>
    public static int[] Levels(IEnumerable<OutlineItem> outline, int pageCount) =>
        [.. outline.Where(o => o.PageIndex >= 0 && o.PageIndex < pageCount).Select(o => o.Level).Distinct().Order()];

    /// <summary>
    /// Una parte por cada marcador hasta ese nivel. Los marcadores sin página se saltan, varios que llevan a la misma página hacen una sola parte (con
    /// el nombre del primero) y lo que está antes del primer marcador va aparte, como <paramref name="opening"/>.
    /// </summary>
    public static List<SplitPart> ByOutline(IEnumerable<OutlineItem> outline, int level, int pageCount, string opening)
    {
        var starts = new SortedDictionary<int, string>();
        foreach (var item in outline)
        {
            if (item.Level <= level && item.PageIndex >= 0 && item.PageIndex < pageCount) starts.TryAdd(item.PageIndex, item.Title.Trim());
        }
        if (starts.Count > 0) starts.TryAdd(0, opening);
        var pages = starts.Keys.ToArray();
        return [.. pages.Select((from, i) => new SplitPart(from, (i + 1 < pages.Length ? pages[i + 1] : pageCount) - from, starts[from]))];
    }

    /// <summary>
    /// Partes que no pasan de <paramref name="maxBytes"/>, medidas de verdad: se genera cada una y se ajusta cuántas páginas lleva. Se parte de lo que pesa
    /// una página en promedio y se corrige con cada intento, así casi siempre bastan dos o tres.
    /// </summary>
    /// <param name="build">Genera el PDF de esas páginas.</param>
    /// <param name="ready">Recibe cada parte definitiva, en orden: así no hace falta tenerlas todas en memoria.</param>
    public static async Task BySizeAsync(int pageCount, long documentBytes, long maxBytes, Func<SplitPart, Task<byte[]>> build, Func<BuiltPart, Task> ready)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        double perPage = Math.Max(1, (double)documentBytes / Math.Max(1, pageCount));
        for (int from = 0; from < pageCount;)
        {
            int fits = 0, limit = pageCount - from; // lo que ya se sabe que cabe, y lo más que podría caber
            byte[]? best = null;
            bool tooBig = false;
            int pages = Math.Clamp((int)(maxBytes / perPage), 1, limit);
            for (int attempt = 1; ; attempt++)
            {
                byte[] pdf = await build(new SplitPart(from, pages)).ConfigureAwait(false);
                perPage = Math.Max(1, (double)pdf.Length / pages);
                if (pdf.Length <= maxBytes)
                {
                    (fits, best) = (pages, pdf);
                    if (pages == limit || pdf.Length >= maxBytes * 0.9 || attempt >= 8) break; // agregar una página más ya casi no cambia nada
                }
                else if (pages == 1)
                {
                    (fits, best, tooBig) = (1, pdf, true); // una sola página ya se pasa: no hay cómo achicarla dividiendo
                    break;
                }
                else
                {
                    limit = pages - 1;
                    if (fits == limit) break;
                }
                // Lo que se estima según el último intento; si las páginas pesan muy distinto, por la mitad para no avanzar de a una.
                int guess = attempt < 4 ? (int)(maxBytes / perPage) : (fits + limit + 1) / 2;
                pages = Math.Clamp(guess, fits + 1, limit);
            }
            await ready(new BuiltPart(new SplitPart(from, fits), best!, tooBig)).ConfigureAwait(false);
            from += fits;
        }
    }
}

/// <summary>Páginas de dos documentos, una de cada uno: para juntar los anversos y los reversos que un escáner entregó por separado.</summary>
public static class Interleave
{
    /// <param name="second">Número del segundo documento, cargado para combinar.</param>
    /// <param name="reversed">El segundo viene de atrás hacia adelante, como sale al dar vuelta el montón de hojas.</param>
    /// <returns>Las páginas en su orden final. Si uno tiene más páginas, las que sobran van al final, en su orden.</returns>
    public static PagePick[] Plan(int firstPages, int second, int secondPages, bool reversed)
    {
        var picks = new List<PagePick>(firstPages + secondPages);
        for (int i = 0; i < Math.Max(firstPages, secondPages); i++)
        {
            if (i < firstPages) picks.Add(new PagePick(0, i, 0));
            if (i < secondPages) picks.Add(new PagePick(second, reversed ? secondPages - 1 - i : i, 0));
        }
        return [.. picks];
    }
}
