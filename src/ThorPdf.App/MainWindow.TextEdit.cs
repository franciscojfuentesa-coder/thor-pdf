using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;

namespace ThorPdf.App;

/// <summary>
/// Editar → Editar texto: los párrafos de las páginas visibles se marcan con línea punteada; al hacer clic en uno se
/// escribe libremente en un cuadro donde el texto se acomoda solo dentro del mismo ancho. Al aplicar, el motor
/// reemplaza el párrafo en el documento (pendiente hasta Guardar; Ctrl+Z lo deshace).
/// </summary>
public partial class MainWindow
{
    private DocumentViewModel? _textDoc;
    private TextBlockOverlay? _editingBlock;
    private PageViewModel? _editingPage;
    private bool _signedTextWarned;
    private bool _applyingText;

    private bool InTextEdit => _textDoc is not null;

    private void SetEditingBlock(TextBlockOverlay? block)
    {
        _editingBlock = block;
        if (_textDoc is { } doc) doc.HasOpenParagraph = block is not null;
    }

    private void EditText_Click(object sender, RoutedEventArgs e)
    {
        if (InTextEdit) { EndTextEdit(); return; }
        if (Current is not { IsLoaded: true } doc || _organizing) return;
        if (InFormReview) { StatusText.Text = L.T("Termine primero la revisión de campos (Crear campos o Cancelar)."); return; }
        if (InImageEdit) EndImageEdit();
        if (doc.IsEncrypted)
        {
            ShowError(L.T("El documento está protegido. Quite primero la protección (Proteger → Quitar contraseña) para editar su texto."));
            return;
        }
        if (!doc.CanAnnotate)
        {
            ShowError(L.T("El autor de este PDF no permite modificarlo."));
            return;
        }
        if (doc.Rotation % 4 != 0)
        {
            ShowError(L.T("Para editar texto, vuelva la vista a su posición normal (Inicio → Girar → vista de todas las páginas)."));
            return;
        }
        if (doc.IsSigned && !_signedTextWarned)
        {
            if (MessageBox.Show(this, L.T("Este documento tiene firma digital. Si edita su texto y guarda, la firma dejará de ser válida.\n\n¿Continuar?"),
                    L.T("Editar texto"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }
            _signedTextWarned = true;
        }
        _textDoc = doc;
        TextEditBar.Visibility = Visibility.Visible;
        ShowTextEditIdle();
        foreach (var page in doc.Pages.Where(p => p.IsRealized)) _ = LoadTextBlocksAsync(doc, page);
        StatusText.Text = L.T("Editar texto: haga clic en un párrafo marcado con línea punteada. Esc para terminar.");
    }

    private void ShowTextEditIdle()
    {
        TextEditInfo.Text = L.T("Editar texto: haga clic en un párrafo para escribir en él. El texto se acomoda solo en el mismo ancho.");
        TextFontChip.Visibility = Visibility.Collapsed;
        TextApplyButton.Visibility = Visibility.Collapsed;
        TextCancelButton.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// El contenido de la pestaña se reemplazó (OCR, campos creados): sus páginas son nuevas, así que se vuelven a
    /// marcar los párrafos o imágenes si se estaba en Editar texto o Imágenes.
    /// </summary>
    private void ReloadEditMarks(DocumentViewModel doc)
    {
        if (_textDoc != doc && _imageDoc != doc) return;
        Dispatcher.InvokeAsync(() =>
        {
            foreach (var page in doc.Pages)
            {
                if (!_pageElements.ContainsKey(page)) continue;
                if (_textDoc == doc && page.TextBlocks.Count == 0) _ = LoadTextBlocksAsync(doc, page);
                if (_imageDoc == doc && page.ImageOverlays.Count == 0) _ = LoadImagesAsync(doc, page);
            }
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Marca los párrafos de una página (al entrar en el modo o cuando la página aparece en pantalla).</summary>
    private async Task LoadTextBlocksAsync(DocumentViewModel doc, PageViewModel page)
    {
        try
        {
            var blocks = await doc.GetTextBlocksAsync(page);
            if (_textDoc != doc || !doc.Pages.Contains(page)) return;
            if (_editingPage == page) return; // no se borra el cuadro donde se está escribiendo
            page.TextBlocks.Clear();
            foreach (var b in blocks)
            {
                var overlay = new TextBlockOverlay(b, page.Index);
                overlay.Layout(page.DisplayWidth, page.DisplayHeight, page.WidthPt > 0 ? page.DisplayWidth / page.WidthPt : 1);
                page.TextBlocks.Add(overlay);
            }
            if (blocks.Length == 0 && page.Index + 1 == doc.CurrentPage)
            {
                // También en la barra de Editar texto, que no se sobrescribe con otros mensajes.
                string message = L.F($"La página {page.Index + 1} no tiene texto editable: el texto que se ve es parte de una imagen " +
                                 $"(escaneo, o una copia procesada que convirtió la página en imagen). Puede escribir encima con «Agregar texto».");
                StatusText.Text = message;
                if (_editingBlock is null) TextEditInfo.Text = message;
            }
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException or OperationCanceledException)
        {
            // También en la barra de Editar texto, que no se sobrescribe con otros mensajes.
            string message = L.F($"No se pudieron leer los párrafos de la página {page.Index + 1}: {ex.Message}");
            StatusText.Text = message;
            if (_textDoc == doc && _editingBlock is null) TextEditInfo.Text = message + L.T(" Haga clic en la página para reintentar.");
        }
    }

    private void TextBlock_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TextBlockOverlay block || _textDoc is not { } doc) return;
        e.Handled = true;
        if (_applyingText) return;
        if (_editingBlock is not null && _editingBlock != block)
        {
            _ = ApplyTextEditAsync(); // el párrafo anterior se aplica antes de empezar otro
            return;
        }
        var page = doc.Pages.ElementAtOrDefault(block.PageIndex);
        if (page is null) return;
        SetEditingBlock(block);
        _editingPage = page;
        block.EditText = block.Info.Text;
        block.IsEditing = true;
        TextEditInfo.Text = L.F($"Párrafo · {(block.Info.FontName.Length > 0 ? block.Info.FontName : L.T("fuente del documento"))} · " +
                            $"{block.Info.FontSize:0.#} pt") + (block.Info.MixedStyles ? L.T(" · tenía varios estilos: quedará con uno") : "");
        TextFontChipText.Text = L.T("Escriba libremente: el texto se acomoda en el ancho del párrafo");
        TextFontChip.Visibility = Visibility.Visible;
        TextApplyButton.Visibility = Visibility.Visible;
        TextCancelButton.Visibility = Visibility.Visible;
    }

    private void TextEditor_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox { IsVisible: true } box)
        {
            Dispatcher.InvokeAsync(() =>
            {
                box.Focus();
                box.CaretIndex = box.Text.Length;
            }, System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private void TextEditor_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (!_applyingText) CancelTextEdit();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _ = ApplyTextEditAsync();
            e.Handled = true;
        }
    }

    private void TextApply_Click(object sender, RoutedEventArgs e) => _ = ApplyTextEditAsync();

    private void TextCancel_Click(object sender, RoutedEventArgs e)
    {
        if (!_applyingText) CancelTextEdit();
    }

    private void EndTextEdit_Click(object sender, RoutedEventArgs e) => EndTextEdit();

    /// <summary>Ctrl+Z: deshace la última edición de texto (el motor vuelve a la copia anterior).</summary>
    private async Task UndoTextEditAsync(DocumentViewModel doc)
    {
        if (ParagraphPending)
        {
            StatusText.Text = L.T("Termine primero de editar el párrafo: Ctrl+Enter para aplicar o Esc para cancelar.");
            return;
        }
        if (_editingBlock is not null) CancelTextEdit();
        try
        {
            await doc.UndoTextEditAsync();
            StatusText.Text = L.T("Cambio deshecho.");
            await ReloadPageMarksAsync(doc);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            ErrorDialog.Show(this, L.T("No se pudo deshacer la edición de texto."), ex);
        }
    }

    /// <summary>Tras deshacer o rehacer, los párrafos y las imágenes marcados pueden estar en otro lugar.</summary>
    private async Task ReloadPageMarksAsync(DocumentViewModel doc)
    {
        if (_textDoc != doc && _imageDoc != doc) return;
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
        foreach (var page in doc.Pages.Where(p => p.IsRealized))
        {
            if (_textDoc == doc) _ = LoadTextBlocksAsync(doc, page);
            if (_imageDoc == doc) _ = LoadImagesAsync(doc, page);
        }
    }

    private void CancelTextEdit()
    {
        if (_editingBlock is { } block)
        {
            block.IsEditing = false;
            block.EditText = block.Info.Text;
            if (block.IsNew) _editingPage?.TextBlocks.Remove(block);
        }
        SetEditingBlock(null);
        _editingPage = null;
        if (InTextEdit) ShowTextEditIdle();
        StatusText.Text = L.T("Edición del párrafo cancelada: el documento no cambió.");
    }

    /// <summary>Aplica el párrafo; si ya se está aplicando, devuelve esa misma operación.</summary>
    private Task ApplyTextEditAsync() => _applyingText ? _applying : _applying = ApplyTextEditCoreAsync();

    private async Task ApplyTextEditCoreAsync()
    {
        if (_editingBlock is not { } block || _editingPage is not { } page || _textDoc is not { } doc || _applyingText) return;
        if (block.IsNew)
        {
            await ApplyNewTextAsync(block, page, doc);
            return;
        }
        string newText = block.EditText.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();
        if (newText == block.Info.Text)
        {
            CancelTextEdit();
            StatusText.Text = L.T("Sin cambios en el párrafo.");
            return;
        }
        _applyingText = true;
        TextApplyButton.IsEnabled = false;
        StatusText.Text = L.T("Aplicando el texto…");
        try
        {
            var plan = await doc.PlanFontAsync(page, block.Info, newText);
            if (AskAboutLetters(block.Info.FontName, plan, newText) is not { } onlyMissing) return;
            var result = await doc.ReplaceTextAsync(page, block.Info, newText, PushBelowCheck.IsChecked == true, plan, onlyMissing);
            block.IsEditing = false;
            SetEditingBlock(null);
            _editingPage = null;
            if (InTextEdit)
            {
                ShowTextEditIdle();
                await LoadTextBlocksAsync(doc, page);
            }
            var notes = new List<string>
            {
                result.Undoable
                    ? L.T("Párrafo actualizado; queda pendiente (•) hasta Guardar. Ctrl+Z lo deshace.")
                    : L.T("Párrafo actualizado; queda pendiente (•) hasta Guardar. El documento es tan grande que no " +
                      "quedó memoria para la copia de deshacer: si se equivoca, edítelo de nuevo o cierre sin guardar."),
            };
            if (result.SubstituteFont.Length > 0)
            {
                notes.Add(onlyMissing ? L.F($"Las letras que faltaban en la fuente original quedaron en {result.SubstituteFont}.")
                    : L.F($"La fuente original no tenía todas las letras: se usó {result.SubstituteFont}."));
            }
            if (result.NoRoom)
            {
                notes.Add(L.F($"Ahora ocupa {result.NewLines} líneas (antes {result.OriginalLines}) y lo de abajo no cabe más abajo en esta " +
                          $"página: no se movió. Revise si quedó encimado (Ctrl+Z para deshacer) o acorte el texto."));
            }
            else if (result.MovedBelow > 0)
            {
                notes.Add(L.T("Lo que estaba debajo se corrió para que no se encime."));
            }
            else if (result.NewLines > result.OriginalLines)
            {
                notes.Add(L.F($"Ahora ocupa {result.NewLines} líneas (antes {result.OriginalLines}): revise que no quede encima de lo que está debajo."));
            }
            StatusText.Text = string.Join(" ", notes);
            if (result.NoRoom && _editingBlock is null) TextEditInfo.Text = notes[^1]; // también arriba, donde se está mirando
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException or OperationCanceledException or InvalidOperationException)
        {
            ErrorDialog.Show(this, L.T("No se pudo cambiar el texto del párrafo."), ex);
        }
        finally
        {
            _applyingText = false;
            TextApplyButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// Avisa antes de cambiar la fuente. No pregunta si no falta nada, ni si el reemplazo es la misma fuente: una Arial incompleta por la Arial de Windows, o
    /// una Helvetica que el PDF no trae y que Windows ya mostraba con Arial.
    /// </summary>
    /// <returns>Si se reemplazan solo las letras que faltan; null: seguir editando.</returns>
    private bool? AskAboutLetters(string fontName, DocumentViewModel.FontPlan plan, string text)
    {
        if (plan.Missing.Length == 0) return false;
        if (plan.Only is not { Missing.Length: 0 } only)
        {
            string absent = MissingLettersDialog.Spaced(plan.Only?.Missing ?? plan.Missing);
            StatusText.Text = L.F($"Ninguna fuente de este equipo tiene: {absent}. Quite o cambie esas letras; el documento no se tocó.");
            ShowError(StatusText.Text);
            return null;
        }
        bool canReplaceAll = plan.Whole is { Missing.Length: 0 };
        string family = only.Name.Split(' ')[0];
        if (canReplaceAll && plan.Whole!.Name == only.Name &&
            (fontName.Contains(family, StringComparison.OrdinalIgnoreCase) || (!plan.Partial && family == "Arial" && fontName.StartsWith("Helvetica", StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }
        var choice = MissingLettersDialog.Ask(this, fontName, plan.Partial, plan.Missing, only.Name, text, canReplaceAll);
        if (choice == LetterChoice.KeepEditing) StatusText.Text = L.T("El documento no cambió: puede seguir escribiendo.");
        return choice switch { LetterChoice.OnlyMissing => true, LetterChoice.Whole => false, _ => null };
    }

    private void EndTextEdit(bool askToApply = true)
    {
        if (askToApply && ParagraphPending)
        {
            _ = LeaveTextEditAsync();
            return;
        }
        CancelTextDrag();
        if (_editingBlock is not null) CancelTextEdit();
        if (_textDoc is { } d)
        {
            foreach (var page in d.Pages) page.TextBlocks.Clear();
        }
        _textDoc = null;
        SetAddTextArmed(false);
        TextEditBar.Visibility = Visibility.Collapsed;
        StatusText.Text = L.T("Edición de texto terminada.");
    }

    /// <summary>Clic en la página fuera del cuadro mientras se edita: se aplica el párrafo.</summary>
    private bool CommitTextEditOnPageClick(object originalSource)
    {
        if (_editingBlock is null) return false;
        for (var d = originalSource as DependencyObject; d is not null;
             d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is TextBox { DataContext: TextBlockOverlay }) return false; // dentro del cuadro: se sigue escribiendo
        }
        _ = ApplyTextEditAsync();
        return true;
    }

    // ---------------------------------------------------------------- Mover párrafos

    private TextBlockOverlay? _dragText;
    private PageViewModel? _dragTextPage;
    private FrameworkElement? _dragTextElement;
    private Point _dragTextStart;
    private Point _dragTextOrigin;

    private void TextGrip_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TextBlockOverlay block } grip || _textDoc is not { } doc) return;
        e.Handled = true;
        if (_applyingText || block.IsNew) return;
        if (_editingBlock is not null)
        {
            _ = ApplyTextEditAsync(); // primero se aplica el párrafo que se estaba escribiendo
            return;
        }
        var page = doc.Pages.ElementAtOrDefault(block.PageIndex);
        if (page is null || !_pageElements.TryGetValue(page, out var pageElement)) return;
        _dragText = block;
        _dragTextPage = page;
        _dragTextElement = pageElement;
        _dragTextStart = e.GetPosition(pageElement);
        _dragTextOrigin = new Point(block.Left, block.Top);
        block.IsDragging = true;
        grip.CaptureMouse();
        StatusText.Text = L.T("Moviendo el párrafo: se alinea solo con los demás párrafos (mantenga Alt para moverlo libre).");
    }

    private void TextGrip_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragText is not { } block || _dragTextPage is not { } page || _dragTextElement is not { } pageElement ||
            e.LeftButton != MouseButtonState.Pressed || page.DisplayWidth <= 0 || page.DisplayHeight <= 0) return;
        var p = e.GetPosition(pageElement);
        double left = _dragTextOrigin.X + p.X - _dragTextStart.X, top = _dragTextOrigin.Y + p.Y - _dragTextStart.Y;
        page.Guides.Clear();
        if ((Keyboard.Modifiers & ModifierKeys.Alt) == 0)
        {
            double pad = TextBlockOverlay.Pad, dw = page.DisplayWidth, dh = page.DisplayHeight;
            var infos = page.TextBlocks.Where(t => !t.IsNew).Select(t => t.Info).ToList();
            var (x, y, guides) = ParagraphSnap.Snap(infos, block.Info.Id, (left + pad) / dw, (top + pad) / dh, block.Info.W, block.Info.H,
                8 / dw, 8 / dh, dw, dh);
            left = x * dw - pad;
            top = y * dh - pad;
            foreach (var g in guides) page.Guides.Add(g);
        }
        block.MoveTo(left, top);
    }

    private async void TextGrip_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element) element.ReleaseMouseCapture();
        if (_dragText is not { } block || _dragTextPage is not { } page || _textDoc is not { } doc) return;
        e.Handled = true;
        _dragText = null;
        _dragTextElement = null;
        page.Guides.Clear();
        block.IsDragging = false;
        bool moved = Math.Abs(block.Left - _dragTextOrigin.X) > 1 || Math.Abs(block.Top - _dragTextOrigin.Y) > 1;
        if (!moved || page.DisplayWidth <= 0 || page.DisplayHeight <= 0)
        {
            block.MoveTo(_dragTextOrigin.X, _dragTextOrigin.Y);
            StatusText.Text = L.T("Editar texto: arrastre el asa azul para mover un párrafo, o haga clic en él para escribir.");
            return;
        }
        float x = (float)((block.Left + TextBlockOverlay.Pad) / page.DisplayWidth);
        float y = (float)((block.Top + TextBlockOverlay.Pad) / page.DisplayHeight);
        _applyingText = true;
        StatusText.Text = L.T("Moviendo el párrafo…");
        try
        {
            var result = await doc.MoveTextAsync(page, block.Info, x, y, PushBelowCheck.IsChecked == true);
            StatusText.Text = PlaceNotes(L.T("Párrafo movido"), result);
            if (result.NoRoom) TextEditInfo.Text = L.T("Lo de abajo no cabía más abajo en esta página y no se movió: revise si quedó encimado (Ctrl+Z para deshacer).");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            ErrorDialog.Show(this, L.T("No se pudo mover el párrafo."), ex);
        }
        finally
        {
            _applyingText = false;
            if (_textDoc == doc) await LoadTextBlocksAsync(doc, page);
        }
    }

