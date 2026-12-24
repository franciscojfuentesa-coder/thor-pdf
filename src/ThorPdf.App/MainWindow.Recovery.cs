using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using ThorPdf.App.ViewModels;

namespace ThorPdf.App;

/// <summary>
/// No perder trabajo cuando algo termina antes de tiempo: el motor de un documento se detiene, o Windows se apaga con cambios
/// sin guardar. Todo queda en la memoria de THOR; no se escribe ninguna copia en el disco.
/// </summary>
public partial class MainWindow
{
    // Reaperturas recientes por archivo: si el motor vuelve a caer enseguida, el documento probablemente lo provoca.
    private readonly Dictionary<string, DateTime> _recentReopens = new(StringComparer.OrdinalIgnoreCase);
    private bool _reopening;

    /// <summary>
    /// Pregunta qué hacer si el motor vuelve a caer enseguida; recibe si hay cambios que recuperar (las pruebas la reemplazan).
    /// «Sí»: reabrir con ellos. «No»: reabrir solo el archivo.
    /// </summary>
    internal Func<bool, MessageBoxResult>? AskBeforeReopening { get; set; }

    /// <summary>Muestra un aviso (las pruebas la reemplazan).</summary>
    internal Action<string>? Warn { get; set; }

    private async void ReopenDocument_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DocumentViewModel doc) await ReopenDocumentAsync(doc);
    }

    /// <summary>
    /// Recuperación tras una caída del motor: un motor nuevo abre el archivo en la misma pestaña y repite los cambios sin
    /// guardar. El párrafo que se estuviera escribiendo no se toca: sigue en su cuadro, listo para aplicarlo.
    /// </summary>
    /// <returns>Falso si la pestaña sigue sin motor.</returns>
    internal async Task<bool> ReopenDocumentAsync(DocumentViewModel doc)
    {
        if (_reopening || doc.FilePath is not { } path) return false;
        _reopening = true;
        try
        {
            bool paragraph = _textDoc == doc && ParagraphPending;
            bool changes = paragraph || (NotePending && _noteDoc == doc) || (doc.HasUnsavedChanges && doc.CanRecoverChanges);
            if (_recentReopens.TryGetValue(path, out var last) && DateTime.UtcNow - last < TimeSpan.FromMinutes(2))
            {
                var answer = AskBeforeReopening?.Invoke(changes) ?? MessageBox.Show(this,
                    L.T("El motor volvió a detenerse con este documento hace poco. Puede que el archivo esté dañado o que " +
                        "use algo que el motor no soporta; el aislamiento evitó que afectara al resto de THOR.") + "\n\n" +
                    (changes
                        ? L.T("¿Reabrirlo con los cambios sin guardar?\n\nSí: con los cambios.\nNo: solo el archivo, sin los cambios ni el párrafo a medio escribir.")
                        : L.T("¿Reabrirlo de todos modos?")),
                    L.T("Reabrir documento"), changes ? MessageBoxButton.YesNoCancel : MessageBoxButton.YesNo, MessageBoxImage.Warning,
                    changes ? MessageBoxResult.Cancel : MessageBoxResult.No);
                if (answer == MessageBoxResult.Cancel || (answer == MessageBoxResult.No && !changes)) return false;
                if (answer == MessageBoxResult.No) return await ReopenFromFileAsync(doc, path);
            }
            _recentReopens[path] = DateTime.UtcNow;
            StatusText.Text = L.F($"Reanudando «{doc.Title}»…");
            DocumentViewModel.Recovery? recovery;
            try
            {
                recovery = await doc.ReviveAsync(wrong => PasswordDialog.Ask(this, doc.Title, wrongPassword: wrong));
            }
            catch (Exception ex) when (DocumentViewModel.IsRecoverable(ex))
            {
                if (!_documents.Contains(doc)) return false;
                if (!changes) return await ReopenFromFileAsync(doc, path); // sin nada que perder: se abre el archivo como está ahora
                ErrorDialog.Show(this, L.T("No se pudo reabrir el documento. Lo que no había guardado sigue en la memoria de THOR: puede intentarlo de nuevo."), ex);
                return false;
            }
            if (recovery is null || !_documents.Contains(doc)) return false;
            UpdateToolbar();
            StatusText.Text = recovery.Total > 0
                ? L.T("Documento reabierto con un motor nuevo y con sus cambios sin guardar.")
                : L.T("Documento reabierto con un motor nuevo.");
            if (recovery.Applied < recovery.Total)
            {
                string text = L.F($"«{doc.Title}» se reabrió, pero solo se pudieron recuperar los primeros {recovery.Applied} de {recovery.Total} cambios " +
                                  $"sin guardar. Revise el documento antes de guardarlo.");
                StatusText.Text = text;
                if (Warn is not null) Warn(text);
                else MessageBox.Show(this, text, L.T("Reabrir documento"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            if (paragraph) FocusParagraph();
            return true;
        }
        finally
        {
            _reopening = false;
        }
    }

    /// <summary>Descarta la pestaña y abre el archivo como si fuera la primera vez, en la página donde se estaba.</summary>
    private async Task<bool> ReopenFromFileAsync(DocumentViewModel doc, string path)
    {
        int page = doc.CurrentPage;
        if (_textDoc == doc) EndTextEdit(askToApply: false);
        if (_noteDoc == doc) HideNoteCard();
        if (_imageDoc == doc) EndImageEdit();
        if (_reviewDoc == doc) ExitFormReview();
        await RemoveDocumentAsync(doc);
        await OpenFileAsync(path);
        if (Current is not { FilePath: { } p, IsLoaded: true } reopened || !string.Equals(p, path, StringComparison.OrdinalIgnoreCase)) return false;
        GoToPage(Math.Min(page, reopened.PageCount));
        StatusText.Text = L.T("Documento reabierto con un motor nuevo.");
        return true;
    }

    private void HideRecoveryLost_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DocumentViewModel doc) doc.HideRecoveryLost();
    }

    private void CopyParagraph_Click(object sender, RoutedEventArgs e)
    {
        if (_editingBlock is not { } block) return;
        try
        {
            Clipboard.SetText(block.EditText);
            StatusText.Text = L.T("Párrafo copiado.");
        }
        catch (ExternalException)
        {
            StatusText.Text = L.T("Otro programa está usando el portapapeles. Inténtelo de nuevo.");
        }
    }

    // ---------------------------------------------------------------- Apagado o reinicio de Windows

    private const int WM_ENDSESSION = 0x0016;

    /// <summary>
    /// Windows se va a apagar, reiniciar o cerrar la sesión. WPF cierra la ventana sin atender a «Cancelar», así que la respuesta
    /// se da antes: con algo sin guardar se pide esperar, y Windows muestra el motivo en su propia pantalla, donde el usuario
    /// decide. No se pregunta nada aquí: Windows daría a THOR por colgado.
    /// </summary>
    /// <returns>Falso si hay algo que se perdería.</returns>
    internal bool AllowSessionEnd()
    {
        var unsaved = _documents.Where(d => d.HasUnsavedChanges || (ParagraphPending && _textDoc == d) || (NotePending && _noteDoc == d) || d.HasPendingReply).ToList();
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != 0) ShutdownBlockReasonDestroy(handle);
        if (unsaved.Count == 0) return true;
        string reason = unsaved.Count == 1
            ? L.F($"«{Shorten(unsaved[0].Title)}» tiene cambios sin guardar.")
            : L.F($"Hay {unsaved.Count} documentos con cambios sin guardar.");
        if (handle != 0) ShutdownBlockReasonCreate(handle, reason);
        StatusText.Text = L.T("Windows iba a cerrarse y THOR le pidió esperar: guarde los cambios y vuelva a intentarlo.");
        return false;

        static string Shorten(string title) => title.Length <= 80 ? title : title[..79] + "…";
    }

    /// <summary>El usuario volvió a Windows sin apagar: THOR ya no pide esperar.</summary>
    private void SessionEndMessage(IntPtr handle, bool ending)
    {
        if (!ending) ShutdownBlockReasonDestroy(handle);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShutdownBlockReasonCreate(IntPtr hWnd, string reason);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShutdownBlockReasonDestroy(IntPtr hWnd);
}
