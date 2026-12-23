using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using ThorPdf.App.ViewModels;

namespace ThorPdf.App;

/// <summary>
/// Un párrafo a medio escribir también es un cambio: ningún camino (otra pestaña, Inicio, cerrar, salir, abrir otro PDF,
/// guardar) lo descarta sin preguntar, y «Cancelar» lo deja como estaba, con el cursor en el mismo lugar.
/// </summary>
public partial class MainWindow
{
    private Task _applying = Task.CompletedTask;
    private bool _askingParagraph;
    private bool _returningToParagraph;
    private bool _leaving;
    private DocumentViewModel? _leaveFor;
    private int? _caret;
    private bool _exiting;
    private bool _exitConfirmed;

    /// <summary>Pregunta qué hacer con el párrafo que se está escribiendo (las pruebas la reemplazan).</summary>
    internal Func<MessageBoxResult>? AskAboutParagraph { get; set; }

    /// <summary>Pregunta antes de salir con documentos sin guardar; recibe cuántos son (las pruebas la reemplazan).</summary>
    internal Func<int, MessageBoxResult>? AskBeforeExit { get; set; }

    /// <summary>Hay texto escrito que el documento todavía no tiene (también mientras se está aplicando).</summary>
    private bool ParagraphPending => _editingBlock is { } block && (_applyingText || Clean(block.EditText) != Clean(block.Info.Text));

    private static string Clean(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();

    /// <summary>Si hay un párrafo a medio escribir, pregunta: aplicarlo, descartarlo o seguir escribiendo.</summary>
    /// <param name="discard">Con «No», lo descarta ya. Falso si después todavía se puede cancelar: descarta quien termina.</param>
    /// <returns>Falso si hay que quedarse: se canceló o no se pudo aplicar. El texto sigue como estaba.</returns>
    private async Task<bool> FinishParagraphAsync(bool discard)
    {
        if (_applyingText) await _applying;
        if (!ParagraphPending) return true;
        if (_askingParagraph) return false;
        MessageBoxResult answer;
        _askingParagraph = true;
        try
        {
            answer = AskAboutParagraph?.Invoke() ?? MessageBox.Show(this, L.T("¿Aplicar los cambios del párrafo que está editando?"), L.T("Editar texto"),
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
        }
        finally
        {
            _askingParagraph = false;
        }
        if (answer == MessageBoxResult.Yes)
        {
            await ApplyTextEditAsync();
            if (_editingBlock is null) return true;
        }
        else if (answer == MessageBoxResult.No)
        {
            if (discard) CancelTextEdit();
            return true;
        }
        FocusParagraph(); // cancelado, o no se pudo aplicar (el aviso ya lo explicó)
        return false;
    }

    /// <summary>Termina Editar texto, preguntando antes por el párrafo a medio escribir.</summary>
    /// <returns>Falso si se prefirió seguir editando.</returns>
    private async Task<bool> LeaveTextEditAsync()
    {
        if (!await FinishParagraphAsync(discard: true)) return false;
        if (InTextEdit) EndTextEdit(askToApply: false);
        return true;
    }

    /// <summary>
    /// Red de seguridad: la pestaña cambió por un camino que no preguntó antes (las flechas en la barra de pestañas). Se vuelve
    /// enseguida, se pregunta y solo entonces se va a la otra. WPF puede rehacer el cuadro: se recuerda dónde estaba el cursor.
    /// </summary>
    private void ReturnToParagraph(DocumentViewModel editing)
    {
        var target = Current;
        if (_editingBlock is { } block && _editingPage is { } page && _pageElements.TryGetValue(page, out var element)) _caret = EditorOf(element, block)?.CaretIndex;
        _returningToParagraph = true;
        try
        {
            Tabs.SelectedItem = editing;
        }
        finally
        {
            _returningToParagraph = false;
        }
        LeaveParagraphFor(target);
    }

    /// <summary>Va a la pestaña de ese documento; con un párrafo a medio escribir, pregunta antes.</summary>
    private void GoToTab(DocumentViewModel doc)
    {
        if (ParagraphPending && _textDoc != doc) LeaveParagraphFor(doc);
        else Tabs.SelectedItem = doc;
    }

    /// <summary>Pregunta por el párrafo y después va a esa pestaña, o a Inicio si es nula. Si se pide varias veces, vale la última.</summary>
    private void LeaveParagraphFor(DocumentViewModel? target)
    {
        _leaveFor = target;
        if (_leaving) return;
        _leaving = true;
        Dispatcher.InvokeAsync(async () =>
        {
            bool leave = false;
            try
            {
                // La barra de pestañas marcó la que se eligió: que muestre dónde se está.
                if (DocTabStrip.SelectedItem != Tabs.SelectedItem) DocTabStrip.SetCurrentValue(Selector.SelectedItemProperty, Tabs.SelectedItem);
                leave = await FinishParagraphAsync(discard: true);
            }
            finally
            {
                _leaving = false;
            }
            if (!leave) return;
            if (_leaveFor is null) ShowHome();
            else if (_documents.Contains(_leaveFor)) Tabs.SelectedItem = _leaveFor;
        }, DispatcherPriority.Input);
    }

    /// <summary>Vuelve al cuadro donde se estaba escribiendo, sin mover el cursor.</summary>
    private void FocusParagraph() => Dispatcher.InvokeAsync(() =>
    {
        if (_editingBlock is { } block && _editingPage is { } page && _pageElements.TryGetValue(page, out var element) && EditorOf(element, block) is { } box)
        {
            box.Focus();
            if (_caret is { } caret) box.CaretIndex = Math.Min(caret, box.Text.Length);
        }
        _caret = null;
    }, DispatcherPriority.ContextIdle); // si WPF rehace el cuadro, ya tiene su texto y se ve

    private static TextBox? EditorOf(DependencyObject root, TextBlockOverlay block)
    {
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(root); i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBox box && box.DataContext == block) return box;
            if (EditorOf(child, block) is { } nested) return nested;
        }
        return null;
    }

    private async Task ExitAfterParagraphAsync()
    {
        _exiting = true;
        try
        {
            await Dispatcher.Yield(); // WPF no deja cerrar la ventana mientras atiende este mismo cierre
            if (!await FinishParagraphAsync(discard: false) || !ConfirmExit()) return;
            _exitConfirmed = true;
        }
        finally
        {
            _exiting = false;
        }
        Close();
    }

    /// <returns>Falso si se prefirió no salir.</returns>
    private bool ConfirmExit()
    {
        int unsaved = _documents.Count(d => d.HasUnsavedChanges);
        return unsaved == 0 || (AskBeforeExit?.Invoke(unsaved) ?? MessageBox.Show(this,
            unsaved == 1
                ? L.T("Hay un documento con cambios sin guardar. Si sale ahora, se perderán.\n\n¿Desea salir de todos modos?")
                : L.F($"Hay {unsaved} documentos con cambios sin guardar. Si sale ahora, se perderán.\n\n¿Desea salir de todos modos?"),
            L.T("Cambios sin guardar"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)) == MessageBoxResult.Yes;
    }
}