    /// <summary>Mensaje de la barra de estado después de mover o agregar algo.</summary>
    private static string PlaceNotes(string what, ThorPdf.Core.Ipc.PlaceResult result)
    {
        var notes = new List<string>
        {
            result.Undoable
                ? L.F($"{what}; queda pendiente (•) hasta Guardar. Ctrl+Z lo deshace.")
                : L.F($"{what}; queda pendiente (•) hasta Guardar. El documento es tan grande que no quedó memoria para la copia de deshacer."),
        };
        if (result.SubstituteFont.Length > 0) notes.Add(L.F($"La fuente del texto cercano no tenía todas las letras: se usó {result.SubstituteFont}."));
        if (result.Shrunk) notes.Add(L.T("La imagen se achicó para que cupiera en la página."));
        if (result.NoRoom) notes.Add(L.T("Lo de abajo no cabía más abajo en esta página y no se movió: revise si quedó encimado (Ctrl+Z para deshacer)."));
        else if (result.MovedBelow > 0) notes.Add(L.T("Lo que estaba debajo se corrió para que no se encime."));
        return string.Join(" ", notes);
    }

    // ---------------------------------------------------------------- Agregar texto

    private bool _addTextArmed;
    private ThorPdf.Core.Ipc.TextBlockInfo? _newTextStyle;

