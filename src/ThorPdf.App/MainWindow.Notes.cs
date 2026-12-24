using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>
/// Notas sobre la página: vista previa al pasar el cursor, tarjeta con el texto completo al hacer clic (arrastrar la mueve) y
/// cambiar o eliminar desde ella. Lo escrito no se pierde: al salir de la tarjeta por cualquier camino se aplica, y Ctrl+Z lo
/// deshace; solo «Cancelar» lo descarta.
/// </summary>
public partial class MainWindow
{
    private DocumentViewModel? _noteDoc;
    private AnnotationInfo? _note;
    private Task<bool>? _finishingNote;

    private bool NoteOpen => _note is not null;

    /// <summary>En la tarjeta hay texto que el documento todavía no tiene.</summary>
    private bool NotePending => _note is { } note && !NoteText.IsReadOnly && Lines(NoteText.Text) != Lines(note.Contents);

    private static string Lines(string text) => text.ReplaceLineEndings("\n");

    // ---------------------------------------------------------------- Encontrar la nota

    /// <summary>El recuadro de un comentario sobre la página tal como se ve (con el giro de la vista).</summary>
    private static Rect OnScreen(HitRect bounds, int rotation, double width, double height)
    {
        var (a, b) = (Turn(bounds.X, bounds.Y), Turn(bounds.X + bounds.Width, bounds.Y + bounds.Height));
        return new Rect(new Point(a.U * width, a.V * height), new Point(b.U * width, b.V * height));

        (double U, double V) Turn(double x, double y) => (((rotation % 4) + 4) % 4) switch
        {
            1 => (1 - y, x),
            2 => (1 - x, 1 - y),
            3 => (y, 1 - x),
            _ => (x, y),
        };
    }

    /// <summary>La nota bajo el punto (la de más arriba). Las respuestas y los estados no cuentan: se ven dentro de la suya.</summary>
    private AnnotationInfo? NoteAt(DocumentViewModel doc, PageViewModel page, Border border, Point at)
    {
        if (_tool != AnnotTool.None || border.ActualWidth <= 0 || doc.PageAnnotations(page) is not { } annots) return null;
        for (int i = annots.Length - 1; i >= 0; i--)
        {
            var a = annots[i];
            if (a.Subtype != 1 || !IsShown(a)) continue;
            var r = OnScreen(a.Bounds, doc.Rotation, border.ActualWidth, border.ActualHeight);
            if (r.Width < 16) r.Inflate((16 - r.Width) / 2, 0); // de lejos el ícono es muy chico para acertarle
            if (r.Height < 16) r.Inflate(0, (16 - r.Height) / 2);
            if (r.Contains(at)) return a;
        }
        return null;
    }

    private static bool IsShown(AnnotationInfo a) => !a.IsHidden && a.State.Length == 0 && (a.ReplyTo < 0 || a.Grouped);

    /// <summary>Comentarios con un texto aparte del dibujo. El de un cuadro de texto o un sello es lo que se ve en la página.</summary>
    private static bool OpensAsNote(int subtype) => subtype is 1 or (>= 4 and <= 12) or 14 or 15;

    // ---------------------------------------------------------------- Vista previa

    private const int PreviewChars = 400;
    private readonly DispatcherTimer _noteTipTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private ToolTip? _noteTip;
    private Border? _noteTipBorder;
    private AnnotationInfo? _noteTipFor;

    private void HoverNote(DocumentViewModel doc, Border border, AnnotationInfo? note)
    {
        if (note == _noteTipFor && border == _noteTipBorder) return;
        HideNoteTip();
        if (note is null || NoteOpen) return;
        _noteTipFor = note;
        _noteTipBorder = border;
        border.MouseLeave += NoteTip_MouseLeave;
        _noteTipTimer.Tick -= NoteTip_Tick;
        _noteTipTimer.Tick += NoteTip_Tick;
        _noteTipTimer.Tag = doc.Rotation;
        _noteTipTimer.Start();
    }

    private void NoteTip_MouseLeave(object sender, MouseEventArgs e) => HideNoteTip();

