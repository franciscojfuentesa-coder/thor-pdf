using System.Windows.Input;

namespace ThorPdf.App;

public static class AppCommands
{
    public static readonly RoutedUICommand CloseTab = new("Cerrar pestaña", nameof(CloseTab), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.W, ModifierKeys.Control), new KeyGesture(Key.F4, ModifierKeys.Control) });

    public static readonly RoutedUICommand FitWidth = new("Ajustar al ancho", nameof(FitWidth), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.D2, ModifierKeys.Control) });

    public static readonly RoutedUICommand FitPage = new("Ajustar a la página", nameof(FitPage), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.D0, ModifierKeys.Control) });

    public static readonly RoutedUICommand ActualSize = new("Tamaño real", nameof(ActualSize), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.D1, ModifierKeys.Control) });

    public static readonly RoutedUICommand CopyPageText = new("Copiar texto de la página", nameof(CopyPageText), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.C, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand Security = new("Seguridad", nameof(Security), typeof(AppCommands));

    public static readonly RoutedUICommand FullScreen = new("Pantalla completa", nameof(FullScreen), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.F11) });
}