    private void AddText_Click(object sender, RoutedEventArgs e)
    {
        if (!InTextEdit) return;
        if (_editingBlock is not null)
        {
            _ = ApplyTextEditAsync();
            return;
        }
        SetAddTextArmed(!_addTextArmed);
    }

    private void SetAddTextArmed(bool armed)
    {
        _addTextArmed = armed;
        AddTextButton.Content = armed ? L.T("Haga clic en la página…") : L.T("Agregar texto");
        if (armed)
        {
            StatusText.Text = L.T("Agregar texto: haga clic donde quiere escribir (se alinea con los párrafos). Esc para cancelar.");
        }
    }

    /// <summary>Clic en la página con «Agregar texto»: abre un cuadro para escribir, alineado con los párrafos.</summary>
    private bool StartAddTextOnPageClick(object sender, MouseButtonEventArgs e)
    {
        if (!_addTextArmed || _textDoc is not { } doc || sender is not Border { DataContext: PageViewModel page } border ||
            page.Owner != doc || page.DisplayWidth <= 0 || page.DisplayHeight <= 0 || page.HeightPt <= 0) return false;
        var p = e.GetPosition(border);
        double dw = page.DisplayWidth, dh = page.DisplayHeight;
        var infos = page.TextBlocks.Where(t => !t.IsNew).Select(t => t.Info).ToList();
        double nx = p.X / dw, ny = p.Y / dh;
        var near = ParagraphSnap.StyleFor(infos, nx, ny);
        double lineH = (near?.FontSize ?? 11) * 1.25 / page.HeightPt;
        var (x, y, _) = ParagraphSnap.Snap(infos, -1, nx, ny, 0.1, lineH, 14 / dw, 14 / dh, dw, dh);
        x = Math.Clamp(x, 0, 0.95);
        y = Math.Clamp(y, 0, 0.97);
        double w = ParagraphSnap.ColumnWidth(infos, x);
        var style = ParagraphSnap.StyleFor(infos, x, y);
        _newTextStyle = style;
        var info = new ThorPdf.Core.Ipc.TextBlockInfo(-1, (float)x, (float)y, (float)w, (float)lineH, "", style?.FontName ?? "Arial",
            style?.FontSize ?? 11, style?.Rgb ?? 0, style?.Bold ?? false, style?.Italic ?? false, 0, false);
        var overlay = new TextBlockOverlay(info, page.Index);
        overlay.Layout(dw, dh, page.WidthPt > 0 ? dw / page.WidthPt : 1);
        overlay.EditText = "";
        page.TextBlocks.Add(overlay);
        SetEditingBlock(overlay);
        _editingPage = page;
        overlay.IsEditing = true;
        SetAddTextArmed(false);
        TextEditInfo.Text = L.F($"Texto nuevo · {(info.FontName.Length > 0 ? info.FontName : "Arial")} · {info.FontSize:0.#} pt");
        TextFontChipText.Text = L.T("Escriba: Enter empieza un párrafo nuevo");
        TextFontChip.Visibility = Visibility.Visible;
        TextApplyButton.Visibility = Visibility.Visible;
        TextCancelButton.Visibility = Visibility.Visible;
        StatusText.Text = L.T("Escriba el texto nuevo. Ctrl+Enter para aplicar, Esc para cancelar.");
        return true;
    }