    private void NoteTip_Tick(object? sender, EventArgs e)
    {
        _noteTipTimer.Stop();
        if (_noteTipFor is not { } note || _noteTipBorder is not { } border) return;
        _noteTip = new ToolTip
        {
            Content = NotePreview(note),
            PlacementTarget = border,
            Placement = PlacementMode.Right,
            PlacementRectangle = OnScreen(note.Bounds, (int)_noteTipTimer.Tag, border.ActualWidth, border.ActualHeight),
            HorizontalOffset = 6,
            IsOpen = true,
        };
    }

    internal static StackPanel NotePreview(AnnotationInfo note)
    {
        var panel = new StackPanel { MaxWidth = 320 };
        string by = CommentEntry.Describe(note);
        if (by.Length > 0) panel.Children.Add(new TextBlock { Text = by, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
        string text = note.Contents.Trim();
        panel.Children.Add(new TextBlock
        {
            Text = text.Length == 0 ? L.T("(nota sin texto)") : text.Length > PreviewChars ? text[..PreviewChars] + "…" : text,
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock { Text = L.T("Clic: abrir · Arrastrar: mover"), FontSize = 11, Opacity = 0.7, Margin = new Thickness(0, 6, 0, 0) });
        return panel;
    }

    private void HideNoteTip()
    {
        _noteTipTimer.Stop();
        if (_noteTip is not null) _noteTip.IsOpen = false;
        if (_noteTipBorder is not null) _noteTipBorder.MouseLeave -= NoteTip_MouseLeave;
        _noteTip = null;
        _noteTipBorder = null;
        _noteTipFor = null;
    }

    // ---------------------------------------------------------------- Tarjeta

    /// <summary>Abre la tarjeta de un comentario, leído otra vez del motor para tener su texto entero.</summary>
    internal async Task OpenNoteAsync(DocumentViewModel doc, AnnotationInfo info)
    {
        HideNoteTip();
        if (!await FinishNoteAsync()) return;
        CommentThread? thread;
        try
        {
            thread = await doc.ReadCommentAsync(info);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException)
        {
            StatusText.Text = ex.Message;
            return;
        }
        if (Current != doc) return;
        if (thread is null)
        {
            StatusText.Text = L.T("El comentario ya no existe; actualice la lista.");
            return;
        }
        ShowNote(doc, thread, thread.Root.Info.Index == info.Index ? thread.Root : thread.Replies.First(r => r.Info.Index == info.Index));
    }

    private void ShowNote(DocumentViewModel doc, CommentThread thread, CommentEntry entry)
    {
        var info = entry.Info;
        _noteDoc = doc;
        _note = info;
        NoteTitle.Text = entry.Header;
        NoteByline.Text = entry.Byline;
        NoteByline.Visibility = entry.HasByline ? Visibility.Visible : Visibility.Collapsed;
        NoteColor.Background = entry.ColorBrush;
        NoteState.Text = entry.StatusToolTip;
        NoteStateBox.Visibility = entry.HasStatus ? Visibility.Visible : Visibility.Collapsed;

        string blocked = !doc.CanAnnotate ? L.T("El autor de este PDF no permite modificar comentarios.")
            : info.IsTextLocked ? L.T("Su autor bloqueó este comentario: se puede leer, pero no cambiar.")
            : info.Incomplete ? L.T("Es demasiado larga para cambiarla aquí sin perder una parte. Se muestra el principio.")
            : "";
        NoteNotice.Text = blocked.Length > 0 ? blocked
            : info.HasFormat ? L.T("Esta nota tiene formato (negritas, colores…) puesto por otro lector. Si cambia el texto, quedará sin ese formato.") : "";
        NoteNoticeBox.Visibility = NoteNotice.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        NoteText.IsReadOnly = blocked.Length > 0;
        NoteText.Text = info.Contents;
        NoteText.IsUndoEnabled = false; // que Ctrl+Z en la tarjeta no vuelva al texto de la nota anterior
        NoteText.IsUndoEnabled = true;
        NoteText.CaretIndex = NoteText.Text.Length;
        NoteText.ScrollToHome();
        AutomationProperties.SetName(NoteText, L.F($"Texto de: {entry.Header}"));
        bool canDelete = doc.CanAnnotate && !info.IsLocked;
        NoteDelete.IsEnabled = canDelete;
        NoteDelete.ToolTip = !canDelete ? L.T("Su autor no permite eliminarlo.")
            : entry.Replies > 0 ? L.F($"Eliminar junto con {entry.Replies} respuestas (Ctrl+Z lo devuelve)") : L.T("Eliminar (Ctrl+Z lo devuelve)");

        NoteReplies.ItemsSource = entry.IsReply ? null : thread.Replies;
        NoteRepliesBox.Visibility = !entry.IsReply && thread.Replies.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NoteRepliesTitle.Text = L.F($"{thread.Replies.Count} respuestas");
        NoteText_TextChanged(NoteText, null);
        NoteCard.Visibility = Visibility.Visible;
        PlaceNoteCard();
        // Al llegar desde el panel la página recién se está acomodando.
        Dispatcher.InvokeAsync(() => { PlaceNoteCard(); if (NoteOpen) NoteText.Focus(); }, DispatcherPriority.Background);
    }

    private void NoteText_TextChanged(object sender, TextChangedEventArgs? e)
    {
        bool changed = NotePending;
        NoteApply.IsEnabled = changed && CanApplyNote;
        NoteApply.Opacity = NoteApply.IsEnabled ? 1 : 0.45;
        NoteApply.Visibility = NoteText.IsReadOnly ? Visibility.Collapsed : Visibility.Visible;
        NoteCancel.Content = changed ? L.T("Cancelar") : L.T("Cerrar");
    }

    /// <summary>Una nota adhesiva vacía no dice nada: para eso está eliminarla. En los demás, quitar el texto es válido.</summary>
    private bool CanApplyNote => _note?.Subtype != 1 || NoteText.Text.Trim().Length > 0;

    /// <summary>La tarjeta va a la derecha de su nota, o a la izquierda si no cabe, siempre entera dentro del visor.</summary>
    private void PlaceNoteCard()
    {
        if (_note is not { } note || _noteDoc is not { } doc) return;
        const double Gap = 10;
        double areaW = ViewerArea.ActualWidth, areaH = ViewerArea.ActualHeight;
        if (areaW <= 0 || areaH <= 0) return;
        double left = 0;
        if (GetScroller() is { } scroller && ViewerArea.IsAncestorOf(scroller)) left = scroller.TransformToAncestor(ViewerArea).Transform(default).X;
        NoteCard.Width = Math.Clamp(areaW - left - 2 * Gap, 200, 340);
        NoteCard.MaxHeight = Math.Max(160, areaH - 2 * Gap);
        NoteCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        // Lo medido incluye el margen, que es justamente donde está ahora.
        double w = NoteCard.Width, h = NoteCard.DesiredSize.Height - NoteCard.Margin.Top;
        double x = left + (areaW - left - w) / 2, y = 24;
        if (note.PageIndex < doc.Pages.Count && _pageElements.TryGetValue(doc.Pages[note.PageIndex], out var page) && page.ActualWidth > 0 && ViewerArea.IsAncestorOf(page))
        {
            var box = page.TransformToAncestor(ViewerArea).TransformBounds(OnScreen(note.Bounds, doc.Rotation, page.ActualWidth, page.ActualHeight));
            x = box.Right + Gap + w <= areaW - Gap ? box.Right + Gap : box.Left - Gap - w >= left + Gap ? box.Left - Gap - w : box.Right + Gap;
            y = box.Top;
        }
        NoteCard.Margin = new Thickness(Math.Clamp(x, left + Gap, Math.Max(left + Gap, areaW - w - Gap)), Math.Clamp(y, Gap, Math.Max(Gap, areaH - h - Gap)), 0, 0);
    }

    private void HideNoteCard()
    {
        bool focused = NoteCard.IsKeyboardFocusWithin;
        _note = null;
        _noteDoc = null;
        NoteCard.Visibility = Visibility.Collapsed;
        NoteReplies.ItemsSource = null;
        if (focused) GetPagesHost()?.Focus();
    }

    /// <summary>Cierra la tarjeta aplicando lo escrito.</summary>
    /// <returns>Falso si no se pudo aplicar: la tarjeta sigue abierta con el texto.</returns>
    private async Task<bool> FinishNoteAsync()
    {
        if (_finishingNote is { } running) return await running;
        if (!NoteOpen) return true;
        if (!NotePending || !CanApplyNote)
        {
            HideNoteCard(); // sin cambios, o se borró todo el texto de una nota: queda como estaba
            return true;
        }
        _finishingNote = ApplyNoteAsync();
        try
        {
            return await _finishingNote;
        }
        finally
        {
            _finishingNote = null;
        }
    }

    private async Task<bool> ApplyNoteAsync()
    {
        if (_note is not { } note || _noteDoc is not { } doc) return true;
        try
        {
            await doc.EditCommentAsync(note, Lines(NoteText.Text));
            HideNoteCard();
            StatusText.Text = L.T("Nota cambiada. Ctrl+Z para deshacer, Ctrl+S para guardar.");
            return true;
        }
        catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.InvalidRequest)
        {
            StatusText.Text = ex.Message + L.T(" Lo escrito sigue en la tarjeta: puede copiarlo.");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or InvalidOperationException)
        {
            StatusText.Text = L.T("No se pudo cambiar la nota. Lo escrito sigue en la tarjeta; si el motor se detuvo, pulse «Reabrir documento» y aplíquelo otra vez.");
        }
        return false;
    }

    /// <summary>Descarta lo escrito y cierra la tarjeta.</summary>
    private void CancelNote() => HideNoteCard();

    private void NoteCancel_Click(object sender, RoutedEventArgs e) => CancelNote();

    private async void NoteApply_Click(object sender, RoutedEventArgs e) => await FinishNoteAsync();

    private async void NoteDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_note is not { } note || _noteDoc is not { } doc) return;
        HideNoteCard();
        await DeleteCommentAsync(doc, note);
    }

