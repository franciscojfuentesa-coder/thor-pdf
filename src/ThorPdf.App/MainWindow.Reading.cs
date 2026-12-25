using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Reading;

namespace ThorPdf.App;

/// <summary>
/// Dónde va la lectura (THOR PDF 1.3.7): guardar y recuperar el lugar exacto de cada documento, volver atrás y adelante, y el
/// desplazamiento suave opcional.
/// </summary>
public partial class MainWindow
{
    /// <summary>Separación entre el borde de una fila y sus páginas (margen de la plantilla de página).</summary>
    private const double RowMargin = PageViewModel.Gap / 2;

    /// <summary>Lugar pedido más reciente: uno anterior que todavía esperaba el diseño ya no vale.</summary>
    private int _move;

    /// <summary>El salto que WPF todavía está terminando de colocar. Mientras tanto, el lugar del documento es el destino y no por dónde va pasando.</summary>
    private (DocumentViewModel Doc, int Move)? _settling;

    private bool IsSettling(DocumentViewModel doc) => _settling == (doc, _move);

    // ---------------------------------------------------------------- Lugar de lectura

    /// <summary>
    /// El lugar que se está viendo. Las pestañas comparten el visor: si no es la que está en pantalla, el que dejó al salir de ella.
    /// </summary>
    internal ReadingPlace? CapturePlace(DocumentViewModel doc)
    {
        if (!doc.IsLoaded || doc.PageCount == 0) return null;
        if (!doc.PlaceShown || IsSettling(doc)) return doc.Place;
        if (GetPagesHost() is not { } host || host.DataContext != doc || GetScroller() is not { ViewportHeight: > 0 } scroller) return doc.Place;
        if (ShownRow(doc, host, scroller, doc.RowIndexOf(doc.CurrentPage - 1)) is not { } shown) return doc.Place;
        int row = shown.Row;
        while (row > 0 && ShownArea(host, scroller, row - 1) is not null) row--;
        if (ShownArea(host, scroller, row) is not { } area) return doc.Place;
        return PlaceAt(doc, scroller, row, -area.Top / area.Height);
    }

    private static ReadingPlace PlaceAt(DocumentViewModel doc, ScrollViewer scroller, int row, double top)
    {
        double left = scroller.ExtentWidth > scroller.ViewportWidth ? (scroller.HorizontalOffset + scroller.ViewportWidth / 2) / scroller.ExtentWidth : 0.5;
        var fit = doc.AutoFitView && doc.Mode != ViewMode.Continuous ? ZoomFit.Whole : doc.FitsWidth ? ZoomFit.Width : ZoomFit.None;
        return new ReadingPlace(doc.Rows[row].Pages[0].Number, Math.Clamp(top, ReadingPlace.Highest, 1), Math.Clamp(left, 0, 1),
            doc.Zoom, fit, (int)doc.Mode, doc.Rotation);
    }

    /// <summary>Dónde está una fila respecto del borde superior del visor. Null si no está armada.</summary>
    private static (double Top, double Height)? RowArea(ItemsControl host, ScrollViewer scroller, int row) =>
        host.ItemContainerGenerator.ContainerFromIndex(row) is FrameworkElement { ActualHeight: > 2 * RowMargin } container && TopWithin(container, scroller) is { } top
            ? (top + RowMargin, container.ActualHeight - 2 * RowMargin)
            : null;

    /// <summary>
    /// Igual, solo si se ve en pantalla. Las filas que WPF dejó de mostrar siguen armadas un momento y las pone a continuación de las visibles,
    /// no en su lugar: esas posiciones no dicen dónde están.
    /// </summary>
    private static (double Top, double Height)? ShownArea(ItemsControl host, ScrollViewer scroller, int row) =>
        RowArea(host, scroller, row) is { } area && area.Top < scroller.ViewportHeight && area.Top + area.Height > 0 ? area : null;

