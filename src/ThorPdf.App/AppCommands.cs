using System.Windows.Input;

namespace ThorPdf.App;

public static class AppCommands
{
    public static readonly RoutedUICommand Highlight = new("Resaltar", nameof(Highlight), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.H, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand Underline = new("Subrayar", nameof(Underline), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.U, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand StrikeOut = new("Tachar", nameof(StrikeOut), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.X, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand StickyNote = new("Nota adhesiva", nameof(StickyNote), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.N, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand Draw = new("Dibujo a mano alzada", nameof(Draw), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.D, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand OrganizePages = new("Organizar páginas", nameof(OrganizePages), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.O, ModifierKeys.Control | ModifierKeys.Shift) });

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

    public static readonly RoutedUICommand RotateRight = new("Girar a la derecha", nameof(RotateRight), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.R, ModifierKeys.Control) });

    public static readonly RoutedUICommand RotateLeft = new("Girar a la izquierda", nameof(RotateLeft), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.R, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand Properties = new("Propiedades", nameof(Properties), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.D, ModifierKeys.Control) });

    public static readonly RoutedUICommand ToggleSidePanel = new("Panel lateral", nameof(ToggleSidePanel), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.F4) });

    public static readonly RoutedUICommand FindNext = new("Siguiente coincidencia", nameof(FindNext), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.F3) });

    public static readonly RoutedUICommand FindPrevious = new("Coincidencia anterior", nameof(FindPrevious), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.F3, ModifierKeys.Shift) });

    public static readonly RoutedUICommand About = new("Acerca de", nameof(About), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.F1) });

    public static readonly RoutedUICommand Preferences = new("Preferencias", nameof(Preferences), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.OemComma, ModifierKeys.Control, "Ctrl+,") });

    public static readonly RoutedUICommand Security = new("Seguridad", nameof(Security), typeof(AppCommands));

    public static readonly RoutedUICommand FullScreen = new("Pantalla completa", nameof(FullScreen), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.F11) });
}
