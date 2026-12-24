using System.IO;
using System.Windows;
using System.Windows.Input;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>
/// Lo común a todas las formas de guardar: terminar lo que está a medio escribir, y no perder una firma, una contraseña ni un
/// formulario sin decirlo.
/// </summary>
public partial class MainWindow
{
    /// <summary>Pregunta si guardar aunque la firma deje de ser válida; recibe la explicación (las pruebas la reemplazan).</summary>
    internal Func<string, bool>? AskSignatureLoss { get; set; }

    /// <summary>Pregunta si seguir aunque el documento nuevo pierda algo; recibe qué (las pruebas la reemplazan).</summary>
    internal Func<string, bool>? AskPlainResult { get; set; }

    /// <summary>Elige dónde guardar (las pruebas la reemplazan).</summary>
    internal Func<string, string?>? ChooseTarget { get; set; }

    /// <summary>
    /// Antes de guardar o generar cualquier archivo: el campo, la nota y el párrafo que se estén escribiendo pasan al documento, y
    /// un motor detenido se reabre con sus cambios.
    /// </summary>
    /// <returns>Falso si hay que quedarse: se canceló o algo no se pudo aplicar.</returns>
    private async Task<bool> ReadyToSaveAsync(DocumentViewModel doc)
    {
        // Con el motor detenido no se puede aplicar ni guardar: antes se recuperan los cambios en uno nuevo.
        if (doc.EngineStopped && !await ReopenDocumentAsync(doc)) return false;
        CloseFieldEditor(commit: true);
        foreach (var field in doc.FormFields.Where(f => f.IsText && f.IsEditable && f.Text != f.Info.Value).ToList())
        {
            await CommitFormAsync(field, FormFieldAction.SetText); // escrito en el panel, sin haber salido todavía de la casilla
        }
        if (_noteDoc == doc && !await FinishNoteAsync()) return false;
        if (!await SendPanelReplyAsync(doc)) return false;
        // Quien guarda espera que quede también el párrafo que está escribiendo.
        return _textDoc != doc || await FinishParagraphAsync(discard: true);
    }

    /// <summary>Los bytes para guardar. Si la firma digital dejaría de ser válida, pregunta antes.</summary>
    /// <returns>Null si se prefirió no guardar.</returns>
    private async Task<byte[]?> ProduceAsync(DocumentViewModel doc, int quarterTurns = 0)
    {
        bool accepted = false;
        if (quarterTurns != 0 && doc.IsSigned)
        {
            if (!Accept(L.T("La copia lleva aplicado el giro de la vista: en ella la firma digital dejará de ser válida (el original no cambia)."))) return null;
            accepted = true;
        }
        try
        {
            return await doc.SaveWithChangesAsync(new SaveDocumentRequest(accepted, quarterTurns));
        }
        catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.SignatureAtRisk)
        {
            if (!Accept(ex.Message)) return null;
        }
        Mouse.OverrideCursor = Cursors.Wait;
        return await doc.SaveWithChangesAsync(new SaveDocumentRequest(AllowSignatureLoss: true, quarterTurns));

        bool Accept(string reason)
        {
            Mouse.OverrideCursor = null;
            bool yes = AskSignatureLoss?.Invoke(reason) ?? MessageBox.Show(this, reason + "\n\n" + L.T("¿Guardar de todos modos?"), L.T("Documento con firma digital"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
            if (!yes) StatusText.Text = L.T("No se guardó: la firma digital sigue intacta.");
            return yes;
        }
    }

    /// <summary>Escribe el documento con sus cambios en ese archivo.</summary>
    /// <param name="isCopy">Una copia aparte: el documento abierto sigue con sus cambios sin guardar.</param>
    private async Task<bool> SaveToAsync(DocumentViewModel doc, string target, int quarterTurns = 0, bool isCopy = false)
    {
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            if (await ProduceAsync(doc, quarterTurns) is not { } pdf) return false;
            await WriteAtomicAsync(target, pdf);
            Mouse.OverrideCursor = null;
            bool same = string.Equals(Path.GetFullPath(target), Path.GetFullPath(doc.FilePath), StringComparison.OrdinalIgnoreCase);
            if (!isCopy || (same && quarterTurns == 0)) doc.MarkSaved(target);
            StatusText.Text = L.F($"Guardado: {target}");
            return true;
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            Mouse.OverrideCursor = null;
            ErrorDialog.Show(this, L.T("No se pudo guardar el documento."), ex);
            return false;
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    /// <summary>
    /// Una copia igual al documento abierto, con sus cambios y con la contraseña, los permisos, el formulario, los adjuntos y el
    /// resto del original. Si la vista está girada, la copia lleva ese giro.
    /// </summary>
    internal async Task<bool> SaveCopyAsync(DocumentViewModel doc)
    {
        if (!await ReadyToSaveAsync(doc)) return false;
        int turns = ((doc.Rotation % 4) + 4) % 4;
        if (turns != 0 && !doc.CanAssemble)
        {
            ShowAssemblyRestricted(this, doc.Title);
            return false;
        }
        if (AskTarget(doc, turns == 0 ? L.T(" - copia") : L.T(" - girado"), L.T("Guardar una copia")) is not { } target) return false;
        _organizing = true;
        try
        {
            if (!await SaveToAsync(doc, target, turns, isCopy: true)) return false;
        }
        finally
        {
            _organizing = false;
        }
        StatusText.Text = turns == 0 ? L.F($"Copia guardada: {target}") : L.F($"Copia guardada con el giro de la vista aplicado ({turns * 90}°): {target}");
        if (ChooseTarget is null) OfferToOpen(target, this);
        return true;
    }

    private async void SaveCopy_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { IsLoaded: true } doc && !_organizing) await SaveCopyAsync(doc);
    }

    /// <summary>
    /// Extraer, eliminar, reordenar, dividir o combinar páginas crea un documento nuevo, que no puede llevar todo lo del original.
    /// </summary>
    /// <returns>Falso si se prefirió no seguir.</returns>
    private bool AcceptPlainResult(DocumentViewModel doc, Window owner)
    {
        string text = PlainResultText(doc.IsEncrypted || _sources.Any(s => s.IsEncrypted), doc.IsSigned || _sources.Any(s => s.IsSigned),
            doc.FormKind != FormKind.None || _sources.Any(s => s.HasForm), _sources.Count > 0);
        return text.Length == 0 || (AskPlainResult?.Invoke(text) ?? MessageBox.Show(owner, text, L.T("Crear un documento nuevo"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);
    }

    /// <summary>Los otros PDF que se cargaron para combinar o insertar en el documento nuevo.</summary>
    private readonly List<SourceInfo> _sources = [];

    /// <summary>Qué no conservará un documento armado con páginas de otros. Vacío si no se pierde nada.</summary>
    internal static string PlainResultText(bool encrypted, bool signed, bool form, bool several)
    {
        var lost = new List<string>();
        if (encrypted) lost.Add(L.T("• La contraseña y las restricciones de permisos: el documento nuevo se abrirá sin ellas."));
        if (signed) lost.Add(L.T("• La firma digital."));
        if (form) lost.Add(L.T("• El formulario: sus datos se verán, pero no se podrán rellenar."));
        return lost.Count == 0 ? "" : (several ? L.T("Se creará un documento nuevo con páginas de varios archivos. No conservará:") : L.T("Se creará un documento nuevo con las páginas elegidas. No conservará:")) +
            "\n\n" + string.Join("\n", lost) + "\n\n" + L.T("El original no cambia. ¿Continuar?");
    }
}