    /// <summary>
    /// Muestra un lugar guardado. Lo hace de una vez, antes de que se dibuje el cuadro: no se ve pasar por el comienzo del documento.
    /// </summary>
    private void ShowPlace(DocumentViewModel doc, ReadingPlace place)
    {
        if (doc != Current || !doc.IsLoaded || !place.IsValid(doc.PageCount) || GetPagesHost() is not { } host || GetScroller() is not { } scroller) return;
        StopGlide();
        _move++;
        doc.CurrentPage = place.Page;
        doc.SetMode((ViewMode)place.Mode);
        if (doc.Rotation != place.Rotation) doc.Rotate(place.Rotation - doc.Rotation);
        doc.ShowSinglePage(place.Page - 1);
        host.UpdateLayout();
        double? fitted = place.Fit switch { ZoomFit.Width => WidthZoom(doc), ZoomFit.Whole => WholeZoom(doc), _ => null };
        doc.SetZoom(fitted ?? place.Zoom);
        doc.AutoFitView = place.Fit == ZoomFit.Whole;
        doc.FitsWidth = place.Fit == ZoomFit.Width;
        host.UpdateLayout();

        int row = doc.RowIndexOf(place.Page - 1);
        ScrollToRow(doc, host, scroller, row, height => place.Top * height);
        scroller.ScrollToHorizontalOffset(Math.Max(0, place.Left * scroller.ExtentWidth - scroller.ViewportWidth / 2));
        doc.CurrentPage = FirstInView(doc, host, scroller, row) ?? place.Page;
        doc.Place = place;
        _settling = (doc, _move);
        UpdateToolbar();
        Settle(doc, _move, row, height => place.Top * height);
    }

    /// <summary>
    /// Después de un salto, WPF arma en segundo plano las páginas cercanas y, si miden distinto de lo que suponía, corre la vista. Se vuelve a
    /// poner en su lugar, salvo que entre medio la persona se haya movido.
    /// </summary>
    private void Settle(DocumentViewModel doc, int move, int row, Func<double, double> inside, int times = 3) => Dispatcher.InvokeAsync(() =>
    {
        if (move != _move || doc != Current || !doc.IsLoaded || row >= doc.Rows.Count || GetPagesHost() is not { } host || GetScroller() is not { } scroller) return;
        ScrollToRow(doc, host, scroller, row, inside);
        UpdatePageBox();
        if (times > 1)
        {
            Settle(doc, move, row, inside, times - 1);
            return;
        }
        _settling = null;
        KeepPlace(doc);
    }, DispatcherPriority.Background);

    /// <summary>Al desplazar: por dónde va la lectura. Recién abierto o al volver a su pestaña no cuenta hasta que se muestre el lugar guardado.</summary>
    private void KeepPlace(DocumentViewModel doc)
    {
        if (doc.PlaceShown) doc.Place = CapturePlace(doc);
    }

    /// <summary>
    /// Se pasó a otra pestaña. El visor es el mismo para todas y WPF ya le puso el documento nuevo: el lugar del que se deja es el último que se
    /// anotó o, si iba en medio de un salto, su destino.
    /// </summary>
    private void LeavePlace(DocumentViewModel doc)
    {
        if (IsSettling(doc) && doc.Place is { } going) doc.CurrentPage = going.Page;
        doc.PlaceShown = false;
    }

    /// <summary>Lleva una fila al borde superior del visor, aunque todavía no esté armada.</summary>
    /// <param name="inside">Cuánto de la fila queda arriba del borde, según su alto.</param>
    private static void ScrollToRow(DocumentViewModel doc, ItemsControl host, ScrollViewer scroller, int row, Func<double, double> inside)
    {
        for (int attempt = 0; attempt < 6; attempt++)
        {
            double distance;
            bool shown = false;
            if (ShownArea(host, scroller, row) is { } area)
            {
                distance = area.Top + inside(area.Height);
                shown = true;
            }
            else if (ShownRow(doc, host, scroller, row) is { } near)
            {
                // Todavía no está a la vista: se calcula desde la que sí, con los tamaños conocidos.
                distance = near.Top;
                for (int i = near.Row; i < row; i++) distance += doc.Rows[i].Height + PageViewModel.Gap;
                for (int i = near.Row; i > row; i--) distance -= doc.Rows[i - 1].Height + PageViewModel.Gap;
                distance += inside(doc.Rows[row].Height);
            }
            else break;
            if (Math.Abs(distance) < 0.5) break;
            double before = scroller.VerticalOffset;
            scroller.ScrollToVerticalOffset(Math.Max(0, before + distance));
            host.UpdateLayout();
            if (shown && scroller.VerticalOffset == before) break; // el final del documento
        }
    }

