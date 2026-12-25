using ThorPdf.Core;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Movil;

/// <summary>Una coincidencia: dónde está y el texto que la rodea.</summary>
public sealed record SearchMatch(int Page, HitRect[] Rects, SearchExcerpt? Excerpt);

/// <summary>
/// Lo encontrado hasta ahora, en el orden del documento aunque la búsqueda empiece por la página que se lee. Solo datos, sin Android.
/// </summary>
public sealed class SearchResults(int pages)
{
    private readonly List<SearchMatch> _items = [];

    public IReadOnlyList<SearchMatch> Items => _items;

    /// <summary>Páginas ya revisadas.</summary>
    public int Searched { get; private set; }

    public bool Finished => Searched >= pages || Full;

    /// <summary>Hay más coincidencias de las que se muestran.</summary>
    public bool Full { get; private set; }

    public SearchMatch? Active { get; private set; }

    /// <summary>Lugar de la activa, desde 0; −1 si no hay.</summary>
    public int ActiveIndex => Active is null ? -1 : _items.IndexOf(Active);

    /// <summary>La página que se lee primero, las que siguen y al final las anteriores: lo cercano aparece antes.</summary>
    public static IEnumerable<int> Order(int from, int pages)
    {
        for (int i = 0; i < pages; i++) yield return (Math.Clamp(from, 0, Math.Max(0, pages - 1)) + i) % pages;
    }

    public void Add(int page, SearchHits hits)
    {
        ArgumentNullException.ThrowIfNull(hits);
        Searched++;
        var rects = hits.Rects.ToLookup(r => r.Match);
        var found = Enumerable.Range(0, Math.Min(hits.MatchCount, Limits.MaxSearchListed - _items.Count))
            .Select(m => new SearchMatch(page, [.. rects[m]], m < hits.Excerpts.Length ? hits.Excerpts[m] : null)).Where(m => m.Rects.Length > 0).ToList();
        int at = _items.FindIndex(i => i.Page > page);
        _items.InsertRange(at < 0 ? _items.Count : at, found);
        Full = _items.Count >= Limits.MaxSearchListed;
        Active ??= found.FirstOrDefault(); // la primera desde donde se lee
    }

    public SearchMatch? Move(int step)
    {
        if (_items.Count == 0) return null;
        return Active = _items[(ActiveIndex + step + _items.Count) % _items.Count];
    }

    public void Activate(SearchMatch match) => Active = match;

    public IEnumerable<HitRect> On(int page) => _items.Where(i => i.Page == page).SelectMany(i => i.Rects);
}