    private async Task ApplyNewTextAsync(TextBlockOverlay block, PageViewModel page, DocumentViewModel doc)
    {
        string text = block.EditText.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();
        if (text.Trim().Length == 0)
        {
            CancelTextEdit();
            StatusText.Text = L.T("No se escribió nada: el documento no cambió.");
            return;
        }
        _applyingText = true;
        TextApplyButton.IsEnabled = false;
        StatusText.Text = L.T("Agregando el texto…");
        try
        {
            var info = block.Info;
            var plan = await doc.PlanFontAsync(page, _newTextStyle, text);
            if (AskAboutLetters(info.FontName, plan, text) is not { } onlyMissing) return;
            var result = await doc.AddTextAsync(page, info.X, info.Y, info.W, text, _newTextStyle, PushBelowCheck.IsChecked == true, plan, onlyMissing);
            block.IsEditing = false;
            page.TextBlocks.Remove(block);
            SetEditingBlock(null);
            _editingPage = null;
            if (InTextEdit)
            {
                ShowTextEditIdle();
                await LoadTextBlocksAsync(doc, page);
            }
            StatusText.Text = PlaceNotes(L.T("Texto agregado"), result);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException or OperationCanceledException or InvalidOperationException)
        {
            ErrorDialog.Show(this, L.T("No se pudo agregar el texto."), ex);
        }
        finally
        {
            _applyingText = false;
            TextApplyButton.IsEnabled = true;
        }
    }
}
