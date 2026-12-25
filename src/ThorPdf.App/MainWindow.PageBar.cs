using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;

namespace ThorPdf.App;

/// <summary>
/// Barra flotante de página, zoom y vista: centrada sobre el área de lectura; se oculta sola y vuelve al acercar el mouse a la
/// parte de abajo. Fijada, tiene su propio espacio debajo del documento y no tapa nada. También los datos del documento en la
/// barra de estado (la página se ve aunque la barra esté oculta) y la miniatura que sigue a la página.
/// </summary>
public partial class MainWindow
{
    /// <summary>Alto de la zona inferior donde el mouse hace aparecer la barra.</summary>
    private const double PageBarZone = 110;

    private static readonly Thickness PinnedSpace = new(0, 0, 0, 62);

    /// <summary>Espacio reservado debajo de las páginas: solo con la barra fijada.</summary>
    public static readonly DependencyProperty PageBarSpaceProperty =
        DependencyProperty.Register(nameof(PageBarSpace), typeof(Thickness), typeof(MainWindow), new PropertyMetadata(default(Thickness)));

    private readonly DispatcherTimer _pageBarTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private Point _pageBarPointer;
    private double _viewerLeft;

    public Thickness PageBarSpace { get => (Thickness)GetValue(PageBarSpaceProperty); private set => SetValue(PageBarSpaceProperty, value); }

    /// <summary>La barra se ve (falso: oculta hasta que se acerque el mouse o reciba el foco del teclado).</summary>
    internal bool IsPageBarShown { get; private set; } = true;

    private void InitPageBar()
    {
        _pageBarTimer.Tick += (_, _) =>
        {
            if (PageBarInUse) return; // sigue usándose: se revisa en el próximo aviso
            _pageBarTimer.Stop();
            SetPageBarShown(false);
        };
        ApplyPageBarPin();
    }

    private bool PageBarInUse => PagePill.IsMouseOver || PageBox.IsKeyboardFocused || (PagePill.IsKeyboardFocusWithin && !_focusFromMouse);

    internal void ShowPageBar()
    {
        SetPageBarShown(true);
        _pageBarTimer.Stop();
        if (!Preferences.PageBarPinned) _pageBarTimer.Start();
    }