    /// <summary>La fila a la vista más cercana a la que se busca.</summary>
    private static (int Row, double Top)? ShownRow(DocumentViewModel doc, ItemsControl host, ScrollViewer scroller, int around)
    {
        for (int away = 0; away < doc.Rows.Count; away++)
        {
            if (around - away >= 0 && ShownArea(host, scroller, around - away) is { } above) return (around - away, above.Top);
            if (around + away < doc.Rows.Count && ShownArea(host, scroller, around + away) is { } below) return (around + away, below.Top);
        }
        return null;
    }

    /// <summary>La página que cuenta como actual: la primera que pasa del primer tercio de la vista.</summary>
    private static int? FirstInView(DocumentViewModel doc, ItemsControl host, ScrollViewer scroller, int from)
    {
        if (doc.Mode == ViewMode.SinglePage) return null;
        for (int row = Math.Max(0, from); row < doc.Rows.Count && ShownArea(host, scroller, row) is { } area; row++)
        {
            if (area.Top + area.Height > scroller.ViewportHeight / 3) return doc.Rows[row].Pages[0].Number;
        }
        return null;
    }

    /// <summary>
    /// La página que se está leyendo: la primera cuyo borde inferior pasa del primer tercio de la vista. Se mira dónde están las filas y no qué páginas
    /// avisaron que terminaron de cargar: ese aviso llega después de moverse la vista y, si un salto terminaba antes, quedaba anotada una página
    /// anterior a la que se veía. Girar, imprimir o exportar «la página actual» usan este número.
    /// </summary>
    internal static bool Antes = Environment.GetEnvironmentVariable("SALTO_ANTES") == "1";
    internal static List<string>? Rastro;
    internal static long Ticks;
    internal void Anota(string que)
    {
        if (Rastro is null || GetScroller() is not { } s) return;
        var shown = GetPagesHost() is { } h && Current is { } d ? ShownRow(d, h, s, d.CurrentPage - 1) : null;
        Rastro.Add($"{que}: pagina {Current?.CurrentPage}, desplazamiento {s.VerticalOffset:0} de {s.ExtentHeight:0}, fila {shown?.Row + 1} en {shown?.Top:0}, move {_move}");
    }
    private int? PageInView(DocumentViewModel doc, ItemsControl host, ScrollViewer scroller)
    {
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        var page = Antes ? Vieja(doc, scroller) : PageInViewNew(doc, host, scroller);
        Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - from;
        return page;
    }
    private int? Vieja(DocumentViewModel doc, ScrollViewer scroller)
    {
        double threshold = scroller.ViewportHeight / 3;
        foreach (var (page, c) in _pageElements.Where(p => p.Key.Owner == doc).OrderBy(p => p.Key.Index).ToList())
        {
            if (!c.IsVisible || TopWithin(c, scroller) is not { } top) continue;
            if (top + c.ActualHeight > threshold && top < scroller.ViewportHeight) return page.Index + 1;
        }
        return null;
    }
    private int? PageInViewNew(DocumentViewModel doc, ItemsControl host, ScrollViewer scroller)
    {
        // Al cambiar de pestaña, el visor puede tener todavía las filas del otro documento.
        if (host.DataContext != doc || !ReferenceEquals(host.ItemsSource, doc.Rows)) return null;
        if (ShownRow(doc, host, scroller, doc.RowIndexOf(doc.CurrentPage - 1)) is not { } shown) return null;
        int row = shown.Row;
        while (row > 0 && ShownArea(host, scroller, row - 1) is not null) row--;
        double threshold = scroller.ViewportHeight / 3;
        for (; row < doc.Rows.Count && ShownArea(host, scroller, row) is { } area; row++)
        {
            if (area.Top + area.Height <= threshold) continue;
            var pages = doc.Rows[row].Pages;
            // En «Dos páginas», la más baja del par puede haber pasado ya.
            return (pages.FirstOrDefault(p => !_pageElements.TryGetValue(p, out var element) || TopWithin(element, scroller) + element.ActualHeight > threshold) ?? pages[0]).Number;
        }
        return null;
    }

