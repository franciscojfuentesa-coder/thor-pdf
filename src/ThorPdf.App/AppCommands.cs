using System.Windows.Input;

namespace ThorPdf.App;

public static class AppCommands
{
    public static readonly RoutedUICommand Highlight = new(L.T("Resaltar"), nameof(Highlight), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.H, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand Underline = new(L.T("Subrayar"), nameof(Underline), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.U, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand StrikeOut = new(L.T("Tachar"), nameof(StrikeOut), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.X, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand StickyNote = new(L.T("Nota adhesiva"), nameof(StickyNote), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.N, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand Draw = new(L.T("Dibujo a mano alzada"), nameof(Draw), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.D, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand OrganizePages = new(L.T("Organizar páginas"), nameof(OrganizePages), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.O, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand CloseTab = new(L.T("Cerrar pestaña"), nameof(CloseTab), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.W, ModifierKeys.Control), new KeyGesture(Key.F4, ModifierKeys.Control) });

    public static readonly RoutedUICommand ReopenTab = new(L.T("Volver a abrir la pestaña cerrada"), nameof(ReopenTab), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.T, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand MoveTabLeft = new(L.T("Mover la pestaña a la izquierda"), nameof(MoveTabLeft), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.PageUp, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand MoveTabRight = new(L.T("Mover la pestaña a la derecha"), nameof(MoveTabRight), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.PageDown, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand FitWidth = new(L.T("Ajustar al ancho"), nameof(FitWidth), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.D2, ModifierKeys.Control) });

    public static readonly RoutedUICommand FitPage = new(L.T("Ajustar a la página"), nameof(FitPage), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.D0, ModifierKeys.Control) });

    public static readonly RoutedUICommand ActualSize = new(L.T("Tamaño real"), nameof(ActualSize), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.D1, ModifierKeys.Control) });

    public static readonly RoutedUICommand CopyPageText = new(L.T("Copiar texto de la página"), nameof(CopyPageText), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.C, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand RotateRight = new(L.T("Girar a la derecha"), nameof(RotateRight), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.R, ModifierKeys.Control) });

    public static readonly RoutedUICommand RotateLeft = new(L.T("Girar a la izquierda"), nameof(RotateLeft), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.R, ModifierKeys.Control | ModifierKeys.Shift) });

    public static readonly RoutedUICommand Properties = new(L.T("Propiedades"), nameof(Properties), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.D, ModifierKeys.Control) });

    public static readonly RoutedUICommand ToggleSidePanel = new(L.T("Panel lateral"), nameof(ToggleSidePanel), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.F4) });

    public static readonly RoutedUICommand FindNext = new(L.T("Siguiente coincidencia"), nameof(FindNext), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.F3) });

    public static readonly RoutedUICommand FindPrevious = new(L.T("Coincidencia anterior"), nameof(FindPrevious), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.F3, ModifierKeys.Shift) });

    public static readonly RoutedUICommand GoToPage = new(L.T("Ir a una página"), nameof(GoToPage), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.G, ModifierKeys.Control) });

    public static readonly RoutedUICommand Back = new(L.T("Atrás"), nameof(Back), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.Left, ModifierKeys.Alt) });

    public static readonly RoutedUICommand Forward = new(L.T("Adelante"), nameof(Forward), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.Right, ModifierKeys.Alt) });

    public static readonly RoutedUICommand Shortcuts = new(L.T("Atajos de teclado"), nameof(Shortcuts), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.F1, ModifierKeys.Control) });

    public static readonly RoutedUICommand About = new(L.T("Acerca de"), nameof(About), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.F1) });

    public static readonly RoutedUICommand Preferences = new(L.T("Preferencias"), nameof(Preferences), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.OemComma, ModifierKeys.Control, "Ctrl+,") });

    public static readonly RoutedUICommand Security = new(L.T("Seguridad"), nameof(Security), typeof(AppCommands));

    public static readonly RoutedUICommand FullScreen = new(L.T("Pantalla completa"), nameof(FullScreen), typeof(AppCommands),
        new InputGestureCollection { new KeyGesture(Key.F11) });
}