    private void SetPageBarShown(bool shown)
    {
        if (IsPageBarShown == shown) return;
        IsPageBarShown = shown;
        PagePill.IsHitTestVisible = shown; // oculta, los clics son de la página; con Tab se llega igual y vuelve a verse
        double opacity = shown ? 1 : 0;
        if (SystemParameters.ClientAreaAnimation)
        {
            PagePill.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(150)));
        }
        else
        {
            PagePill.BeginAnimation(OpacityProperty, null);
            PagePill.Opacity = opacity;
        }
    }

    internal void PageBarPointerMoved(Point pointer)
    {
        if (Current is null || Preferences.PageBarPinned || pointer == _pageBarPointer) return;
        _pageBarPointer = pointer;
        double bottom = ViewerArea.ActualHeight;
        if (pointer.X >= _viewerLeft && pointer.Y <= bottom && pointer.Y > bottom - PageBarZone) ShowPageBar();
    }

    private void PagePill_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => ShowPageBar();

    private void PageBarPin_Click(object sender, RoutedEventArgs e)
    {
        Preferences.PageBarPinned = !Preferences.PageBarPinned;
        ApplyPageBarPin();
        StatusText.Text = Preferences.PageBarPinned
            ? L.T("Barra de página fija: queda debajo del documento, sin taparlo.")
            : L.T("La barra de página se oculta sola. Para verla, acerque el mouse a la parte de abajo del documento.");
    }

    private void ApplyPageBarPin()
    {
        bool pinned = Preferences.PageBarPinned;
        PageBarSpace = pinned ? PinnedSpace : default;
        Ui.SetGlyph(PageBarPin, pinned ? "\uE77A" : "\uE718");
        string text = pinned ? L.T("Soltar la barra: se oculta sola") : L.T("Fijar la barra debajo del documento");
        PageBarPin.ToolTip = text;
        System.Windows.Automation.AutomationProperties.SetName(PageBarPin, text);
        PlacePageBar();
        ShowPageBar();
    }

    private void ViewerArea_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ResizeSidePanel(Preferences.SidePanelWidth, remember: false); // en una ventana angosta cede lugar, sin olvidar el ancho elegido
        PlacePageBar();
    }

    private void PagesHost_SizeChanged(object sender, SizeChangedEventArgs e) => PlacePageBar();

    private void PagePill_SizeChanged(object sender, SizeChangedEventArgs e) => PlacePageBar();

    /// <summary>Centra la barra sobre las páginas, sin contar el panel lateral. Si no cabe ahí, queda dentro de la ventana.</summary>
    private void PlacePageBar()
    {
        PageBarComments.Visibility = Current is { HideComments: true } ? Visibility.Visible : Visibility.Collapsed;
        if (GetPagesHost() is not { } host || !ViewerArea.IsAncestorOf(host) || host.ActualWidth <= 0) return;
        double total = ViewerArea.ActualWidth;
        int extra = new[] { PageBarBack, PageBarForward, PageBarComments }.Count(b => b.Visibility == Visibility.Visible);
        PageBarFirst.Visibility = PageBarLast.Visibility = total < 820 + 36 * extra ? Visibility.Collapsed : Visibility.Visible;
        // Lo que piden sus botones y no su ancho actual: al aparecer «Atrás», el margen de antes la recorta y no se notaría que ya no cabe ahí.
        double bar = PagePill.Padding.Left + PagePill.Padding.Right + 2;
        foreach (UIElement child in ((Panel)PagePill.Child).Children)
        {
            if (child.Visibility != Visibility.Visible) continue;
            if (!child.IsMeasureValid) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); // recién aparece: todavía no se sabe cuánto mide
            bar += child.DesiredSize.Width;
        }
        _viewerLeft = host.TransformToAncestor(ViewerArea).Transform(default).X;
        double x = Math.Clamp(_viewerLeft + (host.ActualWidth - bar) / 2, 0, Math.Max(0, total - bar));
        PagePill.Margin = new Thickness(Math.Round(x), 0, 0, Preferences.PageBarPinned ? 8 : 18);
    }

    // ---------------------------------------------------------------- Ir a una página (Ctrl+G)

    private void GoToPage_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        ShowPageBar();
        PageBox.Focus();
        PageBox.SelectAll();
        if (Current is { } doc) StatusText.Text = L.F($"Escriba el número de página, de 1 a {doc.PageCount}, y pulse Enter.");
    }

    private void PageBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape) || Current is not { } doc) return;
        e.Handled = true;
        if (e.Key == Key.Enter)
        {
            if (!int.TryParse(PageBox.Text.Trim(), out int page) || page < 1 || page > doc.PageCount)
            {
                StatusText.Text = L.F($"Esa página no existe: escriba un número de 1 a {doc.PageCount}.");
                PageBox.SelectAll();
                return;
            }
            JumpTo(page);
        }
        FocusViewer(); // después, las flechas mueven el documento
        UpdatePageBox();
        UpdateContextStatus();
        ShowPageBar();
    }

    private void PageBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => PageBox.SelectAll();

    // ---------------------------------------------------------------- Barra de estado

    /// <summary>Página, zoom y modo de vista, siempre a la vista.</summary>
    private void UpdateDocumentInfo()
    {
        if (DocumentInfoText is null) return;
        string text = Current is { IsLoaded: true } doc
            ? L.F($"Página {doc.CurrentPage} de {doc.PageCount}") + "  ·  " + doc.ZoomText + "  ·  " + doc.Mode switch
            {
                ViewMode.SinglePage => L.T("Una página"),
                ViewMode.TwoPage => L.T("Dos páginas"),
                ViewMode.Book => L.T("Libro"),
                _ => L.T("Vista continua"),
            }
            : "";
        if (DocumentInfoText.Text != text) DocumentInfoText.Text = text;
    }

    /// <summary>El mensaje que corresponde a lo que se está mirando, cuando termina una herramienta o se cambia de pestaña.</summary>
    private void UpdateContextStatus()
    {
        if (Current is not { } doc)
        {
            StatusText.Text = _documents.Count > 0
                ? L.T("Inicio: abra un reciente u otro PDF. Sus documentos siguen en las pestañas de arriba.")
                : L.T("Listo. Abra un PDF con Ctrl+O o arrástrelo a la ventana.");
        }
        else if (doc.Error is { } error)
        {
            StatusText.Text = error;
        }
        else if (doc.IsLoaded)
        {
            StatusText.Text = L.F($"{doc.Title}: {doc.PageCount} páginas") +
                              (doc.HasUnsavedChanges ? L.T(" · tiene cambios sin guardar (Ctrl+S para guardar)") : "");
        }
    }

    // ---------------------------------------------------------------- Miniatura de la página actual

    private ListBox? _thumbList;
    private PageViewModel? _followedPage;
    private DispatcherTimer? _followTimer;

    private void ThumbList_Loaded(object sender, RoutedEventArgs e)
    {
        _thumbList = (ListBox)sender;
        ScheduleFollow();
    }

    private void ThumbList_Unloaded(object sender, RoutedEventArgs e)
    {
        if (_thumbList == sender) _thumbList = null;
    }

    /// <summary>
    /// La miniatura se marca al instante; la lista se mueve hasta ella solo cuando el documento se detiene. Así no se dibujan
    /// miniaturas al pasar de largo, y quien recorre la lista a mano no la pierde mientras siga en la misma página.
    /// </summary>
    private void FollowCurrentPage()
    {
        if (_followTimer is { IsEnabled: true }) ScheduleFollow(); // sigue desplazándose: se espera a que termine
        if (Current?.CurrentPageItem is not { } page || page == _followedPage) return;
        _followedPage = page;
        if (_thumbList is not null) ScheduleFollow();
    }

    private void ScheduleFollow()
    {
        if (_followTimer is null)
        {
            _followTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _followTimer.Tick += (_, _) =>
            {
                _followTimer.Stop();
                if (_thumbList is not { IsVisible: true } list || Current?.CurrentPageItem is not { } page) return;
                if (list.SelectedItem != page) list.SetCurrentValue(Selector.SelectedItemProperty, page);
                list.ScrollIntoView(page);
            };
        }
        _followTimer.Stop();
        _followTimer.Start();
    }
}