    /// <summary>
    /// Al abrir un documento o volver a su pestaña: el lugar donde se estaba o, la primera vez, encajado al ancho. Las pestañas
    /// comparten el visor, así que cada una tiene que volver a poner el suyo.
    /// </summary>
    private void ShowLastPlace(DocumentViewModel doc, int attempts = 5)
    {
        if (doc != Current || !doc.IsLoaded) return; // se hará cuando se la mire
        if (GetScroller() is not { ViewportHeight: > 0 } || GetPagesHost()?.DataContext != doc)
        {
            // Al volver de Inicio, WPF arma el visor de nuevo y todavía no está.
            if (attempts > 0) Dispatcher.InvokeAsync(() => ShowLastPlace(doc, attempts - 1), DispatcherPriority.Loaded);
            return;
        }
        if (doc.Place is { } place && place.IsValid(doc.PageCount)) ShowPlace(doc, place);
        else FitWidth(doc);
        if (GetPagesHost() is { } host) IsNewPanel(host);
        doc.PlaceShown = true;
    }

    /// <summary>El panel que muestra las páginas. Sin retenerlo: uno ya descartado guardaría las filas de un documento cerrado.</summary>
    private readonly WeakReference<Panel?> _pagesPanel = new(null);

    /// <summary>
    /// Al cambiar entre claro y oscuro, WPF descarta el panel de las páginas y arma otro, que empieza en la primera. Dice si es otro que la última vez.
    /// </summary>
    private bool IsNewPanel(ItemsControl host)
    {
        if (FindDescendant<VirtualizingStackPanel>(host) is not { } panel || (_pagesPanel.TryGetTarget(out var known) && known == panel)) return false;
        _pagesPanel.SetTarget(panel);
        return true;
    }

    /// <summary>Anota en los recientes por dónde iba la lectura, si se recuerdan y el archivo sigue siendo el que se leyó.</summary>
    private void RememberPlaces(params IEnumerable<DocumentViewModel> documents)
    {
        if (_memoryTestRunning) return;
        RecentFiles.SavePlaces([.. documents.Select(d => (d.FilePath, Place: CapturePlace(d), Stamp: d.KnownStamp)).Where(d => d.Place is not null && d.Stamp is not null)
            .Select(d => (d.FilePath, d.Place!, d.Stamp!.Value))]);
    }

    // ---------------------------------------------------------------- Atrás y adelante

    /// <summary>Un salto: deja anotado de dónde se vino, para volver con «Atrás».</summary>
    /// <param name="series">Saltos seguidos que cuentan como uno solo (F3 sobre la misma búsqueda).</param>
    internal void JumpTo(int pageNumber, double top = 0, object? series = null)
    {
        if (Current is not { IsLoaded: true } doc || GetScroller() is not { } scroller) return;
        var start = CapturePlace(doc);
        GoToPage(pageNumber, top);
        if (start is null) return;
        var target = doc.Pages[Math.Clamp(pageNumber, 1, doc.PageCount) - 1];
        int page = doc.Mode == ViewMode.SinglePage ? target.Number : doc.Rows[doc.RowIndexOf(target.Index)].Pages[0].Number;
        double inside = top > 0 ? top - scroller.ViewportHeight / 3 / target.DisplayHeight : 0;
        if (doc.History.Jump(start, start with { Page = page, Top = inside }, series)) ShowHistoryButtons();
    }

    /// <summary>«Atrás» y «Adelante» aparecen en la barra de página recién cuando hay adónde volver.</summary>
    private void ShowHistoryButtons()
    {
        var shown = Current is { History: { } history } && (history.CanGoBack || history.CanGoForward) ? Visibility.Visible : Visibility.Collapsed;
        if (PageBarBack.Visibility != shown) PageBarBack.Visibility = PageBarForward.Visibility = shown;
        CommandManager.InvalidateRequerySuggested();
    }

    private void Back_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = Current is { IsLoaded: true, History.CanGoBack: true };
    private void Forward_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = Current is { IsLoaded: true, History.CanGoForward: true };
    private void Back_Executed(object sender, ExecutedRoutedEventArgs e) => Travel(forward: false);
    private void Forward_Executed(object sender, ExecutedRoutedEventArgs e) => Travel(forward: true);

