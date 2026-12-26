using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ThorPdf.Core;

namespace ThorPdf.App;

/// <summary>
/// Los trabajos largos. Mientras dura uno se puede seguir leyendo, pasar de página y ampliar, pero no cambiar el documento: el resultado saldría con una parte de antes y
/// otra de después.
/// </summary>
public partial class MainWindow
{
    private static readonly HashSet<ICommand> WhileWorking =
    [
        NavigationCommands.IncreaseZoom, NavigationCommands.DecreaseZoom, NavigationCommands.NextPage, NavigationCommands.PreviousPage, NavigationCommands.FirstPage,
        NavigationCommands.LastPage, AppCommands.FitWidth, AppCommands.FitPage, AppCommands.ActualSize, AppCommands.GoToPage, AppCommands.FullScreen, AppCommands.Shortcuts,
    ];

    private bool _working;
    private readonly WorkIndicator _translation = new(inline: false, withCancel: true) { Margin = new Thickness(2, 8, 2, 0) };
    private DispatcherTimer? _doneTimer;

    /// <summary>Si hay un trabajo que no deja cambiar el documento.</summary>
    internal bool IsWorking => _working;

    private void InitWork()
    {
        CommandManager.AddPreviewCanExecuteHandler(this, (_, e) =>
        {
            // Los que no son de la ventana (mover el cursor, desplazar) siguen igual.
            if (!_working || e.Command is not RoutedCommand command || WhileWorking.Contains(command) || command.OwnerType == typeof(ComponentCommands) || command.OwnerType == typeof(ScrollBar)) return;
            e.CanExecute = false;
            e.Handled = true;
        });
        ViewerArea.PreviewMouseDown += (_, e) => e.Handled |= _working && !MayUseWhileWorking(e.OriginalSource);
        ViewerArea.PreviewMouseUp += (_, e) => e.Handled |= _working && !MayUseWhileWorking(e.OriginalSource);
        ViewerArea.AddHandler(ContextMenuOpeningEvent, new ContextMenuEventHandler((_, e) => e.Handled |= _working), handledEventsToo: true);
        PreviewTextInput += (_, e) => e.Handled |= _working && !MayUseWhileWorking(e.OriginalSource);
        PreviewDragOver += RefuseDrop;
        PreviewDrop += RefuseDrop;

        void RefuseDrop(object sender, DragEventArgs e)
        {
            if (!_working) return;
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        }
    }

    /// <summary>El panel de cada documento se arma de nuevo al cambiar de pestaña: el avance de la traducción pasa al que está a la vista.</summary>
    private void TranslateWork_Loaded(object sender, RoutedEventArgs e)
    {
        if (_translation.Parent is ContentControl before) before.Content = null;
        ((ContentControl)sender).Content = _translation;
    }

    /// <summary>La barra de página y las de desplazamiento.</summary>
    private bool MayUseWhileWorking(object source)
    {
        for (var at = source as DependencyObject; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (at is ScrollBar || ReferenceEquals(at, PagePill)) return true;
        }
        return false;
    }

    /// <summary>Las teclas que solo sirven para leer.</summary>
    private bool RefuseKeyWhileWorking(KeyEventArgs e)
    {
        if (!_working) return false;
        if (e.Key == Key.Escape)
        {
            WorkBar.Cancel();
            return true;
        }
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (MayUseWhileWorking(e.OriginalSource) || (WorkBar.IsKeyboardFocusWithin && key is Key.Enter or Key.Space)) return false;
        return key is not (Key.PageUp or Key.PageDown or Key.Home or Key.End or Key.Up or Key.Down or Key.Left or Key.Right or Key.Tab or Key.F4 or Key.F11
            or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt)
            && !(Keyboard.Modifiers == ModifierKeys.Control && key is Key.Add or Key.Subtract or Key.OemPlus or Key.OemMinus or Key.D0 or Key.D1 or Key.D2 or Key.G);
    }

    /// <summary>Un trabajo sobre el documento, con su avance abajo a la izquierda. Esc o «Cancelar» lo detienen.</summary>
    internal async Task<T> WorkAsync<T>(string title, string first, Func<WorkReport, CancellationToken, Task<T>> work, bool canCancel = true, Window? owner = null, bool inMemory = false)
    {
        if (owner is OrganizerWindow organizer) return await organizer.Work.RunAsync(title, first, work, canCancel, inMemory: inMemory);
        while (WorkBar.IsRunning) await Task.Delay(30); // un guardado que ya estaba en curso
        var focus = Keyboard.FocusedElement;
        HideDone();
        _working = true;
        ToolBars.IsEnabled = DocTabStrip.IsEnabled = false;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            return await WorkBar.RunAsync(title, first, work, canCancel, inMemory: inMemory);
        }
        finally
        {
            _working = false;
            ToolBars.IsEnabled = DocTabStrip.IsEnabled = true;
            CommandManager.InvalidateRequerySuggested();
            if (IsActive && focus is UIElement { IsVisible: true, IsEnabled: true } element && Keyboard.FocusedElement is null or Window) element.Focus();
        }
    }

    /// <summary>Lo que hace el programa de oficina, dicho para quien espera.</summary>
    /// <param name="open">Muestra la ventana que espera. Falso si ya no está.</param>
    internal static void TellOffice(WorkReport show, OfficeState state, string status, OfficeApp app, Func<bool> open)
    {
        if (state == OfficeState.NeedsAnswer) show.NeedsAnswer(L.F($"Microsoft {app} requiere una acción suya para continuar."), L.F($"Mostrar ventana de {app}"), () => open());
        else if (state is OfficeState.MayNeedAnswer or OfficeState.Idle)
        {
            show.NeedsAnswer(state == OfficeState.Idle ? L.T("Office no da señales de avanzar. Puede esperar un poco más o cancelar.") : L.F($"Microsoft {app} podría estar esperando una respuesta suya."),
                L.F($"Mostrar ventana de {app}"), () =>
                {
                    if (!open()) show.Say(L.F($"Microsoft {app} no tiene ninguna ventana abierta. Puede esperar un poco más o cancelar."));
                });
        }
        else show.Say(status);
    }

    /// <summary>Terminó bien: lo dice la barra de estado, con una marca que se va sola.</summary>
    private void ShowDone(string text)
    {
        StatusText.Text = text;
        DoneMark.Visibility = Visibility.Visible;
        _doneTimer ??= NewTimer();
        _doneTimer.Stop();
        _doneTimer.Start();

        DispatcherTimer NewTimer()
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            timer.Tick += (_, _) => HideDone();
            return timer;
        }
    }

    private void HideDone()
    {
        _doneTimer?.Stop();
        DoneMark.Visibility = Visibility.Collapsed;
    }
}
