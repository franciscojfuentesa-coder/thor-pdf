using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;

namespace ThorPdf.App;

/// <summary>
/// Pantalla completa: solo el documento. Se sale con Esc, con F11 o con el botón que aparece al acercar el mouse al borde superior.
/// </summary>
public partial class MainWindow
{
    /// <summary>Alto de la zona superior donde el mouse hace aparecer el botón.</summary>
    private const double FullScreenZone = 60;

    public static readonly DependencyProperty IsFullScreenProperty =
        DependencyProperty.Register(nameof(IsFullScreen), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));

    private readonly DispatcherTimer _fullScreenTimer = new();
    private WindowState _stateBeforeFullScreen;
    private WindowStyle _styleBeforeFullScreen;
    private (double Caption, Thickness Border) _chromeBeforeFullScreen;
    private Point _fullScreenPointer;

    public bool IsFullScreen { get => (bool)GetValue(IsFullScreenProperty); private set => SetValue(IsFullScreenProperty, value); }

    private void FullScreen_Executed(object sender, ExecutedRoutedEventArgs e) => SetFullScreen(!IsFullScreen);

    internal void SetFullScreen(bool on)
    {
        if (IsFullScreen == on) return;
        var chrome = WindowChrome.GetWindowChrome(this);
        IsFullScreen = on;
        if (on)
        {
            _stateBeforeFullScreen = WindowState;
            _styleBeforeFullScreen = WindowStyle;
            _chromeBeforeFullScreen = (chrome.CaptionHeight, chrome.ResizeBorderThickness);
            // Sin barra de título no hay zona para arrastrar la ventana: si quedara, el borde superior no recibiría el mouse.
            chrome.CaptionHeight = 0;
            chrome.ResizeBorderThickness = new Thickness(0);
            WindowStyle = WindowStyle.None;
            WindowState = WindowState.Normal; // necesario para cubrir la barra de tareas
            WindowState = WindowState.Maximized;
        }
        else
        {
            (chrome.CaptionHeight, chrome.ResizeBorderThickness) = _chromeBeforeFullScreen;
            WindowStyle = _styleBeforeFullScreen;
            WindowState = _stateBeforeFullScreen;
        }
        ToolBars.Visibility = StatusBarArea.Visibility = TitleBar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        FocusViewer();

        HideFullScreenOverlays();
        if (!on) return;
        _fullScreenPointer = Mouse.GetPosition(RootGrid);
        Reveal(FullScreenHint);
        UIElementAutomationPeer.CreatePeerForElement(FullScreenHintText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        HideFullScreenOverlaysAfter(TimeSpan.FromSeconds(3.5));
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        // Con el botón apretado se está seleccionando o dibujando: la barra no aparece encima.
        if (e.LeftButton != MouseButtonState.Pressed) PageBarPointerMoved(e.GetPosition(ViewerArea));
        if (!IsFullScreen) return;
        var pointer = e.GetPosition(RootGrid);
        if (pointer == _fullScreenPointer) return; // WPF también avisa cuando cambia lo que hay debajo, sin mover el mouse
        _fullScreenPointer = pointer;
        FullScreenPointerMoved(pointer.Y);
    }

    internal void FullScreenPointerMoved(double y)
    {
        if (!IsFullScreen || (y > FullScreenZone && !FullScreenExit.IsMouseOver)) return;
        FullScreenHint.Visibility = Visibility.Collapsed;
        if (FullScreenExit.Visibility != Visibility.Visible) Reveal(FullScreenExit);
        HideFullScreenOverlaysAfter(TimeSpan.FromSeconds(2.5));
    }

    private void HideFullScreenOverlaysAfter(TimeSpan delay)
    {
        _fullScreenTimer.Stop();
        _fullScreenTimer.Interval = delay;
        _fullScreenTimer.Tick -= FullScreenTimer_Tick;
        _fullScreenTimer.Tick += FullScreenTimer_Tick;
        _fullScreenTimer.Start();
    }

    private void FullScreenTimer_Tick(object? sender, EventArgs e)
    {
        if (FullScreenExit.IsMouseOver || FullScreenExit.IsKeyboardFocusWithin) return; // sigue apuntándolo: se revisa en el próximo aviso
        HideFullScreenOverlays();
    }

    private void HideFullScreenOverlays()
    {
        _fullScreenTimer.Stop();
        FullScreenHint.Visibility = FullScreenExit.Visibility = Visibility.Collapsed;
    }

    private static void Reveal(FrameworkElement element)
    {
        element.Visibility = Visibility.Visible;
        if (SystemParameters.ClientAreaAnimation) element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
    }
}
