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

    /// <summary>Pregunta qué hacer si no se pudo guardar (las pruebas la reemplazan).</summary>
    internal Func<SaveProblem, SaveChoice>? AskSaveProblem { get; set; }

    /// <summary>Escribe el documento con sus cambios. Si la firma digital dejaría de ser válida, pregunta antes.</summary>
    /// <param name="signatureLoss">Ya se aceptó perder la firma; así no se vuelve a preguntar al reintentar.</param>
    /// <returns>Si se puede comprobar el resultado, o null si se prefirió no guardar.</returns>
    private async Task<(bool Verifiable, bool SignatureLoss)?> ProduceAsync(DocumentViewModel doc, Stream target, int quarterTurns, bool signatureLoss)
    {
        if (quarterTurns != 0 && doc.IsSigned && !signatureLoss)
        {
            if (!Accept(L.T("La copia lleva aplicado el giro de la vista: en ella la firma digital dejará de ser válida (el original no cambia)."))) return null;
            signatureLoss = true;
            Mouse.OverrideCursor = Cursors.Wait;
        }
        try
        {
            return (await doc.WriteWithChangesAsync(new SaveDocumentRequest(signatureLoss, quarterTurns), target), signatureLoss);
        }
        catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.SignatureAtRisk)
        {
            if (!Accept(ex.Message)) return null;
        }
        Mouse.OverrideCursor = Cursors.Wait;
        return (await doc.WriteWithChangesAsync(new SaveDocumentRequest(AllowSignatureLoss: true, quarterTurns), target), true);

        bool Accept(string reason)
        {
            Mouse.OverrideCursor = null;
            bool yes = AskSignatureLoss?.Invoke(reason) ?? MessageBox.Show(this, reason + "\n\n" + L.T("¿Guardar de todos modos?"), L.T("Documento con firma digital"),
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
            if (!yes) StatusText.Text = L.T("No se guardó: la firma digital sigue intacta.");
            return yes;
        }
    }

    /// <summary>
    /// Escribe el documento con sus cambios en ese archivo. Si no se puede, el archivo que hubiera sigue intacto y los cambios, en
    /// el documento: se ofrece reintentar o guardar en otro lugar.
    /// </summary>
    /// <param name="isCopy">Una copia aparte: el documento abierto sigue con sus cambios sin guardar.</param>
    /// <returns>Dónde quedó guardado, o null si no se guardó. Una copia para revisión no cuenta como guardar.</returns>
    private async Task<string?> SaveToAsync(DocumentViewModel doc, string target, int quarterTurns = 0, bool isCopy = false)
    {
        if (_saving) return null; // el motor compara el archivo con lo último que generó: de a uno
        _saving = true;
        try
        {
            return await SaveUntilDoneAsync(doc, target, quarterTurns, isCopy);
        }
        finally
        {
            _saving = false;
        }
    }

    private bool _saving;

    /// <summary>Un documento pesado tarda en guardarse: pasado un momento se dice qué falta. No se puede cancelar, porque comprobar y reemplazar van juntos.</summary>
    private Task<T> ShowSavingAsync<T>(string target, Func<WorkReport?, Task<T>> save) => WorkBar.IsRunning ? save(null)
        : WorkBar.RunAsync(L.T("Guardar"), L.F($"escribiendo {Path.GetFileName(target)}…"), (show, _) => save(show), canCancel: false, after: TimeSpan.FromMilliseconds(700));

    private async Task<string?> SaveUntilDoneAsync(DocumentViewModel doc, string target, int quarterTurns, bool isCopy)
    {
        bool signatureLoss = false, verify = true, recreate = false;
        while (true)
        {
            SaveProblem problem;
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                bool verifiable = false;
                string path = target;
                var written = await ShowSavingAsync(path, show => SafeFile.WriteAsync(path, async file =>
                    {
                        if (await ProduceAsync(doc, file, quarterTurns, signatureLoss) is not { } made) throw new OperationCanceledException();
                        (verifiable, signatureLoss) = made;
                    },
                    async (file, length) =>
                    {
                        show?.Say(L.F($"comprobando el archivo ({FormatSize(length)})…"));
                        byte[] head = new byte[(int)Math.Min(1024, length)];
                        if (await RandomAccess.ReadAsync(file, head, 0) == 0 || !LooksLikePdf(head)) throw new InvalidDataException(L.T("El motor devolvió un resultado que no es un PDF."));
                        if (verify && verifiable && doc.Client is { } client) await client.VerifyFileAsync(file, length, CancellationToken.None);
                    },
                    // Sin comprobar solo se guarda donde no hay nada.
                    now => verify ? doc.IsAsKnownAsync(path, now) : throw new InvalidOperationException(L.T("Para guardarlo sin comprobar, elija un nombre que no exista.")),
                    () =>
                    {
                        if (!recreate && doc.HasLost(path)) throw new OriginalMissingException();
                    }));
                Mouse.OverrideCursor = null;
                if (!verify)
                {
                    // Solo para mirarla: el documento sigue siendo el de antes, con todos sus cambios por guardar.
                    StatusText.Text = L.F($"Copia para revisión guardada: {target}. No pasó la comprobación: sus cambios siguen pendientes en el documento.");
                    return null;
                }
                bool same = string.Equals(Path.GetFullPath(target), Path.GetFullPath(doc.FilePath), StringComparison.OrdinalIgnoreCase);
                bool complete = (isCopy && (!same || quarterTurns != 0)) || doc.MarkSaved(target, written);
                StatusText.Text = !complete ? L.F($"Guardado: {target}. Lo que cambió mientras se guardaba sigue pendiente.") : L.F($"Guardado: {target}");
                if (written.Length > LargeBufferBytes) AfterLargeWork?.Invoke();
                return target;
            }
            catch (OperationCanceledException)
            {
                return null; // se prefirió no perder la firma, o se cerró la pestaña
            }
            catch (Exception ex) when (SaveProblem.From(ex) is { } known)
            {
                problem = known;
            }
            catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
            {
                Mouse.OverrideCursor = null;
                ErrorDialog.Show(this, L.T("No se pudo guardar el documento."), ex);
                return null;
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }

            StatusText.Text = L.T("No se guardó. Sus cambios siguen en el documento.");
            var choice = AskSaveProblem?.Invoke(problem) ?? SaveProblemDialog.Ask(this, problem, target);
            if (choice == SaveChoice.Retry && problem.CanRetry) continue;
            if (choice == SaveChoice.Recreate && problem.CanRecreate)
            {
                recreate = true;
                continue;
            }
            if (choice != SaveChoice.Elsewhere || (problem.Unverified ? AskReviewTarget(doc) : AskTarget(doc, L.T(" - copia"), L.T("Guardar en otro lugar"))) is not { } other) return null;
            target = other;
            recreate = false; // valía para el otro archivo
            verify = !problem.Unverified;
        }
    }

    /// <summary>Dónde dejar una copia que no pasó la comprobación: solo un nombre que no exista, no se ofrece reemplazar nada.</summary>
    private string? AskReviewTarget(DocumentViewModel doc)
    {
        string name = SafeFileName(Path.GetFileNameWithoutExtension(doc.FilePath) + L.T(" - para revisar")), folder = Path.GetDirectoryName(doc.FilePath) ?? "";
        if (ChooseTarget is { } choose) return choose(name);
        string free = name;
        for (int n = 2; File.Exists(Path.Combine(folder, free + ".pdf")); n++) free = $"{name} ({n})";
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = free + ".pdf",
            InitialDirectory = folder,
            Filter = L.T("Documentos PDF (*.pdf)|*.pdf"),
            DefaultExt = ".pdf",
            AddExtension = true,
            Title = L.T("Guardar copia para revisión"),
            OverwritePrompt = false,
        };
        dialog.FileOk += (_, e) =>
        {
            if (!File.Exists(dialog.FileName)) return;
            e.Cancel = true; // el cuadro sigue abierto para elegir otro nombre
            MessageBox.Show(this, L.T("Ya existe un archivo con ese nombre. La copia para revisión no reemplaza archivos: elija otro nombre."), dialog.Title, MessageBoxButton.OK, MessageBoxImage.Information);
        };
        return dialog.ShowDialog(this) == true ? Path.GetFullPath(dialog.FileName) : null;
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
            if (await SaveToAsync(doc, target, turns, isCopy: true) is not { } saved) return false;
            target = saved;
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
    /// <param name="pages">Las páginas que tendrá: solo se avisa de lo que hay en ellas.</param>
    /// <returns>Falso si se prefirió no seguir. Todavía no se creó ningún archivo.</returns>
    internal async Task<bool> AcceptPlainResultAsync(DocumentViewModel doc, Window owner, PagePick[] pages)
    {
        DocumentLosses? losses = null;
        if (doc.Client is { } client)
        {
            bool organizing = _organizing;
            _organizing = true; // mientras se mira, no se puede empezar otra operación
            try
            {
                losses = await client.InspectLossesAsync(pages, CancellationToken.None);
            }
            catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException)
            {
                // Sin ese detalle se avisa de lo que ya se sabe; si el motor falló, la operación misma lo dirá.
            }
            finally
            {
                _organizing = organizing;
            }
        }
        string text = PlainResultText(doc.IsEncrypted || _sources.Any(s => s.IsEncrypted), doc.IsSigned || _sources.Any(s => s.IsSigned),
            doc.FormKind != FormKind.None || _sources.Any(s => s.HasForm), _sources.Count > 0, WithPastedLosses(losses, pages));
        return text.Length == 0 || (AskPlainResult?.Invoke(text) ?? MessageBox.Show(owner, text, L.T("Crear un documento nuevo"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);
    }

    /// <summary>Los otros PDF que se cargaron para combinar o insertar en el documento nuevo.</summary>
    private readonly List<SourceInfo> _sources = [];

    /// <summary>Qué no conservará un documento armado con páginas de otros. Vacío si no se pierde nada.</summary>
    /// <param name="counted">Dice cuántos adjuntos y enlaces. Al procesar varios archivos no, para preguntar una sola vez por lo mismo.</param>
    internal static string PlainResultText(bool encrypted, bool signed, bool form, bool several, DocumentLosses? losses = null, bool counted = true)
    {
        losses ??= new DocumentLosses();
        var lost = new List<string>();
        if (encrypted) lost.Add(L.T("• La contraseña y las restricciones de permisos: el documento nuevo se abrirá sin ellas."));
        if (signed) lost.Add(L.T("• La firma digital."));
        if (form) lost.Add(L.T("• El formulario: sus datos se verán, pero no se podrán rellenar."));
        if (losses.HiddenLayers) lost.Add(L.T("• Las capas ocultas: lo que hoy no se ve en ellas quedará a la vista de todos."));
        if (losses.Attachments > 0) lost.Add(counted ? L.F($"• Los archivos adjuntos ({losses.Attachments}).") : L.T("• Los archivos adjuntos."));
        if (losses.Links > 0) lost.Add(counted ? L.F($"• Los enlaces internos ({losses.Links}): ya no llevarán a su página.") : L.T("• Los enlaces internos: ya no llevarán a su página."));
        if (losses.SourceOutline) lost.Add(L.T("• El índice (marcadores) de los archivos agregados."));
        // Casi todo PDF hecho con Word la tiene: se menciona junto con lo demás, pero no justifica un aviso por sí sola.
        if (losses.Tagged && lost.Count > 0) lost.Add(L.T("• La estructura que usan los lectores de pantalla."));
        return lost.Count == 0 ? "" : (several ? L.T("Se creará un documento nuevo con páginas de varios archivos. No conservará:") : L.T("Se creará un documento nuevo con las páginas elegidas. No conservará:")) +
            "\n\n" + string.Join("\n", lost) + "\n\n" + L.T("El original no cambia. ¿Continuar?");
    }
}
