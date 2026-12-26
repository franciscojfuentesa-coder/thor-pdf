using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pages;

namespace ThorPdf.App;

/// <summary>
/// Páginas copiadas, como un PDF pequeño que solo vive en la memoria de THOR: no pasa por el Portapapeles de Windows, donde otro programa podría leerlo.
/// Lo que se perdió al copiarlas se avisa al guardar el documento donde se peguen.
/// </summary>
internal sealed record CopiedPages(byte[] Pdf, string Name, int Count, bool Encrypted, bool Signed, bool HasForm, DocumentLosses Losses)
{
    /// <summary>Más que esto ocuparía la memoria sin que se note por qué.</summary>
    public const long MaxBytes = 256L << 20;

    private static CopiedPages? s_current;

    /// <summary>Lo último copiado, para todas las pestañas.</summary>
    public static CopiedPages? Current
    {
        get => s_current;
        set
        {
            if (s_current is { } old && old != value) Array.Clear(old.Pdf);
            s_current = value;
        }
    }
}

/// <summary>Organizar páginas: la ventana de miniaturas, copiar entre pestañas, dividir e intercalar.</summary>
public partial class MainWindow
{
    /// <summary>Lo pegado en la ventana de organizar abierta: pegar otra vez lo mismo no lo carga de nuevo.</summary>
    private readonly Dictionary<CopiedPages, SourceInfo> _pasted = new(ReferenceEqualityComparer.Instance);


    private static OutlineItem[] OutlineOf(DocumentViewModel doc) => [.. doc.Outline.Select(o => new OutlineItem(o.Level, o.Title, o.PageIndex))];

    // ---------------------------------------------------------------- Ventana de miniaturas

    private async void OrganizerView_Click(object sender, RoutedEventArgs e)
    {
        if (OrganizableDocument() is not { } doc || !await ReadyToSaveAsync(doc) || doc.Client is not { } client) return;
        CreateOrganizer(doc, client).ShowDialog();
        await ForgetSourcesAsync(client);
    }

    internal OrganizerWindow CreateOrganizer(DocumentViewModel doc, RenderClient client)
    {
        _sources.Clear();
        _pasted.Clear();
        return new OrganizerWindow(doc, new OrganizerActions(
            Save: (owner, picks) => BuildAndSaveAsync(doc, picks, L.T(" - organizado"), L.T("Documento organizado"), owner, keepSources: true),
            FromFile: owner => InsertingAsync(owner, () => ChooseFileAsync(client, owner)),
            FromTab: owner => InsertingAsync(owner, () => FromTabAsync(doc, client, owner)),
            Copy: async (owner, picks) =>
            {
                bool done = false;
                await InsertingAsync(owner, async () =>
                {
                    CopiedPages.Current = await CopyPagesAsync(client, picks, doc, owner) ?? CopiedPages.Current;
                    done = CopiedPages.Current?.Count == picks.Length;
                    return null;
                });
                return done;
            },
            Paste: owner => InsertingAsync(owner, async () => CopiedPages.Current is { } copied ? (await LoadCopiedAsync(client, copied), copied.Name) : null),
            Copied: () => CopiedPages.Current is { } c ? L.F($"Copiadas de «{c.Name}» ({c.Count} páginas)") : null))
        { Owner = this };
    }

    /// <summary>Los otros PDF ya no se necesitan: el motor los suelta y recupera su memoria.</summary>
    private async Task ForgetSourcesAsync(RenderClient client)
    {
        bool any = _sources.Count > 0;
        _sources.Clear();
        _pasted.Clear();
        if (!any) return;
        try
        {
            await client.ReleaseSourcesAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or ObjectDisposedException)
        {
            // El motor se detuvo o se cerró la pestaña: ya no hay nada que soltar.
        }
    }

