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

    private void EditText_Click(object sender, RoutedEventArgs e)
    {
        if (InTextEdit) { EndTextEdit(); return; }
        if (Current is not { IsLoaded: true } doc || _organizing) return;
        if (InFormReview) { StatusText.Text = "Termine primero la revisión de campos (Crear campos o Cancelar)."; return; }
        if (InImageEdit) EndImageEdit();
        if (doc.IsEncrypted)
        {
            ShowError("El documento está protegido. Quite primero la protección (Proteger → Quitar contraseña) para editar su texto.");
            return;
        }
        if (!doc.CanAnnotate)
        {
            ShowError("El autor de este PDF no permite modificarlo.");
            return;
        }
        if (doc.Rotation % 4 != 0)
        {
            ShowError("Para editar texto, vuelva la vista a su posición normal (Inicio → Girar → vista de todas las páginas).");
            return;
        }
        if (doc.IsSigned && !_signedTextWarned)
        {
            if (MessageBox.Show(this, "Este documento tiene firma digital. Si edita su texto y guarda, la firma dejará de ser válida.\n\n¿Continuar?",
                    "Editar texto", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }
            _signedTextWarned = true;
        }
        _textDoc = doc;
        TextEditBar.Visibility = Visibility.Visible;
        ShowTextEditIdle();
        foreach (var page in doc.Pages.Where(p => p.IsRealized)) _ = LoadTextBlocksAsync(doc, page);
        StatusText.Text = "Editar texto: haga clic en un párrafo marcado con línea punteada. Esc para terminar.";
    }

    private void ShowTextEditIdle()
    {
        TextEditInfo.Text = "Editar texto: haga clic en un párrafo para escribir en él. El texto se acomoda solo en el mismo ancho.";
        TextFontChip.Visibility = Visibility.Collapsed;
        TextApplyButton.Visibility = Visibility.Collapsed;
        TextCancelButton.Visibility = Visibility.Collapsed;
    }

    /// <summary>Marca los párrafos de una página (al entrar en el modo o cuando la página aparece en pantalla).</summary>
    private async Task LoadTextBlocksAsync(DocumentViewModel doc, PageViewModel page)
    {
        try
        {
            var blocks = await doc.GetTextBlocksAsync(page);
            if (_textDoc != doc || !doc.Pages.Contains(page)) return;
            page.TextBlocks.Clear();
            foreach (var b in blocks)
            {
                var overlay = new TextBlockOverlay(b, page.Index);
                overlay.Layout(page.DisplayWidth, page.DisplayHeight, page.WidthPt > 0 ? page.DisplayWidth / page.WidthPt : 1);
                page.TextBlocks.Add(overlay);
            }
            if (blocks.Length == 0 && page.Index + 1 == doc.CurrentPage)
            {
                StatusText.Text = $"La página {page.Index + 1} no tiene texto editable: puede ser una imagen escaneada. " +
                                  "Para escribir encima use Comentar → Texto.";
            }
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException or OperationCanceledException)
        {
            StatusText.Text = $"No se pudieron leer los párrafos de la página {page.Index + 1}: {ex.Message}";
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
        _editingBlock = block;
        _editingPage = page;
        block.EditText = block.Info.Text;
        block.IsEditing = true;
        TextEditInfo.Text = $"Párrafo · {(block.Info.FontName.Length > 0 ? block.Info.FontName : "fuente del documento")} · " +
                            $"{block.Info.FontSize:0.#} pt" + (block.Info.MixedStyles ? " · tenía varios estilos: quedará con uno" : "");
        TextFontChipText.Text = "Escriba libremente: el texto se acomoda en el ancho del párrafo";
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
            CancelTextEdit();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _ = ApplyTextEditAsync();
            e.Handled = true;
        }
    }

    private void TextApply_Click(object sender, RoutedEventArgs e) => _ = ApplyTextEditAsync();

    private void TextCancel_Click(object sender, RoutedEventArgs e) => CancelTextEdit();

    private void EndTextEdit_Click(object sender, RoutedEventArgs e) => EndTextEdit();

    /// <summary>Ctrl+Z: deshace la última edición de texto (el motor vuelve a la copia anterior).</summary>
    private async Task UndoTextEditAsync(DocumentViewModel doc)
    {
        if (_editingBlock is not null) CancelTextEdit();
        try
        {
            await doc.UndoTextEditAsync();
            StatusText.Text = "Cambio deshecho.";
            if (_textDoc == doc || _imageDoc == doc)
            {
                await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
                foreach (var page in doc.Pages.Where(p => p.IsRealized))
                {
                    if (_textDoc == doc) _ = LoadTextBlocksAsync(doc, page);
                    if (_imageDoc == doc) _ = LoadImagesAsync(doc, page);
                }
            }
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            ErrorDialog.Show(this, "No se pudo deshacer la edición de texto.", ex);
        }
    }

    private void CancelTextEdit()
    {
        if (_editingBlock is { } block)
        {
            block.IsEditing = false;
            block.EditText = block.Info.Text;
        }
        _editingBlock = null;
        _editingPage = null;
        if (InTextEdit) ShowTextEditIdle();
        StatusText.Text = "Edición del párrafo cancelada: el documento no cambió.";
    }

    private async Task ApplyTextEditAsync()
    {
        if (_editingBlock is not { } block || _editingPage is not { } page || _textDoc is not { } doc || _applyingText) return;
        string newText = block.EditText.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();
        if (newText == block.Info.Text)
        {
            CancelTextEdit();
            StatusText.Text = "Sin cambios en el párrafo.";
            return;
        }
        _applyingText = true;
        TextApplyButton.IsEnabled = false;
        StatusText.Text = "Aplicando el texto…";
        try
        {
            var result = await doc.ReplaceTextAsync(page, block.Info, newText, PushBelowCheck.IsChecked == true);
            block.IsEditing = false;
            _editingBlock = null;
            _editingPage = null;
            if (InTextEdit)
            {
                ShowTextEditIdle();
                await LoadTextBlocksAsync(doc, page);
            }
            var notes = new List<string>
            {
                result.Undoable
                    ? "Párrafo actualizado; queda pendiente (•) hasta Guardar. Ctrl+Z lo deshace."
                    : "Párrafo actualizado; queda pendiente (•) hasta Guardar. En documentos tan grandes (más de 64 MB) no se " +
                      "puede deshacer: si se equivoca, edítelo de nuevo o cierre sin guardar.",
            };
            if (result.SubstituteFont.Length > 0)
            {
                notes.Add($"La fuente original no tenía todas las letras: se usó {result.SubstituteFont}.");
            }
            if (result.NoRoom)
            {
                notes.Add($"Ahora ocupa {result.NewLines} líneas (antes {result.OriginalLines}) y lo de abajo no cabe más abajo en esta " +
                          "página: no se movió. Revise si quedó encimado (Ctrl+Z para deshacer) o acorte el texto.");
            }
            else if (result.MovedBelow > 0)
            {
                notes.Add("Lo que estaba debajo se corrió para que no se encime.");
            }
            else if (result.NewLines > result.OriginalLines)
            {
                notes.Add($"Ahora ocupa {result.NewLines} líneas (antes {result.OriginalLines}): revise que no quede encima de lo que está debajo.");
            }
            StatusText.Text = string.Join(" ", notes);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            ErrorDialog.Show(this, "No se pudo cambiar el texto del párrafo.", ex);
        }
        finally
        {
            _applyingText = false;
            TextApplyButton.IsEnabled = true;
        }
    }

    private void EndTextEdit(bool askToApply = true)
    {
        if (_editingBlock is not null)
        {
            if (askToApply && _editingBlock.EditText.TrimEnd() != _editingBlock.Info.Text &&
                MessageBox.Show(this, "¿Aplicar los cambios del párrafo que está editando?", "Editar texto",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes)
            {
                var doc = _textDoc;
                _ = ApplyTextEditAsync().ContinueWith(_ => Dispatcher.InvokeAsync(() => { if (_textDoc == doc) EndTextEdit(); }),
                    TaskScheduler.Default);
                return;
            }
            CancelTextEdit();
        }
        if (_textDoc is { } d)
        {
            foreach (var page in d.Pages) page.TextBlocks.Clear();
        }
        _textDoc = null;
        TextEditBar.Visibility = Visibility.Collapsed;
        StatusText.Text = "Edición de texto terminada.";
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
}
