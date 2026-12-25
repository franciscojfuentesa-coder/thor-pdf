namespace ThorPdf.Core.Reading;

/// <summary>
/// Atrás y adelante dentro de un documento. Se anota el lugar que se deja al saltar (un enlace, el índice, un resultado), no los
/// desplazamientos: así «Atrás» siempre vuelve a un lugar que se reconoce. Vive en memoria mientras la pestaña esté abierta.
/// </summary>
public sealed class NavigationHistory
{
    public const int Most = 100;

    /// <summary>Menos que esto (en páginas) no es un salto: ya estaba a la vista.</summary>
    public const double Smallest = 0.5;

    private readonly List<ReadingPlace> _back = [], _forward = [];
    private object? _lastGroup;
    private ReadingPlace? _lastArrival;

    public bool CanGoBack => _back.Count > 0;
    public bool CanGoForward => _forward.Count > 0;

    /// <summary>Se saltó de un lugar a otro.</summary>
    /// <param name="group">
    /// Saltos seguidos que cuentan como uno (pasar con F3 por los resultados de la misma búsqueda), mientras entre medio no se haya ido a otra parte.
    /// </param>
    /// <returns>Si se anotó.</returns>
    public bool Jump(ReadingPlace from, ReadingPlace to, object? group = null)
    {
        bool sameSeries = group is not null && Equals(group, _lastGroup) && _lastArrival is { } arrival && arrival.DistanceTo(from) < Smallest && _back.Count > 0;
        if (sameSeries)
        {
            _lastArrival = to;
            return false;
        }
        if (from.DistanceTo(to) < Smallest) return false;
        _lastGroup = group;
        _lastArrival = to;
        _forward.Clear();
        Push(_back, from);
        return true;
    }

    /// <param name="now">Dónde se está, para poder volver con <see cref="GoForward"/>.</param>
    public ReadingPlace? GoBack(ReadingPlace now) => Move(_back, _forward, now);

    public ReadingPlace? GoForward(ReadingPlace now) => Move(_forward, _back, now);

    /// <summary>Cambiaron las páginas del documento: los lugares anotados ya no son los mismos.</summary>
    public void Clear()
    {
        _back.Clear();
        _forward.Clear();
        _lastGroup = null;
        _lastArrival = null;
    }

    private ReadingPlace? Move(List<ReadingPlace> from, List<ReadingPlace> to, ReadingPlace now)
    {
        if (from.Count == 0) return null;
        var place = from[^1];
        from.RemoveAt(from.Count - 1);
        Push(to, now);
        _lastGroup = null;
        _lastArrival = null;
        return place;
    }

    private static void Push(List<ReadingPlace> list, ReadingPlace place)
    {
        list.Add(place);
        if (list.Count > Most) list.RemoveAt(0);
    }
}
