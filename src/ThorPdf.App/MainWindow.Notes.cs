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
    private bool NotePending => NoteTextChanged || NoteReplyWritten;

    private bool NoteTextChanged => _note is { } note && !NoteText.IsReadOnly && Lines(NoteText.Text) != Lines(note.Contents);

    /// <summary>Hay una respuesta escrita y sin enviar.</summary>
    private bool NoteReplyWritten => NoteOpen && NoteReplyBox.Visibility == Visibility.Visible && NoteReply.Text.Trim().Length > 0;

    private static string Lines(string text) => text.ReplaceLineEndings("\n");

    // ---------------------------------------------------------------- Encontrar la nota

    /// <summary>El recuadro de un comentario sobre la página tal como se ve (con el giro de la vista).</summary>
    private static Rect OnScreen(HitRect bounds, int rotation, double width, double height)
    {
        var (a, b) = (PageViewModel.Rotate(bounds.X, bounds.Y, rotation), PageViewModel.Rotate(bounds.X + bounds.Width, bounds.Y + bounds.Height, rotation));
        return new Rect(new Point(a.U * width, a.V * height), new Point(b.U * width, b.V * height));
    }

    /// <summary>La nota bajo el punto (la de más arriba). Las respuestas y los estados no cuentan: se ven dentro de la suya.</summary>
    private AnnotationInfo? NoteAt(DocumentViewModel doc, PageViewModel page, Border border, Point at)
    {
        if (_tool != AnnotTool.None || border.ActualWidth <= 0 || doc.PageAnnotations(page) is not { } annots) return null;
        var hidden = doc.HiddenNotes(annots);
        for (int i = annots.Length - 1; i >= 0; i--)
        {
            var a = annots[i];
            if (a.Subtype != 1 || !IsShown(a) || hidden.Contains(a.Index)) continue;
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
        panel.SetResourceReference(FrameworkElement.LayoutTransformProperty, ThorTheme.CommentScaleKey);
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

    private CommentThread? _noteThread;
    private bool _noteWide = Preferences.NoteCardWide;

    private void ShowNote(DocumentViewModel doc, CommentThread thread, CommentEntry entry)
    {
        var info = entry.Info;
        bool same = _note is { } before && before.PageIndex == info.PageIndex && before.Index == info.Index && NoteCard.IsVisible;
        _noteDoc = doc;
        _note = info;
        _noteThread = thread;
        NoteTitle.Text = entry.Header;
        NoteByline.Text = entry.Byline;
        NoteByline.Visibility = entry.HasByline ? Visibility.Visible : Visibility.Collapsed;
        NoteColor.Background = entry.ColorBrush;
        NoteColorButton.Visibility = entry.IsReply ? Visibility.Collapsed : Visibility.Visible;
        NoteColorButton.IsEnabled = doc.CanAnnotate && info.Subtype == 1 && !info.IsLocked;
        NoteColorButton.ToolTip = info.Subtype != 1 ? L.T("El color solo se puede cambiar en las notas.")
            : !doc.CanAnnotate ? L.T("El autor de este PDF no permite modificar comentarios.")
            : info.IsLocked ? L.T("Su autor bloqueó este comentario: se puede leer, pero no cambiar.") : L.T("Cambiar el color de la nota");
        string color = NoteColors().FirstOrDefault(c => c.Rgb == info.Rgb).Name ?? "";
        AutomationProperties.SetName(NoteColorButton, color.Length > 0 ? L.F($"Color de la nota: {color}") : L.T("Color de la nota"));
        ShowNoteState(entry, keepOpen: same);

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

        // Responder y resolver agregan notas nuevas: un comentario bloqueado lo admite; uno de solo lectura, no.
        bool canAnswer = doc.CanAnnotate && (info.Flags & 64) == 0, canDelete = doc.CanAnnotate && !info.IsLocked;
        string no = !doc.CanAnnotate ? L.T("El autor de este PDF no permite modificar comentarios.") : L.T("Su autor bloqueó este comentario: se puede leer, pero no cambiar.");
        NoteDelete.IsEnabled = canDelete;
        NoteDelete.ToolTip = !canDelete ? L.T("Su autor no permite eliminarlo.")
            : entry.Replies > 0 ? L.F($"Eliminar junto con {entry.Replies} respuestas (Ctrl+Z lo devuelve)") : L.T("Eliminar (Ctrl+Z lo devuelve)");
        NoteReplyButton.IsEnabled = NoteResolve.IsEnabled = NoteStates.IsEnabled = canAnswer;
        NoteReplyButton.ToolTip = canAnswer ? L.T("Escribir una respuesta") : no;
        NoteStates.Visibility = NoteResolve.Visibility = entry.IsReply ? Visibility.Collapsed : Visibility.Visible;
        NoteResolve.Content = entry.IsResolved ? L.T("Reabrir") : L.T("Resolver");
        Ui.SetGlyph(NoteResolve, entry.ResolveGlyph);
        NoteResolve.ToolTip = !canAnswer ? no : entry.IsResolved ? L.T("Vuelve a quedar pendiente; el historial se conserva") : L.T("Lo marca como resuelto; no se elimina y se puede reabrir");

        NoteReplies.ItemsSource = entry.IsReply ? null : thread.Replies.Select(r => r with
        {
            CanEdit = doc.CanAnnotate && !r.Info.IsTextLocked && !r.Info.Incomplete,
            CanDelete = doc.CanAnnotate && !r.Info.IsLocked,
        }).ToList();
        NoteRepliesBox.Visibility = !entry.IsReply && thread.Replies.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NoteRepliesTitle.Text = L.F($"{thread.Replies.Count} respuestas");
        NoteBack.Visibility = entry.IsReply ? Visibility.Visible : Visibility.Collapsed;
        HideReplyBox();
        if (!same) NoteBody.ScrollToTop();
        NoteText_TextChanged(NoteText, null);
        NoteCard.Visibility = Visibility.Visible;
        ShowNoteSize();
        doc.SelectComment(info);
        PlaceNoteCard();
        // Al llegar desde el panel la página recién se está acomodando.
        Dispatcher.InvokeAsync(() =>
        {
            PlaceNoteCard();
            if (NoteOpen && !NoteCard.IsKeyboardFocusWithin) NoteText.Focus();
        }, DispatcherPriority.Background);
    }

    /// <summary>El estado que vale, quién lo puso y, si hubo varios, el historial.</summary>
    private void ShowNoteState(CommentEntry entry, bool keepOpen)
    {
        NoteStateRow.Visibility = entry.HasStatus ? Visibility.Visible : Visibility.Collapsed;
        NoteState.Text = entry.StatusToolTip;
        NoteStateTick.Visibility = entry.IsResolved ? Visibility.Visible : Visibility.Collapsed;
        NoteStateTick.Text = entry.StatusGlyph;
        bool done = entry.IsResolved && !entry.IsDismissed;
        NoteStateTick.SetResourceReference(TextBlock.ForegroundProperty, done ? "Thor.Ok" : "Thor.SubText");
        NoteStateBox.SetResourceReference(Border.BackgroundProperty, done ? "Thor.OkSoft" : "Thor.Field");
        NoteState.SetResourceReference(TextBlock.ForegroundProperty, done ? "Thor.Ok" : "Thor.Text");
        var history = entry.History.Where(h => CommentEntry.StateName(h.State).Length > 0).ToList();
        NoteHistoryButton.Visibility = history.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        NoteHistoryButton.Content = L.F($"Historial ({history.Count})");
        NoteHistory.ItemsSource = history.Select(h => CommentEntry.Describe(h) is { Length: > 0 } by ? CommentEntry.StateName(h.State) + " · " + by : CommentEntry.StateName(h.State)).ToList();
        if (!keepOpen || history.Count < 2) NoteHistory.Visibility = Visibility.Collapsed;
        Ui.SetGlyph(NoteHistoryButton, NoteHistory.Visibility == Visibility.Visible ? "\uE70D" : "\uE76C");
    }

    private void NoteHistory_Click(object sender, RoutedEventArgs e)
    {
        NoteHistory.Visibility = NoteHistory.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        Ui.SetGlyph(NoteHistoryButton, NoteHistory.Visibility == Visibility.Visible ? "\uE70D" : "\uE76C");
        PlaceNoteCard();
    }

    private void NoteText_TextChanged(object sender, TextChangedEventArgs? e)
    {
        NotePendingBar.Visibility = NotePending ? Visibility.Visible : Visibility.Collapsed;
        NoteApply.IsEnabled = NotePending && CanApplyNote;
        NoteApply.Opacity = NoteApply.IsEnabled ? 1 : 0.45;
        NoteApply.Content = NoteReplyWritten && !NoteTextChanged ? L.T("Responder") : L.T("Aplicar");
        if (e is not null) PlaceNoteCard(); // creció o se achicó: que siga entera a la vista
    }

    /// <summary>Una nota adhesiva vacía no dice nada: para eso está eliminarla. En los demás, quitar el texto es válido.</summary>
    private bool CanApplyNote => !NoteTextChanged || _note?.Subtype != 1 || NoteText.Text.Trim().Length > 0;

    private void NoteWiden_Click(object sender, RoutedEventArgs e)
    {
        Preferences.NoteCardWide = _noteWide = !_noteWide;
        ShowNoteSize();
        PlaceNoteCard();
    }

    /// <summary>Los mismos colores con que se crean las notas (la herramienta «Color de los comentarios»).</summary>
    private IEnumerable<(string Name, int Rgb)> NoteColors() =>
        new[] { ColorYellow, ColorGreen, ColorBlue, ColorPink, ColorRed, ColorBlack }.Select(m => (((string)m.Header).Replace("_", "", StringComparison.Ordinal), Convert.ToInt32((string)m.Tag, 16)));

    private void NoteColor_Click(object sender, RoutedEventArgs e)
    {
        if (_note is not { } note) return;
        var menu = new ContextMenu { PlacementTarget = NoteColorButton, Placement = PlacementMode.Bottom };
        foreach (var (name, rgb) in NoteColors())
        {
            var swatch = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0), Background = new SolidColorBrush(ThorTheme.ToColor((uint)rgb)) };
            swatch.SetResourceReference(Border.BorderBrushProperty, "Thor.SubText");
            var item = new MenuItem
            {
                Header = new StackPanel { Orientation = Orientation.Horizontal, Children = { swatch, new TextBlock { Text = name } } },
                IsChecked = note.Rgb == rgb, IsEnabled = note.Rgb != rgb, Tag = rgb,
            };
            AutomationProperties.SetName(item, name);
            item.Click += async (_, _) => await RecolorNoteAsync((uint)rgb);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    /// <summary>Cambia el color de la nota abierta, que sigue abierta. Lo que se estuviera escribiendo se aplica antes.</summary>
    internal async Task RecolorNoteAsync(uint rgb)
    {
        if (_noteDoc is not { } doc || !await ApplyPendingAsync() || _note is not { } note) return;
        try
        {
            await doc.RecolorAsync(note, rgb);
            StatusText.Text = L.T("Color de la nota cambiado. Ctrl+Z para deshacer, Ctrl+S para guardar.");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or InvalidOperationException)
        {
            StatusText.Text = ex.Message;
            return;
        }
        await ReloadNoteAsync();
    }

    private void ShowNoteSize()
    {
        Ui.SetGlyph(NoteWiden, _noteWide ? "\uE73F" : "\uE740");
        NoteWiden.ToolTip = _noteWide ? L.T("Tamaño normal") : L.T("Ampliar la tarjeta");
        AutomationProperties.SetName(NoteWiden, (string)NoteWiden.ToolTip);
        NoteText.MaxHeight = _noteWide ? 460 : 220;
        NoteText.MinHeight = _noteWide ? 180 : 72;
    }

    /// <summary>Cambió su contenido (historial, respuestas, texto): recién ahora se sabe cuánto mide.</summary>
    private void NoteCard_SizeChanged(object sender, SizeChangedEventArgs e) => PlaceNoteCard();

    /// <summary>
    /// La tarjeta va donde quepa sin tapar su nota ni la barra de página: a la derecha, a la izquierda, debajo o encima. Si no cabe
    /// en ningún lado, se acomoda dentro del visor y su contenido se desplaza.
    /// </summary>
    private void PlaceNoteCard()
    {
        if (_note is not { } note || _noteDoc is not { } doc) return;
        const double Gap = 10;
        double areaW = ViewerArea.ActualWidth, areaH = ViewerArea.ActualHeight;
        if (areaW <= 0 || areaH <= 0) return;
        double left = 0;
        if (GetScroller() is { } scroller && ViewerArea.IsAncestorOf(scroller)) left = scroller.TransformToAncestor(ViewerArea).Transform(default).X;
        // Abajo, hasta la barra de página, aunque en este momento esté oculta: vuelve al acercar el mouse.
        double floor = PagePill.ActualHeight > 0 && PagePill.IsVisible ? areaH - PagePill.ActualHeight - PagePill.Margin.Bottom - 8 : areaH - Gap;
        // Con letras grandes en una ventana chica, manda que se vean enteros los botones: se agrandan solo hasta donde caben.
        double spaceW = Math.Max(200, areaW - left - 2 * Gap), spaceH = Math.Max(120, floor - Gap);
        double scale = Math.Max(1, Math.Min(ThorTheme.CommentScale(Preferences.CommentSize), Math.Min(spaceW / 300, spaceH / 200)));
        NoteScale.ScaleX = NoteScale.ScaleY = scale;
        double w = Math.Min(spaceW, (_noteWide ? 620 : 340) * scale);
        NoteCard.Width = w;
        NoteCard.MaxHeight = spaceH;
        NoteCard.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        // Lo medido incluye el margen, que es justamente donde está ahora.
        double h = Math.Min(NoteCard.MaxHeight, NoteCard.DesiredSize.Height - NoteCard.Margin.Top);
        double minX = left + Gap, maxX = Math.Max(minX, areaW - w - Gap), maxY = Math.Max(Gap, floor - h);
        double x = left + (areaW - left - w) / 2, y = 24;
        if (note.PageIndex < doc.Pages.Count && _pageElements.TryGetValue(doc.Pages[note.PageIndex], out var page) && page.ActualWidth > 0 && ViewerArea.IsAncestorOf(page))
        {
            var box = page.TransformToAncestor(ViewerArea).TransformBounds(OnScreen(note.Bounds, doc.Rotation, page.ActualWidth, page.ActualHeight));
            double beside = Math.Clamp(box.Top, Gap, maxY), along = Math.Clamp(box.Left, minX, maxX);
            (x, y) = box.Right + Gap <= maxX && box.Right + Gap >= minX ? (box.Right + Gap, beside)
                : box.Left - Gap - w >= minX && box.Left - Gap - w <= maxX ? (box.Left - Gap - w, beside)
                : box.Bottom + Gap <= maxY && box.Bottom + Gap >= Gap ? (along, box.Bottom + Gap)
                : box.Top - Gap - h >= Gap && box.Top - Gap - h <= maxY ? (along, box.Top - Gap - h)
                : (box.Right + Gap, beside);
        }
        NoteCard.Margin = new Thickness(Math.Clamp(x, minX, maxX), Math.Clamp(y, Gap, maxY), 0, 0);
    }

    private void HideNoteCard()
    {
        bool focused = NoteCard.IsKeyboardFocusWithin;
        _note = null;
        _noteDoc = null;
        _noteThread = null;
        HideReplyBox();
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
        if (!await ApplyPendingAsync()) return false;
        HideNoteCard();
        return true;
    }

    /// <summary>Pasa al documento el texto cambiado y la respuesta escrita, sin cerrar la tarjeta.</summary>
    private async Task<bool> ApplyPendingAsync()
    {
        if (_note is not { } note || _noteDoc is not { } doc) return true;
        try
        {
            if (NoteTextChanged)
            {
                string text = Lines(NoteText.Text);
                await doc.EditCommentAsync(note, text);
                _note = note = note with { Contents = text };
                StatusText.Text = L.T("Nota cambiada. Ctrl+Z para deshacer, Ctrl+S para guardar.");
            }
            if (NoteReplyWritten)
            {
                await doc.ReplyAsync(note, Lines(NoteReply.Text).Trim());
                HideReplyBox();
                StatusText.Text = L.T("Respuesta agregada. Ctrl+Z para deshacer, Ctrl+S para guardar.");
            }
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

    /// <summary>Vuelve a leer la conversación y la muestra en la misma tarjeta.</summary>
    private async Task ReloadNoteAsync(AnnotationInfo? show = null)
    {
        if ((show ?? _note) is not { } note || _noteDoc is not { } doc) return;
        try
        {
            // Por su lugar y no por su texto: pudo cambiar al deshacer.
            if (await doc.ReadCommentAsync(note with { Incomplete = true }) is { } thread && _noteDoc == doc)
            {
                ShowNote(doc, thread, thread.Root.Info.Index == note.Index ? thread.Root : thread.Replies.First(r => r.Info.Index == note.Index));
                return;
            }
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException)
        {
            StatusText.Text = ex.Message;
        }
        HideNoteCard();
    }

    // ---------------------------------------------------------------- Responder y resolver

    private void HideReplyBox()
    {
        NoteReplyBox.Visibility = Visibility.Collapsed;
        NoteReplyButton.Visibility = Visibility.Visible;
        NoteReply.Clear();
    }

    private void NoteReply_Click(object sender, RoutedEventArgs e)
    {
        NoteReplyBox.Visibility = Visibility.Visible;
        NoteReplyButton.Visibility = Visibility.Collapsed; // se responde con el botón que aparece al escribir
        NoteText_TextChanged(NoteReply, null);
        PlaceNoteCard();
        Dispatcher.InvokeAsync(() =>
        {
            NoteReply.BringIntoView();
            NoteReply.Focus();
        }, DispatcherPriority.Background);
    }

    private async void NoteResolve_Click(object sender, RoutedEventArgs e) => await ToggleResolvedAsync();

    /// <summary>Resuelve o reabre el comentario de la tarjeta, que sigue abierta. Lo que se estuviera escribiendo se aplica antes.</summary>
    private async Task ToggleResolvedAsync()
    {
        if (_noteThread is not { } thread || _noteDoc is not { } doc || !await ApplyPendingAsync() || _note is not { } note) return;
        if (await SetStateAsync(doc, note, thread.Root.IsResolved ? "None" : "Completed")) await ReloadNoteAsync();
    }

    private void NoteStates_Click(object sender, RoutedEventArgs e)
    {
        if (_noteThread is not { } thread) return;
        var menu = new ContextMenu { PlacementTarget = NoteStates, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        FillStates(menu, thread.Root, ChangeStateAsync);
        menu.IsOpen = true;

        async Task ChangeStateAsync(string state)
        {
            if (_noteDoc is not { } doc || !await ApplyPendingAsync() || _note is not { } note) return;
            if (await SetStateAsync(doc, note, state)) await ReloadNoteAsync();
        }
    }

    /// <summary>Clic derecho (o la tecla Menú) en un comentario del panel. Las respuestas no llevan estado.</summary>
    private void CommentList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not ListBox { SelectedItem: CommentEntry { IsReply: false } entry, ContextMenu: { } menu } || Current is not { CanAnnotate: true } doc || (entry.Info.Flags & 64) != 0)
        {
            e.Handled = true;
            return;
        }
        FillStates(menu, entry, async state =>
        {
            if (AnnotatableDocument() != doc) return;
            bool open = _noteDoc == doc && _note is { } note && note.PageIndex == entry.Info.PageIndex && note.Index == entry.Info.Index;
            if (open && !await ApplyPendingAsync()) return;
            if (await SetStateAsync(doc, open && _note is { } now ? now : entry.Info, state) && open) await ReloadNoteAsync();
        });
    }

    /// <summary>Los estados que se pueden elegir; el actual va marcado. Reabrir, solo si tiene alguno.</summary>
    private static void FillStates(ContextMenu menu, CommentEntry entry, Func<string, Task> choose)
    {
        menu.Items.Clear();
        string current = entry.Status?.State ?? "";
        foreach (string state in new[] { "Completed", "Accepted", "Rejected", "Cancelled" })
        {
            var item = new MenuItem { Header = CommentEntry.StateName(state), IsChecked = state == current, IsEnabled = state != current, Tag = state };
            item.ToolTip = state switch
            {
                "Completed" => L.T("Ya se hizo. Queda resuelto."),
                "Accepted" => L.T("De acuerdo, pero falta hacerlo. Sigue pendiente."),
                "Rejected" => L.T("Se revisó y no se hará. Queda resuelto."),
                _ => L.T("Ya no corresponde. Queda resuelto."),
            };
            item.Click += async (_, _) => await choose(state);
            menu.Items.Add(item);
        }
        if (!entry.HasStatus || current is "None" or "Marked") return;
        menu.Items.Add(new Separator());
        var reopen = new MenuItem { Header = L.T("Reabrir"), Tag = "None" };
        reopen.Click += async (_, _) => await choose("None");
        menu.Items.Add(reopen);
    }

    private async Task<bool> SetStateAsync(DocumentViewModel doc, AnnotationInfo info, string state)
    {
        try
        {
            await doc.SetStateAsync(info, state);
            StatusText.Text = state switch
            {
                "Completed" => L.T("Comentario resuelto. Ctrl+Z para deshacer, Ctrl+S para guardar."),
                "None" => L.T("Comentario reabierto. Ctrl+Z para deshacer, Ctrl+S para guardar."),
                _ => L.F($"Estado del comentario: {CommentEntry.StateName(state)}. Ctrl+Z para deshacer, Ctrl+S para guardar."),
            };
            return true;
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or InvalidOperationException)
        {
            StatusText.Text = ex.Message;
            return false;
        }
    }

    private async void ReplyEdit_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is CommentEntry reply && await ApplyPendingAsync()) await ReloadNoteAsync(reply.Info);
    }

    private async void ReplyDelete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not CommentEntry reply || _noteDoc is not { } doc || !await ApplyPendingAsync()) return;
        if (await DeleteCommentAsync(doc, reply)) await ReloadNoteAsync();
    }

    private async void NoteBack_Click(object sender, RoutedEventArgs e)
    {
        if (_noteThread is { } thread && await ApplyPendingAsync()) await ReloadNoteAsync(thread.Root.Info);
    }

    private async void NoteClose_Click(object sender, RoutedEventArgs e) => await FinishNoteAsync();

    /// <summary>Descarta lo escrito y cierra la tarjeta.</summary>
    private void CancelNote() => HideNoteCard();

    private void NoteCancel_Click(object sender, RoutedEventArgs e) => CancelNote();

    private async void NoteApply_Click(object sender, RoutedEventArgs e) => await FinishNoteAsync();

    private async void NoteDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_note is not { } note || _noteDoc is not { } doc || _noteThread is not { } thread) return;
        var entry = thread.Replies.Prepend(thread.Root).First(c => c.Info.Index == note.Index) with { Info = note };
        if (!await DeleteCommentAsync(doc, entry)) return;
        if (entry.IsReply) await ReloadNoteAsync(thread.Root.Info);
        else HideNoteCard();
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

    /// <summary>Pregunta antes de eliminar un comentario con respuestas; recibe cuántas (las pruebas la reemplazan).</summary>
    internal Func<int, bool>? AskDeleteThread { get; set; }

    /// <returns>Falso si no se eliminó.</returns>
    private async Task<bool> DeleteCommentAsync(DocumentViewModel doc, CommentEntry entry)
    {
        if (entry.Replies > 0 && !(AskDeleteThread?.Invoke(entry.Replies) ?? MessageBox.Show(this,
                L.F($"Este comentario tiene {entry.Replies} respuestas. Si lo elimina, se elimina toda la conversación; Ctrl+Z la devuelve.\n\n¿Eliminarlo?"),
                L.T("Eliminar comentario"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)) return false;
        try
        {
            await doc.DeleteCommentAsync(entry.Info);
            StatusText.Text = L.T("Comentario eliminado. Ctrl+Z lo devuelve; Ctrl+S para guardar.");
            return true;
        }
        catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.InvalidRequest)
        {
            StatusText.Text = ex.Message;
            if (_commentsTab) _ = doc.LoadCommentsAsync();
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or InvalidOperationException)
        {
            ErrorDialog.Show(this, L.T("No se pudo eliminar el comentario."), ex);
        }
        return false;
    }

    // ---------------------------------------------------------------- Panel de comentarios

    private bool _commentsTab;

    private void CommentsTab_Selected(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not TabItem) return;
        _commentsTab = true;
        ShowCommentsPanel();
    }

    private void CommentsTab_Unselected(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not TabItem) return;
        _commentsTab = false;
        ShowCommentsPanel();
    }

    /// <summary>
    /// La lista de comentarios solo existe mientras se ve: con otra sección del panel, con el panel contraído o en otra pestaña se
    /// suelta, y los cambios no la vuelven a leer.
    /// </summary>
    private void ShowCommentsPanel()
    {
        foreach (var doc in _documents)
        {
            if (doc != Current || !_commentsTab || !doc.IsSidePanelOpen) doc.UnloadComments();
            else if (doc.IsLoaded && !doc.HasCommentList) _ = doc.LoadCommentsAsync();
        }
    }

    private void CommentsRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { IsLoaded: true } doc) _ = doc.LoadCommentsAsync();
    }

    /// <summary>Elegir un comentario con el ratón o las flechas muestra su lugar en la página. Si lo eligió la página, solo se trae a la vista.</summary>
    private void CommentList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        e.Handled = true;
        if (sender is not ListBox { SelectedItem: CommentEntry entry } list || Current is { KeepsView: true }) return;
        if (entry.Choosing) return; // al elegir varios, la página se queda donde está
        if (list.IsKeyboardFocusWithin || (list.IsMouseOver && Mouse.LeftButton == MouseButtonState.Pressed)) JumpTo(entry.Info.PageIndex + 1, entry.Info.Bounds.Y);
        else list.ScrollIntoView(entry);
    }

    private void ThreadToggle_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is CommentEntry root && Current is { } doc) doc.ToggleThread(root);
    }

    private async void CommentResolve_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not CommentEntry entry || AnnotatableDocument() is not { } doc) return;
        var cancel = KeepPanelFocus(doc, entry);
        // Con su tarjeta abierta, se resuelve desde ella: así lo que se esté escribiendo se aplica y la tarjeta queda al día.
        if (_noteDoc == doc && _note is { } open && open.PageIndex == entry.Info.PageIndex && open.Index == entry.Info.Index) await ToggleResolvedAsync();
        else if (!await SetStateAsync(doc, entry.Info, entry.IsResolved ? "None" : "Completed")) cancel();
    }

    /// <summary>Con el teclado, el foco sigue en la lista después del cambio, aunque ese comentario ya no esté por el filtro.</summary>
    /// <returns>Lo que hay que llamar si al final no hubo cambio.</returns>
    private Action KeepPanelFocus(DocumentViewModel doc, CommentEntry entry)
    {
        if (Descendants<ListBox>(Tabs).FirstOrDefault(l => l.ItemsSource == doc.Comments) is not { IsKeyboardFocusWithin: true } list) return () => { };
        int index = doc.Comments.IndexOf(entry);
        doc.CommentsShown += Restore;
        return () => doc.CommentsShown -= Restore;

        void Restore()
        {
            doc.CommentsShown -= Restore;
            Dispatcher.InvokeAsync(() =>
            {
                if (list.IsKeyboardFocusWithin || Keyboard.FocusedElement is TextBox || doc.Comments.Count == 0 || index < 0) return;
                if (list.ItemContainerGenerator.ContainerFromIndex(Math.Min(index, doc.Comments.Count - 1)) is ListBoxItem item) item.Focus();
                else list.Focus();
            }, DispatcherPriority.Input);
        }
    }

    // ---------------------------------------------------------------- Ordenar, elegir varios y ocultar

    private void CommentSort_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu || Current is not { } doc) return;
        foreach (var item in menu.Items.OfType<MenuItem>()) item.IsChecked = (string)item.Tag == doc.CommentSort.ToString();
    }

    private void CommentSort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Current is { } doc) doc.CommentSort = Enum.Parse<CommentSort>(tag);
    }

    private void ChooseAll_Click(object sender, RoutedEventArgs e) => Current?.ChooseAll();

    private async void ResolveChosen_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string state }) await SetChosenAsync(resolved: state == "Completed");
    }

    /// <summary>Resuelve o reabre los comentarios elegidos. Si alguno no se puede, no cambia ninguno.</summary>
    private async Task SetChosenAsync(bool resolved)
    {
        if (AnnotatableDocument() is not { } doc || !await FinishNoteAsync()) return;
        try
        {
            int changed = await doc.SetChosenAsync(resolved);
            if (changed == 0) return;
            StatusText.Text = (resolved ? L.F($"Comentarios resueltos: {changed}.") : L.F($"Comentarios reabiertos: {changed}.")) + L.T(" Ctrl+Z los deshace todos juntos, Ctrl+S para guardar.");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or InvalidOperationException)
        {
            StatusText.Text = L.T("No se cambió ninguno de los comentarios elegidos. ") + ex.Message;
            if (_commentsTab && doc.Client is not null) _ = doc.LoadCommentsAsync();
        }
    }

    private void HideComments_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true } doc) return;
        if (doc.HideComments) ShowComments();
        else SetHideComments(doc, true);
    }

    private void ShowComments()
    {
        if (Current is { HideComments: true } doc) SetHideComments(doc, false);
    }

    private async void SetHideComments(DocumentViewModel doc, bool hide)
    {
        if (hide && !await FinishNoteAsync()) return;
        doc.HideComments = hide;
        PlacePageBar();
        ShowPageBar();
        UpdateTools();
        StatusText.Text = hide
            ? L.T("Comentarios ocultos solo en pantalla: siguen en el PDF, al imprimir y al compartirlo.")
            : L.T("Los comentarios se ven otra vez.");
    }

    private void NextPending_Click(object sender, RoutedEventArgs e) => StepPending(1);

    private void PreviousPending_Click(object sender, RoutedEventArgs e) => StepPending(-1);

    /// <summary>Va al siguiente (o anterior) comentario pendiente. Con la tarjeta abierta, muestra ese comentario en ella.</summary>
    private void StepPending(int direction)
    {
        if (Current is not { IsLoaded: true } doc || doc.StepPending(direction) is not { } next) return;
        JumpTo(next.Info.PageIndex + 1, next.Info.Bounds.Y);
        doc.SelectComment(next.Info);
        if (NoteOpen && OpensAsNote(next.Info.Subtype)) _ = OpenNoteAsync(doc, next.Info);
        else _ = FinishNoteAsync();
    }

    // ---------------------------------------------------------------- Responder desde el panel

    private async void CommentReply_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not CommentEntry entry || AnnotatableDocument() is not { } doc) return;
        if (doc.ReplyTarget is { } other && other.Info != entry.Info && !await SendPanelReplyAsync(doc)) return; // otra a medio escribir
        doc.ReplyTarget = entry;
        doc.SelectComment(entry.Info);
    }

    private void PanelReplyBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox { IsVisible: true } box) Dispatcher.InvokeAsync(box.Focus, DispatcherPriority.Input);
    }

    /// <summary>Envía la respuesta escrita en el panel, si hay una.</summary>
    /// <returns>Falso si no se pudo: el texto sigue ahí.</returns>
    private async Task<bool> SendPanelReplyAsync(DocumentViewModel doc)
    {
        if (!doc.HasPendingReply || doc.ReplyTarget is not { } target)
        {
            doc.ReplyTarget = null;
            return true;
        }
        try
        {
            await doc.ReplyAsync(target.Info, Lines(doc.ReplyText).Trim());
            doc.ReplyTarget = null;
            StatusText.Text = L.T("Respuesta agregada. Ctrl+Z para deshacer, Ctrl+S para guardar.");
            if (_noteDoc == doc && _note?.PageIndex == target.Info.PageIndex && !NotePending) await ReloadNoteAsync();
            return true;
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or InvalidOperationException)
        {
            StatusText.Text = ex.Message + L.T(" La respuesta sigue escrita en el panel.");
            return false;
        }
    }

    private async void PanelReplySend_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { } doc) await SendPanelReplyAsync(doc);
    }

    private void PanelReplyCancel_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { } doc) doc.ReplyTarget = null;
    }

    private async void PanelReply_KeyDown(object sender, KeyEventArgs e)
    {
        if (Current is not { } doc) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            doc.ReplyTarget = null;
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            await SendPanelReplyAsync(doc);
        }
    }

    private void CommentList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject from && FindAncestor<Button>(from) is null &&
            FindAncestor<ListBoxItem>(from) is { DataContext: CommentEntry entry })
        {
            if (entry.Choosing) Current?.ToggleChosen(entry);
            else if (Current is not { Choosing: true }) OpenFromPanel(entry); // las respuestas no se eligen: van con su comentario
        }
    }

    private async void CommentList_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not ListBox { SelectedItem: CommentEntry entry } || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.OriginalSource is DependencyObject from && FindAncestor<Button>(from) is not null) return; // Enter en el botón de eliminar
        if (Current is { Choosing: true } choosing)
        {
            if (e.Key is not (Key.Space or Key.Enter or Key.Escape)) return;
            e.Handled = true;
            if (e.Key != Key.Escape && (entry.IsReply || entry.IsBlocked)) return;
            KeepPanelFocus(choosing, entry);
            if (e.Key == Key.Escape) choosing.Choosing = false;
            else choosing.ToggleChosen(entry);
        }
        else if (e.Key is Key.Enter or Key.F2)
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
        JumpTo(entry.Info.PageIndex + 1, entry.Info.Bounds.Y);
        doc.SelectComment(entry.Info);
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
        bool isOpen = _note is { } open && open.PageIndex == entry.Info.PageIndex && open.Index == entry.Info.Index;
        if (!isOpen && !await FinishNoteAsync()) return;
        if (await DeleteCommentAsync(doc, entry) && isOpen) HideNoteCard();
    }
}