    private static async Task<(SourceInfo Info, string Name)?> InsertingAsync(Window owner, Func<Task<(SourceInfo Info, string Name)?>> work)
    {
        try
        {
            return await work();
        }
        catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.AssemblyNotAllowed)
        {
            Mouse.OverrideCursor = null;
            ShowAssemblyRestricted(owner, L.T("Ese documento"));
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException)
        {
            Mouse.OverrideCursor = null;
            ErrorDialog.Show(owner, L.T("No se pudieron insertar o copiar las páginas."), ex);
        }
        return null;
    }

    private async Task<(SourceInfo Info, string Name)?> ChooseFileAsync(RenderClient client, Window owner)
    {
        var dialog = new OpenFileDialog { Filter = L.T("Documentos PDF (*.pdf)|*.pdf"), Title = L.T("Elija el PDF cuyas páginas se insertarán") };
        return dialog.ShowDialog(owner) == true ? await LoadSourceFileAsync(client, dialog.FileName, owner) : null;
    }

    /// <summary>Elige la pestaña y las páginas (las pruebas lo reemplazan).</summary>
    internal Func<IReadOnlyList<DocumentViewModel>, (DocumentViewModel Tab, int[] Pages)?>? ChooseTabPages { get; set; }

    private async Task<(SourceInfo Info, string Name)?> FromTabAsync(DocumentViewModel doc, RenderClient client, Window owner)
    {
        var tabs = _documents.Where(d => d != doc && d.IsLoaded).ToList();
        if (tabs.Count == 0)
        {
            MessageBox.Show(owner, L.T("No hay otro documento abierto. Ábralo en otra pestaña y vuelva a intentarlo."), "THOR PDF", MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
        if ((ChooseTabPages is { } choose ? choose(tabs) : TabPagesDialog.Ask(owner, tabs)) is not { } chosen) return null;
        var (tab, pages) = chosen;
        if (!tab.CanAssemble)
        {
            ShowAssemblyRestricted(owner, tab.Title);
            return null;
        }
        // Puede estar en reposo o con un texto a medio escribir.
        if (!await tab.WakeAsync() || !await ReadyToSaveAsync(tab) || tab.Client is not { } other) return null;
        int turns = ((tab.Rotation % 4) + 4) % 4; // como se ven en su pestaña
        if (await CopyPagesAsync(other, [.. pages.Select(p => new PagePick(0, p, turns))], tab, owner) is not { } copied) return null;
        try
        {
            return (await LoadCopiedAsync(client, copied), copied.Name);
        }
        finally
        {
            Array.Clear(copied.Pdf);
        }
    }

    private async Task<CopiedPages?> CopyPagesAsync(RenderClient client, PagePick[] picks, DocumentViewModel doc, Window owner)
    {
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            var used = picks.Where(p => p.Source > 0).Select(p => _sources.FirstOrDefault(s => s.SourceId == p.Source)).OfType<SourceInfo>().Distinct().ToList();
            bool own = picks.Any(p => p.Source == 0);
            var losses = await client.InspectLossesAsync(picks, CancellationToken.None);
            byte[] pdf = await client.BuildDocumentAsync(new BuildDocumentRequest(picks, KeepSources: true), CancellationToken.None);
            if (pdf.Length > CopiedPages.MaxBytes)
            {
                Array.Clear(pdf);
                Mouse.OverrideCursor = null;
                MessageBox.Show(owner, L.F($"Esas páginas pesan más de {CopiedPages.MaxBytes >> 20} MB. Elija menos, o extráigalas a un archivo e insértelo."), "THOR PDF", MessageBoxButton.OK, MessageBoxImage.Information);
                return null;
            }
            return new CopiedPages(pdf, doc.Title, picks.Length, (own && doc.IsEncrypted) || used.Any(s => s.IsEncrypted), (own && doc.IsSigned) || used.Any(s => s.IsSigned),
                (own && doc.FormKind != FormKind.None) || used.Any(s => s.HasForm), losses);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    private async Task<SourceInfo> LoadCopiedAsync(RenderClient client, CopiedPages copied)
    {
        if (_pasted.TryGetValue(copied, out var loaded)) return loaded;
        // La copia ya no tiene contraseña ni firma, pero su documento sí: al guardar se avisa igual.
        var info = await client.LoadSourceAsync(copied.Pdf, null, CancellationToken.None) with { IsEncrypted = copied.Encrypted, IsSigned = copied.Signed, HasForm = copied.HasForm };
        _sources.Add(info);
        return _pasted[copied] = info;
    }

    /// <summary>Lo que se pierde al guardar, más lo que ya se había perdido al copiar.</summary>
    private DocumentLosses? WithPastedLosses(DocumentLosses? losses, PagePick[] pages)
    {
        if (losses is null) return null;
        foreach (var (copied, info) in _pasted)
        {
            if (pages.All(p => p.Source != info.SourceId)) continue;
            var l = copied.Losses;
            losses = losses with { Attachments = losses.Attachments + l.Attachments, Links = losses.Links + l.Links, HiddenLayers = losses.HiddenLayers || l.HiddenLayers };
        }
        return losses;
    }

    // ---------------------------------------------------------------- Dividir

    /// <summary>Nombre de una parte: el elegido, su número y, si viene del índice, el título de su sección.</summary>
    internal static string PartName(string stem, int number, string title)
    {
        title = string.IsNullOrWhiteSpace(title) ? "" : SafeFileName(title.Replace('/', '-').Replace('\\', '-'));
        if (title.Length > 60) title = title[..60].TrimEnd(' ', '.');
        return $"{stem} {number}{(title.Length > 0 ? $" - {title}" : "")}.pdf";
    }

    private async Task SplitAsync(DocumentViewModel doc, SplitChoice split)
    {
        if (doc.Client is not { } client || !await AcceptPlainResultAsync(doc, this, AllPages(doc)) || AskTarget(doc, L.T(" - parte"), L.T("Nombre base de las partes (se añadirá 1, 2, 3…)")) is not { } baseTarget) return;
        string dir = Path.GetDirectoryName(baseTarget)!, stem = Path.GetFileNameWithoutExtension(baseTarget);
        string Target(int index, string title) => Path.Combine(dir, title.Length > 0 ? PartName(stem, index + 1, title) : $"{stem} {index + 1}.pdf");

        // Por tamaño no se sabe todavía cuántos serán: se miran los que ya hay con esos nombres.
        string[] existing = split.MaxBytes > 0
            ? [.. Enumerable.Range(0, doc.PageCount).Select(i => Target(i, "")).TakeWhile(File.Exists)]
            : [.. split.Parts.Select((p, i) => Target(i, p.Title)).Where(File.Exists)];
        if (existing.Length > 0)
        {
            string question = L.F($"Ya hay archivos con los nombres que se van a crear: {existing.Length}, desde «{Path.GetFileName(existing[0])}». ¿Desea reemplazarlos?");
            if (!(AskReplace?.Invoke(question) ?? MessageBox.Show(this, question, L.T("Dividir documento"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)) return;
        }

        _organizing = true;
        var written = new List<(string Name, long Bytes, SplitPart Part, bool TooBig)>();
        Task<byte[]> Build(SplitPart part, WorkReport show, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            // Lo terminado son las páginas que ya están en un archivo: también vale cuando no se sabe cuántos archivos serán.
            show.Say(L.F($"archivo {written.Count + 1}, desde la página {part.From + 1} de {doc.PageCount}"), written.Sum(w => w.Part.Count), doc.PageCount);
            return client.BuildDocumentAsync(new BuildDocumentRequest([.. Enumerable.Range(part.From, part.Count).Select(i => new PagePick(0, i, 0))]), CancellationToken.None);
        }
        async Task Write(SplitPart part, byte[] pdf, bool tooBig, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            string target = Target(written.Count, part.Title);
            await WriteAtomicAsync(target, pdf, client, doc);
            written.Add((Path.GetFileName(target), pdf.Length, part, tooBig));
        }
        try
        {
            await WorkAsync(L.T("Dividir documento"), L.T("preparando…"), async (show, ct) =>
            {
                if (split.MaxBytes > 0)
                {
                    long whole = doc.FileSize;
                    await OnWindowAsync(() => SplitPlan.BySizeAsync(doc.PageCount, whole, split.MaxBytes, p => Dispatcher.InvokeAsync(() => Build(p, show, ct)).Task.Unwrap(),
                        p => Dispatcher.InvokeAsync(() => Write(p.Part, p.Pdf, p.TooBig, ct)).Task.Unwrap()));
                }
                else
                {
                    foreach (var part in split.Parts) await Write(part, await Build(part, show, ct), false, ct);
                }
                return true;
            });
            ShowDone(L.F($"Documento dividido en {written.Count} archivos: {dir}"));
            string text = SplitSummary(written.Count, dir, [.. written.Select(w => (w.Name, w.Bytes))], [.. written.Where(w => w.TooBig).Select(w => w.Part.From + 1)], split.MaxBytes);
            if (Created is { } created) created(text);
            else MessageBox.Show(this, text, L.T("Dividir documento"), MessageBoxButton.OK, written.Any(w => w.TooBig) ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = L.F($"División cancelada. El original no cambió. Archivos ya creados: {written.Count}.");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            StatusText.Text = L.F($"La división se detuvo tras {written.Count} archivos.");
            ErrorDialog.Show(this, L.F($"No se pudo completar la división. Archivos ya creados: {written.Count}."), ex);
        }
        finally
        {
            _organizing = false;
        }
    }

    /// <summary>El cálculo va fuera del hilo de la ventana; generar y escribir vuelven a él.</summary>
    private static Task OnWindowAsync(Func<Task> work) => Task.Run(work);

    /// <summary>Cuántos archivos, dónde y cuánto pesa cada uno de verdad; y qué páginas superan solas el máximo pedido.</summary>
    internal static string SplitSummary(int count, string dir, (string Name, long Bytes)[] files, int[] tooBig, long maxBytes)
    {
        const int Shown = 12;
        string list = string.Join("\n", files.Take(Shown).Select(f => $"{f.Name} — {FormatSize(f.Bytes)}"));
        if (files.Length > Shown) list += "\n" + L.F($"… y {files.Length - Shown} más");
        string text = L.F($"Archivos creados: {count}, en:\n{dir}") + "\n\n" + list;
        if (tooBig.Length == 1) text += "\n\n" + L.F($"La página {tooBig[0]} pesa por sí sola más de {FormatSize(maxBytes)}: quedó en su propio archivo, que supera el máximo.");
        else if (tooBig.Length > 1) text += "\n\n" + PagesTooBig(string.Join(", ", tooBig.Take(20)) + (tooBig.Length > 20 ? "…" : ""), FormatSize(maxBytes));
        return text;
    }

    private static string PagesTooBig(string pages, string size) =>
        L.F($"Estas páginas pesan por sí solas más de {size}: {pages}. Cada una quedó en su propio archivo, que supera el máximo.");

    // ---------------------------------------------------------------- Intercalar

    private async void Interleave_Click(object sender, RoutedEventArgs e)
    {
        if (OrganizableDocument() is not { } doc || !await ReadyToSaveAsync(doc)) return;
        var dialog = new OpenFileDialog { Filter = L.T("Documentos PDF (*.pdf)|*.pdf"), Title = L.F($"Elija el PDF que se intercalará con «{doc.Title}» (por ejemplo, los reversos)") };
        if (dialog.ShowDialog(this) == true) await InterleaveAsync(doc, dialog.FileName, (name, pages) => InterleaveDialog.Ask(this, doc.Title, doc.PageCount, name, pages));
    }

    /// <param name="ask">Recibe el nombre y las páginas del segundo; devuelve si va al revés, o null para cancelar.</param>
    internal async Task InterleaveAsync(DocumentViewModel doc, string file, Func<string, int, bool?> ask)
    {
        if (doc.Client is not { } client) return;
        _organizing = true;
        try
        {
            _sources.Clear();
            _pasted.Clear();
            if (await LoadSourceFileAsync(client, file, this) is not { } second || ask(second.Name, second.Info.PageCount) is not { } reversed)
            {
                StatusText.Text = L.T("Operación cancelada.");
                return;
            }
            _organizing = false;
            await BuildAndSaveAsync(doc, Interleave.Plan(doc.PageCount, second.Info.SourceId, second.Info.PageCount, reversed), L.T(" - intercalado"), L.T("Documentos intercalados"), keepSources: true);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException)
        {
            ErrorDialog.Show(this, L.T("No se pudieron intercalar los documentos."), ex);
        }
        finally
        {
            _organizing = false;
            await ForgetSourcesAsync(client);
        }
    }
}
