using ThorPdf.Core.Ipc;

namespace ThorPdf.Movil;

/// <summary>Un lugar de lectura que no depende del tamaño de la pantalla.</summary>
/// <param name="Page">Página, desde 0.</param>
/// <param name="Top">Parte de la página que quedó arriba del borde.</param>
/// <param name="Center">Centro de la vista a lo ancho, como parte del total.</param>
public readonly record struct Place(int Page, double Top, double Center, double Zoom)
{
    public static Place Start => new(0, 0, 0.5, 1);
}

/// <summary>
/// Las páginas una debajo de otra: dónde va cada una, qué parte se ve y qué pasa al acercar o desplazar. Solo cuentas, sin Android, para poder
/// probarlo en cualquier equipo.
/// </summary>
public sealed class PageStrip
{
    public const double MaxZoom = 8;

    private readonly PageSize[] _pages;
    private readonly double _gap, _maxPageWidth;
    private double[] _tops = [];
    private double _viewWidth = 1, _viewHeight = 1, _topInset, _bottomInset;

    /// <param name="gap">Separación entre páginas, en píxeles.</param>
    /// <param name="maxPageWidth">En una tableta, una página no necesita ocupar todo el ancho.</param>
    public PageStrip(PageSize[] pages, double gap, double maxPageWidth)
    {
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentOutOfRangeException.ThrowIfZero(pages.Length);
        (_pages, _gap, _maxPageWidth) = (pages, gap, maxPageWidth);
        Arrange();
    }

    public int Count => _pages.Length;
    public double Zoom { get; private set; } = 1;
    public double X { get; private set; }
    public double Y { get; private set; }
    public double Width => Math.Max(_viewWidth, PageWidth + 2 * _gap * Zoom);
    public double Height => _tops[^1] + PageHeight(_pages.Length - 1) + _gap * Zoom + _bottomInset;
    public double MaxX => Math.Max(0, Width - _viewWidth);
    public double MaxY => Math.Max(0, Height - _viewHeight);

    /// <summary>Todas las páginas se ven del mismo ancho: en un teléfono, una hoja apaisada entre verticales no achica a las demás.</summary>
    public double PageWidth => Math.Max(1, Math.Min(_viewWidth - 2 * _gap, _maxPageWidth)) * Zoom;

    public double PageHeight(int page) => PageWidth * Math.Clamp(_pages[page].HeightPt / Math.Max(1.0, _pages[page].WidthPt), 0.01, 100);

    private void Arrange()
    {
        if (_tops.Length != _pages.Length) _tops = new double[_pages.Length];
        double y = _topInset + _gap * Zoom;
        for (int i = 0; i < _pages.Length; i++)
        {
            _tops[i] = y;
            y += PageHeight(i) + _gap * Zoom;
        }
    }

    /// <summary>Cambió el tamaño de la pantalla (al girar el teléfono, por ejemplo): se sigue en la misma línea.</summary>
    public void Resize(double width, double height, double topInset = 0, double bottomInset = 0)
    {
        var place = Current;
        (_viewWidth, _viewHeight, _topInset, _bottomInset) = (Math.Max(1, width), Math.Max(1, height), topInset, bottomInset);
        GoTo(place);
    }

    /// <summary>Lo que se está leyendo: la línea que queda justo debajo de la barra superior.</summary>
    public Place Current
    {
        get
        {
            int page = PageAt(_topInset);
            return new Place(page, (Y + _topInset - _tops[page]) / PageHeight(page), (X + _viewWidth / 2) / Width, Zoom);
        }
    }

    public void GoTo(Place place)
    {
        Zoom = double.IsFinite(place.Zoom) ? Math.Clamp(place.Zoom, 1, MaxZoom) : 1;
        Arrange();
        int page = Math.Clamp(place.Page, 0, _pages.Length - 1);
        double top = double.IsFinite(place.Top) ? Math.Clamp(place.Top, -1, 1) : 0, center = double.IsFinite(place.Center) ? Math.Clamp(place.Center, 0, 1) : 0.5;
        // Lo que queda sobre la página es la separación, que no crece con ella: al girar el teléfono asomaba el final de la anterior.
        ScrollTo(center * Width - _viewWidth / 2, _tops[page] + Math.Max(top * PageHeight(page), -_gap * Zoom) - _topInset);
    }

    /// <summary>El comienzo de una página, con un poco de separación arriba.</summary>
    public void GoToPage(int page) => GoTo(new Place(page, -_gap * Zoom / PageHeight(Math.Clamp(page, 0, _pages.Length - 1)), (X + _viewWidth / 2) / Width, Zoom));

    public void ScrollTo(double x, double y)
    {
        X = Math.Clamp(x, 0, MaxX);
        Y = Math.Clamp(y, 0, MaxY);
    }