    /// <summary>Vuelve al lugar, la página y el zoom. El modo de vista y el giro que se eligieron después se conservan.</summary>
    internal bool Travel(bool forward)
    {
        if (Current is not { IsLoaded: true } doc || CapturePlace(doc) is not { } now) return false;
        if ((forward ? doc.History.GoForward(now) : doc.History.GoBack(now)) is not { } place) return false;
        bool sameView = place.Mode == now.Mode && place.Rotation == now.Rotation;
        ShowPlace(doc, sameView ? place with { Page = Math.Min(place.Page, doc.PageCount) }
            : now with { Page = Math.Min(place.Page, doc.PageCount), Top = place.Top });
        StatusText.Text = forward ? L.F($"Adelante: página {doc.CurrentPage}.") : L.F($"Atrás: página {doc.CurrentPage}.");
        FocusViewer();
        ShowHistoryButtons();
        return true;
    }

    /// <summary>Los botones laterales del mouse, como en un navegador.</summary>
    internal bool HandleSideButton(MouseButton button)
    {
        if (button is not (MouseButton.XButton1 or MouseButton.XButton2)) return false;
        if (Current is { IsLoaded: true }) Travel(forward: button == MouseButton.XButton2);
        return true;
    }

    // ---------------------------------------------------------------- Desplazamiento suave

    private readonly ScrollGlide _glide = new();
    private ScrollViewer? _glideScroller;
    private TimeSpan? _glideTime;

    /// <summary>Se está moviendo ahora. En reposo no hay ningún trabajo por cuadro.</summary>
    internal bool IsGliding => _glideScroller is not null;

    /// <summary>Lo pidió en Preferencias y Windows no tiene apagadas las animaciones.</summary>
    internal static bool GlideEnabled => Preferences.SmoothScrolling && (AnimationsAllowed?.Invoke() ?? SystemParameters.ClientAreaAnimation);

    /// <summary>Las pruebas simulan aquí «Mostrar animaciones en Windows».</summary>
    internal static Func<bool>? AnimationsAllowed { get; set; }

    private void ScrollBy(ScrollViewer scroller, double distance)
    {
        _move++;
        if (!GlideEnabled)
        {
            scroller.ScrollToVerticalOffset(scroller.VerticalOffset + distance);
            return;
        }
        if (AtEdge(scroller, Math.Sign(distance)))
        {
            StopGlide();
            return;
        }
        _glide.Add(distance);
        if (_glideScroller is not null) return;
        _glideScroller = scroller;
        _glideTime = null;
        CompositionTarget.Rendering += GlideFrame;
    }

    private void GlideFrame(object? sender, EventArgs e)
    {
        if (_glideScroller is not { } scroller || e is not RenderingEventArgs frame) return;
        if (frame.RenderingTime == _glideTime) return; // WPF puede avisar dos veces del mismo cuadro
        double seconds = _glideTime is { } before ? (frame.RenderingTime - before).TotalSeconds : 1.0 / 60;
        _glideTime = frame.RenderingTime;
        if (!scroller.IsVisible)
        {
            StopGlide();
            return;
        }
        double step = _glide.Step(seconds, 1 / DpiScale);
        if (step != 0) scroller.ScrollToVerticalOffset(scroller.VerticalOffset + step);
        if (!_glide.IsMoving || AtEdge(scroller, Math.Sign(step))) StopGlide();
    }

    private void StopGlide()
    {
        _glide.Stop();
        if (_glideScroller is null) return;
        _glideScroller = null;
        CompositionTarget.Rendering -= GlideFrame;
    }

    /// <summary>
    /// Lo mismo que recorre WPF con una muesca de la rueda, según lo elegido en Windows; un panel táctil manda fracciones de muesca, y
    /// avanza en proporción.
    /// </summary>
    internal static double WheelDistance(int delta, int lines, double viewport) =>
        -delta / 120.0 * (lines < 0 ? viewport : Math.Min(viewport, lines * 16.0));

    /// <returns>Si la rueda se atendió aquí.</returns>
    private bool GlideByWheel(ScrollViewer scroller, MouseWheelEventArgs e)
    {
        if (!GlideEnabled || e.Delta == 0 || Keyboard.Modifiers != ModifierKeys.None || IsInsideScrollable(e.OriginalSource)) return false;
        ScrollBy(scroller, WheelDistance(e.Delta, SystemParameters.WheelScrollLines, scroller.ViewportHeight));
        return true;
    }

    /// <summary>Un cuadro de texto o una lista dentro de la página usa la rueda para lo suyo.</summary>
    private static bool IsInsideScrollable(object source)
    {
        for (var d = source as DependencyObject; d is not null and not ItemsControl { Name: "PagesHost" }; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is TextBoxBase or Selector) return true;
        }
        return false;
    }
}