    private async void NoteCard_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelNote();
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            await FinishNoteAsync();
        }
    }

    private async Task DeleteCommentAsync(DocumentViewModel doc, AnnotationInfo info)
    {
        try
        {
            await doc.DeleteCommentAsync(info);
            StatusText.Text = L.T("Comentario eliminado. Ctrl+Z lo devuelve; Ctrl+S para guardar.");
        }
        catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.InvalidRequest)
        {
            StatusText.Text = ex.Message;
            _ = doc.LoadCommentsAsync();
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or InvalidOperationException)
        {
            ErrorDialog.Show(this, L.T("No se pudo eliminar el comentario."), ex);
        }
    }

    // ---------------------------------------------------------------- Panel de comentarios

    private void CommentsTab_Selected(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is TabItem && Current is { IsLoaded: true } doc) _ = doc.LoadCommentsAsync();
    }

    private void CommentsRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { IsLoaded: true } doc) _ = doc.LoadCommentsAsync();
    }

    /// <summary>Elegir un comentario (con el ratón o las flechas) muestra su lugar en la página.</summary>
    private void CommentList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: CommentEntry entry }) GoToPage(entry.Info.PageIndex + 1, entry.Info.Bounds.Y);
        e.Handled = true;
    }

    private void CommentList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject from && FindAncestor<Button>(from) is null &&
            FindAncestor<ListBoxItem>(from) is { DataContext: CommentEntry entry }) OpenFromPanel(entry);
    }

    private async void CommentList_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not ListBox { SelectedItem: CommentEntry entry } || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.OriginalSource is DependencyObject from && FindAncestor<Button>(from) is not null) return; // Enter en el botón de eliminar
        if (e.Key is Key.Enter or Key.F2)
        {
            e.Handled = true;
            OpenFromPanel(entry);
        }
        else if (e.Key == Key.Delete)
        {
            e.Handled = true;
            await DeleteFromPanelAsync(entry);
        }
    }

    private void OpenFromPanel(CommentEntry entry)
    {
        if (Current is not { IsLoaded: true } doc) return;
        GoToPage(entry.Info.PageIndex + 1, entry.Info.Bounds.Y);
        if (OpensAsNote(entry.Info.Subtype)) _ = OpenNoteAsync(doc, entry.Info);
        else _ = FinishNoteAsync();
    }

    private async void CommentDelete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is CommentEntry entry) await DeleteFromPanelAsync(entry);
    }

    private async Task DeleteFromPanelAsync(CommentEntry entry)
    {
        if (AnnotatableDocument() is not { } doc) return;
        if (_note is { } open && open.PageIndex == entry.Info.PageIndex && open.Index == entry.Info.Index) HideNoteCard();
        else if (!await FinishNoteAsync()) return;
        await DeleteCommentAsync(doc, entry.Info);
    }
}