    /// <summary>Acerca o aleja sin que se mueva el punto que está entre los dedos.</summary>
    public void ZoomTo(double zoom, double focusX, double focusY)
    {
        zoom = Math.Clamp(zoom, 1, MaxZoom);
        if (zoom == Zoom) return;
        int page = PageAt(focusY);
        double inside = (Y + focusY - _tops[page]) / PageHeight(page), across = (X + focusX - Left) / PageWidth;
        Zoom = zoom;
        Arrange();
        ScrollTo(Left + across * PageWidth - focusX, _tops[page] + inside * PageHeight(page) - focusY);
    }

    private double Left => (Width - PageWidth) / 2;

    /// <summary>La página que está a esa altura de la pantalla; entre dos, la de abajo.</summary>
    public int PageAt(double screenY)
    {
        double y = Y + screenY;
        int low = 0, high = _pages.Length - 1;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (_tops[middle] + PageHeight(middle) > y + 0.5) high = middle; // en el borde justo ya no se ve nada de ella
            else low = middle + 1;
        }
        return low;
    }

    /// <summary>La que se anuncia como actual: la que pasa del primer tercio de la vista, como en Windows. Al final del documento, la última.</summary>
    public int CurrentPage => MaxY > 0 && Y >= MaxY - 1 ? _pages.Length - 1 : PageAt(_viewHeight / 3);

    /// <summary>Páginas que tocan la pantalla.</summary>
    public (int First, int Last) Visible
    {
        get
        {
            int first = PageAt(0);
            if (first + 1 < _pages.Length && _tops[first] + PageHeight(first) < Y + 1) first++; // termina justo en el borde: no se ve nada de ella
            int last = first;
            while (last + 1 < _pages.Length && _tops[last + 1] < Y + _viewHeight) last++;
            return (first, last);
        }
    }

    /// <summary>Dónde se dibuja una página en la pantalla.</summary>
    public (double Left, double Top, double Width, double Height) Area(int page) => (Left - X, _tops[page] - Y, PageWidth, PageHeight(page));

    /// <summary>El punto de una página que está ahí en la pantalla, de 0 a 1 desde arriba a la izquierda; null si es el fondo.</summary>
    public (int Page, float X, float Y)? PointAt(double screenX, double screenY)
    {
        int page = PageAt(screenY);
        var (left, top, width, height) = Area(page);
        double x = (screenX - left) / width, y = (screenY - top) / height;
        return x is >= 0 and <= 1 && y is >= 0 and <= 1 ? (page, (float)x, (float)y) : null;
    }

    /// <summary>Muestra una parte de una página en el primer tercio de la vista y, si se ve de cerca, también a lo ancho. No se mueve si ya está a la vista.</summary>
    public void Reveal(int page, double x, double y)
    {
        page = Math.Clamp(page, 0, _pages.Length - 1);
        double top = _tops[page] + y * PageHeight(page), left = Left + x * PageWidth, free = _viewHeight - _topInset - _bottomInset;
        bool seenY = top - Y >= _topInset + 0.05 * free && top - Y <= _topInset + 0.85 * free, seenX = left - X >= 0.05 * _viewWidth && left - X <= 0.85 * _viewWidth;
        ScrollTo(seenX ? X : left - _viewWidth / 3, seenY ? Y : top - _topInset - free / 3);
    }

    /// <summary>
    /// Las páginas que conviene tener listas aunque no se vean, la de abajo primero, si caben en <paramref name="budget"/> junto con las visibles. Sin
    /// mirar el tope, con el teléfono de lado se dibujaban, se soltaban por falta de lugar y se volvían a dibujar sin parar.
    /// </summary>
    public IEnumerable<int> Neighbours(long maxPixels, long budget)
    {
        if (Zoom > 1.5) yield break; // de cerca no se gasta memoria en lo que no se ve
        var (first, last) = Visible;
        long used = 0;
        for (int i = first; i <= last; i++) used += Bytes(i);
        foreach (int page in (int[])[last + 1, first - 1])
        {
            if (page < 0 || page >= Count || used + Bytes(page) > budget) continue;
            used += Bytes(page);
            yield return page;
        }

        long Bytes(int page)
        {
            var (width, height) = RenderSize(page, maxPixels);
            return 4L * width * height;
        }
    }

    /// <summary>
    /// Tamaño al que conviene dibujarla: el que se ve, sin pasar de <paramref name="maxPixels"/>. Muy de cerca se agranda la imagen en vez de
    /// ocupar cientos de MB.
    /// </summary>
    public (int Width, int Height) RenderSize(int page, long maxPixels)
    {
        double width = PageWidth, height = PageHeight(page), scale = Math.Min(1, Math.Sqrt(maxPixels / (width * height)));
        scale = Math.Min(scale, Core.Limits.MaxBitmapDimension / Math.Max(width, height));
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }
}
