using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ThorPdf.App;

/// <summary>
/// Barra de título propia (THOR PDF 1.1): botones de la ventana, ajuste al maximizar, menús desplegables de las
/// herramientas y el diseño de ajuste de Windows 11 (Snap Layouts) sobre el botón Maximizar.
/// </summary>
public partial class MainWindow
{
    private const int WM_NCHITTEST = 0x0084;
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int WM_NCLBUTTONUP = 0x00A2;
    private const int WM_NCMOUSELEAVE = 0x02A2;
    private const int HTMAXBUTTON = 9;

    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void MaximizeRestore_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void CloseWindow_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void ToggleMaximize()
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        bool maximized = WindowState == WindowState.Maximized;
        // Maximizada con barra propia, la ventana sobresale de la pantalla el ancho del borde de redimensionado:
        // se compensa para que nada quede cortado.
        RootGrid.Margin = maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
        Ui.SetGlyph(MaximizeButton, maximized ? "\uE923" : "\uE922");
        string label = maximized ? L.T("Restaurar") : L.T("Maximizar");
        MaximizeButton.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(MaximizeButton, label);
    }

    /// <summary>Botones «Formas», «Sello» y color: abren su menú debajo del botón.</summary>
    private void DropDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    /// <summary>Herramientas → Traducir: abre el panel lateral en la traducción.</summary>
    private void OpenTranslatePanel_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } doc)
        {
            StatusText.Text = L.T("Abra un documento para traducir su texto.");
            return;
        }
        doc.IsSidePanelOpen = true;
        Dispatcher.InvokeAsync(() =>
        {
            foreach (var item in Descendants<TabItem>(Tabs))
            {
                if (Equals(item.ToolTip, L.T("Traducir")))
                {
                    item.IsSelected = true;
                    item.Focus();
                    break;
                }
            }
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    /// <summary>
    /// Windows 11 muestra los diseños de ajuste al pasar sobre el botón Maximizar solo si la ventana le dice que ahí
    /// está ese botón (HTMAXBUTTON). El clic se atiende aquí mismo.
    /// </summary>
    private IntPtr TitleBarHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_NCHITTEST:
                bool over = IsOverMaximizeButton(lParam);
                MaximizeButton.Tag = over ? "hover" : null;
                if (over)
                {
                    handled = true;
                    return HTMAXBUTTON;
                }
                break;
            case WM_NCLBUTTONDOWN when wParam.ToInt32() == HTMAXBUTTON:
                handled = true;
                break;
            case WM_NCLBUTTONUP when wParam.ToInt32() == HTMAXBUTTON:
                handled = true;
                ToggleMaximize();
                break;
            case WM_ENDSESSION:
                SessionEndMessage(hwnd, ending: wParam != IntPtr.Zero);
                break;
            case WM_NCMOUSELEAVE:
                MaximizeButton.Tag = null;
                break;
        }
        return IntPtr.Zero;
    }

    private bool IsOverMaximizeButton(IntPtr lParam)
    {
        if (!MaximizeButton.IsVisible) return false;
        long value = lParam.ToInt64();
        var screen = new Point((short)(value & 0xFFFF), (short)((value >> 16) & 0xFFFF));
        try
        {
            Point p = MaximizeButton.PointFromScreen(screen);
            return p.X >= 0 && p.Y >= 0 && p.X < MaximizeButton.ActualWidth && p.Y < MaximizeButton.ActualHeight;
        }
        catch (InvalidOperationException)
        {
            return false; // aún no conectado a la ventana
        }
    }
}
