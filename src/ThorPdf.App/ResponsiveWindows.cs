using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace ThorPdf.App;

/// <summary>
/// Regla común para todas las ventanas secundarias (diálogos y avisos propios): al abrirse se ajustan a la pantalla en
/// la que están (nunca más grandes que su área útil), quedan dentro de ella, se pueden cambiar de tamaño y, si el
/// contenido no cabe, aparece una barra de desplazamiento mientras los botones siguen visibles abajo.
/// </summary>
internal static class ResponsiveWindows
{
    private static readonly DependencyProperty AppliedProperty =
        DependencyProperty.RegisterAttached("ResponsiveApplied", typeof(bool), typeof(ResponsiveWindows));

    public static void Register() =>
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded));

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Window window || window is MainWindow || (bool)window.GetValue(AppliedProperty)) return;
        window.SetValue(AppliedProperty, true);
        Apply(window);
    }

    public static void Apply(Window window, Rect? area = null)
    {
        Rect work = area ?? WorkArea(window);
        window.MaxWidth = Math.Max(320, work.Width - 16);
        window.MaxHeight = Math.Max(240, work.Height - 16);

        // Diálogos armados como «contenido + fila de botones al final»: los botones se fijan abajo y el resto se desplaza.
        if (window.Content is StackPanel { Children.Count: >= 2 } stack &&
            stack.Children[^1] is StackPanel { Orientation: Orientation.Horizontal } buttons && buttons.Children.OfType<Button>().Any())
        {
            var margin = stack.Margin;
            stack.Children.Remove(buttons);
            stack.Margin = new Thickness(0, 0, 4, 0);
            window.Content = null;
            var dock = new DockPanel { Margin = margin, LastChildFill = true };
            DockPanel.SetDock(buttons, Dock.Bottom);
            dock.Children.Add(buttons);
            dock.Children.Add(new ScrollViewer
            {
                Content = stack,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
            });
            window.Content = dock;
        }

        if (window.ResizeMode == ResizeMode.NoResize) window.ResizeMode = ResizeMode.CanResize;
        window.UpdateLayout();
        if (window.MinWidth < 1) window.MinWidth = Math.Min(window.ActualWidth, 320);
        if (window.MinHeight < 1) window.MinHeight = Math.Min(window.ActualHeight, 180);

        // Dentro del área útil de la pantalla (por si el diálogo se centró sobre una ventana a medio salir de ella).
        if (window.Left + window.ActualWidth > work.Right) window.Left = work.Right - window.ActualWidth;
        if (window.Top + window.ActualHeight > work.Bottom) window.Top = work.Bottom - window.ActualHeight;
        if (window.Left < work.Left) window.Left = work.Left;
        if (window.Top < work.Top) window.Top = work.Top;
    }

    /// <summary>
    /// La ventana principal parte con un tamaño fijo. En una pantalla Full HD al 150 % o más no cabe, y al centrarla la barra de título,
    /// con las pestañas y el botón Cerrar, quedaba por encima del borde. Solo se corrige al abrir; después manda el usuario.
    /// </summary>
    public static void KeepOnScreen(Window window, Rect? area = null)
    {
        if (window.WindowState != WindowState.Normal) return;
        Rect work = area ?? WorkArea(window);
        double width = Math.Max(window.MinWidth, Math.Min(window.Width, work.Width)), height = Math.Max(window.MinHeight, Math.Min(window.Height, work.Height));
        if (width == window.Width && height == window.Height) return;
        window.Width = width;
        window.Height = height;
        window.Left = work.Left + Math.Max(0, (work.Width - width) / 2);
        window.Top = work.Top + Math.Max(0, (work.Height - height) / 2);
    }

    /// <summary>Área útil (sin la barra de tareas) del monitor donde está la ventana, en unidades de WPF.</summary>
    private static Rect WorkArea(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        IntPtr monitor = handle != IntPtr.Zero ? MonitorFromWindow(handle, 2 /* MONITOR_DEFAULTTONEAREST */) : IntPtr.Zero;
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return SystemParameters.WorkArea;
        var source = PresentationSource.FromVisual(window);
        Matrix fromDevice = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var topLeft = fromDevice.Transform(new Point(info.rcWork.Left, info.rcWork.Top));
        var bottomRight = fromDevice.Transform(new Point(info.rcWork.Right, info.rcWork.Bottom));
        return new Rect(topLeft, bottomRight);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
}
