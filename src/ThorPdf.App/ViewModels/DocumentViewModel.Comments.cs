using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using ThorPdf.App.Engine;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;

namespace ThorPdf.App.ViewModels;

/// <summary>
/// Los comentarios del documento: el panel (búsqueda, filtro, conversaciones), y cambiar, eliminar, responder o resolver uno. La lista
/// solo existe mientras el panel Comentarios está a la vista.
/// </summary>
public sealed partial class DocumentViewModel
{
    private bool _commentsPanelOpen;
    private string _commentsStatus = "";
    private string _commentQuery = "";
    private CommentFilter _commentFilter;
    private int _commentSearch;
    private bool _hideResolved;
    private CommentEntry? _selectedComment;
    private (int Page, int Index)? _selectedKey;
    private int _allComments, _pendingComments, _resolvedComments;

    // Los comentarios leídos, por página, ya agrupados con sus respuestas, y las conversaciones que se abrieron o cerraron a mano.
    private readonly SortedDictionary<int, List<CommentThread>> _threads = [];
    private readonly Dictionary<(int Page, int Index), bool> _expanded = [];
    private bool _threadsTruncated;

    /// <summary>Lo que muestra el panel: cada comentario seguido de sus respuestas.</summary>
    public CommentList Comments { get; } = new();

    /// <summary>Estado de la lista («12 comentarios»).</summary>
    public string CommentsStatus { get => _commentsStatus; private set => Set(ref _commentsStatus, value); }

    public int AllComments { get => _allComments; private set => Set(ref _allComments, value); }
    public int PendingComments { get => _pendingComments; private set { if (Set(ref _pendingComments, value)) OnPropertyChanged(nameof(HasPendingComments)); } }
    public int ResolvedComments { get => _resolvedComments; private set => Set(ref _resolvedComments, value); }
    public bool HasPendingComments => _pendingComments > 0;

    /// <summary>Texto que se busca en los comentarios.</summary>
    public string CommentQuery
    {
        get => _commentQuery;
        set
        {
            if (!Set(ref _commentQuery, value ?? "")) return;
            _ = FilterSoonAsync();
        }
    }

    public CommentFilter CommentFilter
    {
        get => _commentFilter;
        set
        {
            if (Set(ref _commentFilter, value)) ShowComments();
        }
    }

    public CommentSort CommentSort
    {
        get => _commentSort;
        set
        {
            if (!Set(ref _commentSort, value)) return;
            OnPropertyChanged(nameof(CommentSortText));
            ShowComments();
        }
    }
    private CommentSort _commentSort;

    public string CommentSortText => SortName(_commentSort);

    public static string SortName(CommentSort sort) => sort switch
    {
        CommentSort.Newest => L.T("Más recientes primero"),
        CommentSort.Oldest => L.T("Más antiguos primero"),
        CommentSort.Author => L.T("Por autor"),
        _ => L.T("Por página"),
    };

    /// <summary>Los resueltos no se ven en la página ni en la lista. No se eliminan, y el PDF no cambia.</summary>
    public bool HideResolved
    {
        get => _hideResolved;
        set
        {
            if (!Set(ref _hideResolved, value)) return;
            _pageAnnotations.Clear();
            RefreshReading();
            ShowComments();
        }
    }

    /// <summary>Ningún comentario se ve en la página. Siguen en el PDF, en la lista y al imprimir; los campos de formulario no se tocan.</summary>
    public bool HideComments
    {
        get => _hideComments;
        set
        {
            if (!Set(ref _hideComments, value)) return;
            RefreshReading();
        }
    }
    private bool _hideComments;

    /// <summary>Cómo se dibujan los comentarios en pantalla.</summary>
    private CommentView CommentsOnPage => _hideComments ? CommentView.Hidden : _hideResolved ? CommentView.HideResolved : CommentView.Threads;

    /// <summary>El comentario elegido en el panel; queda marcado también en su página.</summary>
    public CommentEntry? SelectedComment
    {
        get => _selectedComment;
        set
        {
            if (!Set(ref _selectedComment, value)) return;
            if (value is null) return; // la lista se rehízo: la marca de la página sigue hasta elegir otro
            _selectedKey = (value.Info.PageIndex, value.Info.Index);
            FocusOnPage(value.Info);
        }
    }

    /// <summary>Marca un comentario en su página, y en el panel si está en la lista.</summary>
    public void SelectComment(AnnotationInfo? info)
    {
        FocusOnPage(info);
        _selectedKey = info is null ? null : (info.PageIndex, info.Index);
        if (info is not null && _threads.TryGetValue(info.PageIndex, out var page) &&
            page.FirstOrDefault(t => t.Replies.Any(r => r.Info.Index == info.Index)) is { } thread && !IsExpanded(thread))
        {
            _expanded[(info.PageIndex, thread.Root.Info.Index)] = true; // una respuesta de una conversación contraída
            ShowComments(reveal: true);
            return;
        }
        SelectedComment = Comments.FirstOrDefault(IsSelected);
    }

    private bool IsSelected(CommentEntry entry) => _selectedKey == (entry.Info.PageIndex, entry.Info.Index);

    private void FocusOnPage(AnnotationInfo? info)
    {
        foreach (var page in Pages.Where(p => p.CommentFocus is not null)) page.CommentFocus = null;
        if (info is not null && info.PageIndex < Pages.Count && info.Bounds is { Width: > 0, Height: > 0 }) Pages[info.PageIndex].CommentFocus = FocusRect(info.Bounds);
    }

    private CommentFocus FocusRect(HitRect b)
    {
        var (u1, v1) = PageViewModel.Rotate(b.X, b.Y, _rotation);
        var (u2, v2) = PageViewModel.Rotate(b.X + b.Width, b.Y + b.Height, _rotation);
        const double Around = 5;
        double x = Math.Max(1, Math.Min(u1, u2) * 1000 - Around), y = Math.Max(1, Math.Min(v1, v2) * 1000 - Around);
        return new CommentFocus(x, y, Math.Min(998, Math.Max(u1, u2) * 1000 + Around) - x, Math.Min(998, Math.Max(v1, v2) * 1000 + Around) - y, b);
    }

    /// <summary>El siguiente (o anterior) comentario pendiente, dando la vuelta al llegar al final. Null si no queda ninguno.</summary>
    public CommentEntry? StepPending(int direction)
    {
        var roots = _threads.Values.SelectMany(p => p).Select(t => t.Root).ToList();
        if (!roots.Any(r => !r.IsResolved)) return null;
        int at = -1;
        if (_selectedKey is { } key)
        {
            int root = _threads.GetValueOrDefault(key.Page)?.FirstOrDefault(t => t.Replies.Any(r => r.Info.Index == key.Index))?.Root.Info.Index ?? key.Index;
            at = roots.FindIndex(r => r.Info.PageIndex == key.Page && r.Info.Index == root);
        }
        if (at < 0) at = direction > 0 ? -1 : roots.Count;
        for (int step = 1; step <= roots.Count; step++)
        {
            var candidate = roots[(((at + direction * step) % roots.Count) + roots.Count) % roots.Count];
            if (!candidate.IsResolved) return candidate;
        }
        return null;
    }

    /// <summary>Al escribir se espera un instante: con miles de comentarios largos no se busca en cada letra.</summary>
    private async Task FilterSoonAsync()
    {
        int search = ++_commentSearch;
        await Task.Delay(150);
        if (search == _commentSearch) ShowComments();
    }

    /// <summary>Las conversaciones cortas se ven abiertas; las largas, contraídas hasta que se abran.</summary>
    private bool IsExpanded(CommentThread thread) =>
        _expanded.TryGetValue((thread.Root.Info.PageIndex, thread.Root.Info.Index), out bool chosen) ? chosen : thread.Replies.Count <= 3;

    public void ToggleThread(CommentEntry root)
    {
        _expanded[(root.Info.PageIndex, root.Info.Index)] = !root.Expanded;
        ShowComments();
    }

    /// <summary>La lista se está rehaciendo: que un comentario vuelva a quedar elegido no es motivo para mover la lista ni la página.</summary>
    internal bool KeepsView { get; private set; }

    /// <summary>La lista se rehízo.</summary>
    internal event Action? CommentsShown;

    private void ShowComments(bool reveal = false)
    {
        if (!_commentsPanelOpen) return;
        KeepsView = !reveal;
        try
        {
            FillComments();
        }
        finally
        {
            KeepsView = false;
        }
        CommentsShown?.Invoke();
    }

    private void FillComments()
    {
        string query = _commentQuery.Trim();
        int all = 0, resolved = 0;
        var shown = new List<CommentThread>();
        foreach (var thread in _threads.Values.SelectMany(p => p))
        {
            all++;
            if (thread.Root.IsResolved) resolved++;
            if (thread.Matches(_commentFilter, query) && !(_hideResolved && _commentFilter != CommentFilter.Resolved && thread.Root.IsResolved)) shown.Add(thread);
        }
        int visible = shown.Count;
        // Solo cuenta lo elegido que está a la vista: nada se resuelve sin que se vea en la lista.
        if (_chosen.Count > 0) _chosen.IntersectWith(shown.Where(t => t.Root.CanAnswer).Select(t => (t.Root.Info.PageIndex, t.Root.Info.Index)));
        var entries = new List<CommentEntry>();
        CommentThread? before = null;
        foreach (var thread in CommentThread.Sort(shown, _commentSort))
        {
            bool expanded = thread.Replies.Count > 0 && (IsExpanded(thread) || thread.RepliesMatch(query));
            entries.Add(thread.Root with
            {
                Expanded = expanded,
                Group = GroupOf(thread, before),
                Choosing = _choosing,
                Chosen = _chosen.Contains((thread.Root.Info.PageIndex, thread.Root.Info.Index)),
            });
            before = thread;
            if (expanded) entries.AddRange(thread.Replies);
        }
        (AllComments, ResolvedComments, PendingComments) = (all, resolved, all - resolved);
        ChosenChanged(entries);
        Comments.Show(entries);
        SelectedComment = entries.FirstOrDefault(IsSelected);
        // Si a quien se responde le cambió el texto, se responde al de ahora.
        if (_replyTarget?.Info is { } old && _threads.GetValueOrDefault(old.PageIndex)?.SelectMany(t => t.Replies.Prepend(t.Root))
                .FirstOrDefault(c => c.Info.Index == old.Index && c.Info.Subtype == old.Subtype) is { } now) _replyTarget = now;
        CommentsStatus = all == 0 ? L.T("Este documento no tiene comentarios.")
            : visible == 0 ? L.T("Ningún comentario coincide con la búsqueda y el filtro.")
            : visible < all ? L.F($"Se muestran {visible} de {all} comentarios.")
            : _threadsTruncated ? L.F($"Se muestran los primeros {all} comentarios.")
            : L.F($"{all} comentarios.");
    }

    /// <summary>«Página 3 · 2 pendientes», o el autor; vacío si la conversación anterior ya era del mismo grupo.</summary>
    private string GroupOf(CommentThread thread, CommentThread? before)
    {
        var info = thread.Root.Info;
        switch (_commentSort)
        {
            case CommentSort.Page when before?.Root.Info.PageIndex != info.PageIndex:
                int pending = PendingOn(_threads[info.PageIndex]);
                return pending == 0 ? L.F($"Página {info.PageIndex + 1}") : L.F($"Página {info.PageIndex + 1}") + " · " + L.F($"{pending} pendientes");
            case CommentSort.Author when before is null || !CommentThread.Authors.Equals(before.Root.Info.Author.Trim(), info.Author.Trim()):
                return info.Author.Trim() is { Length: > 0 } author ? author : L.T("Sin autor");
            default:
                return "";
        }
    }

    // ---------------------------------------------------------------- Pendientes por página

    /// <summary>Conversaciones sin resolver: las respuestas y los estados no cuentan aparte.</summary>
    private static int PendingOn(IEnumerable<CommentThread> threads) => threads.Count(t => !t.Root.IsResolved);

    /// <summary>
    /// La cantidad que muestra la miniatura. Se lee página por página a medida que se ven: leer los comentarios de un documento largo
    /// completo solo para esto no se justifica. Va de último, después de páginas y miniaturas: no puede demorar lo que se está leyendo.
    /// </summary>
    private async Task CountPendingAsync(PageViewModel page)
    {
        if (page.PendingKnown || page.CountingPending || _client is not { IsFaulted: false }) return;
        page.CountingPending = true;
        try
        {
            do
            {
                while (Volatile.Read(ref _pendingMainRenders) > 0) await Task.Delay(40, _lifetime.Token);
                await _renderGate.WaitAsync(() => AfterThumbs, _lifetime.Token);
                try
                {
                    if (!page.IsThumbRealized || _client is not { IsFaulted: false } client) return; // ya no se ve: se contará cuando vuelva
                    page.PendingKnown = true; // si cambia mientras se lee, se vuelve a leer
                    var list = await client.ListPageAnnotationsAsync(page.Index, _lifetime.Token);
                    page.PendingComments = list.Items.Length == 0 ? 0 : PendingOn(CommentThread.Build(list.Items));
                }
                finally
                {
                    _renderGate.Release();
                }
            }
            while (!page.PendingKnown);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or ObjectDisposedException)
        {
            page.PendingKnown = false; // se intentará cuando se vuelva a ver
        }
        finally
        {
            page.CountingPending = false;
        }
    }

    // ---------------------------------------------------------------- Elegir varios

    private readonly HashSet<(int Page, int Index)> _chosen = [];
    private bool _choosing;
    private int _chosenPending, _chosenResolved, _blockedShown;

    /// <summary>El panel muestra casillas para resolver o reabrir varios comentarios de una vez.</summary>
    public bool Choosing
    {
        get => _choosing;
        set
        {
            if (!Set(ref _choosing, value)) return;
            _chosen.Clear();
            ShowComments();
        }
    }

    public int ChosenPending { get => _chosenPending; private set { if (Set(ref _chosenPending, value)) OnPropertyChanged(nameof(ResolveChosenText)); } }
    public int ChosenResolved { get => _chosenResolved; private set { if (Set(ref _chosenResolved, value)) OnPropertyChanged(nameof(ReopenChosenText)); } }
    public bool CanResolveChosen => _chosenPending > 0;
    public bool CanReopenChosen => _chosenResolved > 0;
    public string ResolveChosenText => L.F($"Resolver ({_chosenPending})");
    public string ReopenChosenText => L.F($"Reabrir ({_chosenResolved})");

    /// <summary>«3 elegidos. 1 bloqueado por su autor no se puede cambiar.»</summary>
    public string ChosenText => (_chosen.Count == 0 ? L.T("Marque los comentarios que quiera resolver o reabrir.") : L.F($"{_chosen.Count} elegidos.")) +
        (_blockedShown switch { 0 => "", 1 => " " + L.T("Hay 1 bloqueado por su autor, que no se puede cambiar."), _ => " " + L.F($"Hay {_blockedShown} bloqueados por su autor, que no se pueden cambiar.") });

    private void ChosenChanged(List<CommentEntry> entries)
    {
        if (!_choosing) return;
        (ChosenPending, ChosenResolved) = (entries.Count(e => e.Chosen && !e.IsResolved), entries.Count(e => e.Chosen && e.IsResolved));
        _blockedShown = entries.Count(e => e is { IsReply: false, IsBlocked: true });
        foreach (string name in new[] { nameof(ChosenText), nameof(CanResolveChosen), nameof(CanReopenChosen) }) OnPropertyChanged(name);
    }

    public void ToggleChosen(CommentEntry entry)
    {
        if (!_choosing || entry.IsReply || entry.IsBlocked) return;
        var key = (entry.Info.PageIndex, entry.Info.Index);
        if (!_chosen.Remove(key) && _chosen.Count < Limits.MaxBatchComments) _chosen.Add(key);
        ShowComments();
    }

    /// <summary>Todos los que se ven con este filtro, o ninguno si ya lo estaban.</summary>
    public void ChooseAll()
    {
        if (!_choosing) return;
        var all = Comments.Where(c => c is { IsReply: false, CanAnswer: true }).Select(c => (c.Info.PageIndex, c.Info.Index)).Take(Limits.MaxBatchComments).ToList();
        bool none = all.All(_chosen.Contains);
        _chosen.Clear();
        if (!none) _chosen.UnionWith(all);
        ShowComments();
    }

    /// <summary>Resuelve o reabre los elegidos que haga falta, todos o ninguno. Es un solo paso para Ctrl+Z.</summary>
    /// <returns>Cuántos cambiaron.</returns>
    public async Task<int> SetChosenAsync(bool resolved)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        using var change = Changing();
        CommentRef[] items = [.. Comments.Where(c => c.Chosen && c.IsResolved != resolved).Select(c => new CommentRef(c.Info.PageIndex, c.Info.Index, c.Info.Subtype, c.Info.Check))];
        if (items.Length == 0) return 0;
        string state = resolved ? "Completed" : "None";
        var mark = NewMark();
        await client.SetStatesAsync(new SetStatesRequest(items, StateText(state, mark), state, mark), _lifetime.Token);
        AnnotationsChanged([.. items.Select(i => i.PageIndex).Distinct()]);
        return items.Length;
    }

    private static string StateText(string state, AnnotationMark mark)
    {
        string name = CommentEntry.StateName(state);
        return mark.Author.Length > 0 ? L.F($"{name} por {mark.Author}") : name;
    }

    /// <summary>Carga la lista de comentarios de todo el documento (al abrir el panel).</summary>
    public async Task LoadCommentsAsync()
    {
        _commentsPanelOpen = true;
        if (_client is not { IsFaulted: false } client) return;
        try
        {
            var list = await client.ListAnnotationsAsync(_lifetime.Token);
            if (!_commentsPanelOpen) return; // se cerró mientras se leía
            _threads.Clear();
            foreach (var page in list.Items.GroupBy(i => i.PageIndex)) _threads[page.Key] = CommentThread.Build([.. page]);
            _threadsTruncated = list.Truncated;
            ShowComments();
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or ObjectDisposedException)
        {
            CommentsStatus = L.T("No se pudo leer la lista de comentarios.");
        }
    }

    /// <summary>
    /// Si hay algún comentario que imprimir. Recorrer un documento muy largo puede tardar: pasado un momento se responde que sí, y se pregunta igual.
    /// </summary>
    internal async Task<bool> MayHaveCommentsAsync()
    {
        if (_client is not { IsFaulted: false } client) return false;
        if (_threads.Count > 0) return true;
        var list = client.ListAnnotationsAsync(_lifetime.Token);
        try
        {
            return await Task.WhenAny(list, Task.Delay(1500)) != list || (await list).Items.Length > 0;
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or ObjectDisposedException or TimeoutException)
        {
            return false; // si el motor falló, lo dirá la impresión
        }
    }

    /// <summary>Todos los comentarios con su texto completo, en el orden de las páginas, sin tocar el panel. Vacío si no se pudieron leer.</summary>
    internal async Task<List<CommentThread>> ReadAllCommentsAsync()
    {
        var all = new List<CommentThread>();
        if (_client is not { IsFaulted: false } client) return all;
        try
        {
            var list = await client.ListAnnotationsAsync(_lifetime.Token);
            foreach (var page in list.Items.GroupBy(i => i.PageIndex).OrderBy(g => g.Key))
            {
                // De los muy largos la lista trae solo el principio.
                var items = page.Any(i => i.Incomplete) ? (await client.ListPageAnnotationsAsync(page.Key, _lifetime.Token)).Items : [.. page];
                all.AddRange(CommentThread.Build(items));
            }
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or ObjectDisposedException or TimeoutException)
        {
            // Se puede imprimir igual, sin las opciones de comentarios; si el motor falló, lo dirá la impresión.
        }
        return all;
    }

    /// <summary>La lista está cargada (o cargándose).</summary>
    public bool HasCommentList => _commentsPanelOpen;

    /// <summary>El panel ya no se ve: la lista se suelta y los cambios dejan de releerse. Búsqueda, filtro y elección se conservan.</summary>
    public void UnloadComments()
    {
        if (!_commentsPanelOpen) return;
        _commentsPanelOpen = false;
        _threads.Clear();
        SelectedComment = null;
        Comments.Show([]);
    }

    /// <summary>Tras un cambio se lee solo esa página: con un documento largo, la lista entera tarda.</summary>
    private async Task RefreshCommentsAsync(int pageIndex)
    {
        if (!_commentsPanelOpen || _client is not { IsFaulted: false } client) return;
        try
        {
            var list = await client.ListPageAnnotationsAsync(pageIndex, _lifetime.Token);
            if (!_commentsPanelOpen) return;
            if (list.Items.Length == 0) _threads.Remove(pageIndex);
            else _threads[pageIndex] = CommentThread.Build(list.Items);
            ShowComments();
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or ObjectDisposedException)
        {
            CommentsStatus = L.T("No se pudo leer la lista de comentarios.");
        }
    }

    /// <summary>Una conversación completa, leída ahora del motor, a partir de cualquiera de sus partes. Null si ya no está.</summary>
    public async Task<CommentThread?> ReadCommentAsync(AnnotationInfo info)
    {
        if (_client is not { } client) return null;
        var list = await client.ListPageAnnotationsAsync(info.PageIndex, _lifetime.Token);
        return CommentThread.Build(list.Items).FirstOrDefault(t => Same(t.Root.Info, info) || t.Replies.Any(r => Same(r.Info, info)));

        static bool Same(AnnotationInfo a, AnnotationInfo b) =>
            a.Index == b.Index && a.Subtype == b.Subtype && (b.Incomplete || a.Check == b.Check);
    }

    /// <summary>Notas de la página que la vista no muestra (resueltas, si se ocultan, o todas).</summary>
    public IReadOnlySet<int> HiddenNotes(AnnotationInfo[] page) =>
        _hideComments ? page.Select(a => a.Index).ToHashSet() :
        _hideResolved ? CommentTree.Build(page).Where(t => t.Root.IsResolved).Select(t => t.Root.Info.Index).ToHashSet() : NoNotes;
    private static readonly HashSet<int> NoNotes = [];

    /// <summary>Fecha de un cambio hecho ahora, como la escribe el PDF.</summary>
    private static string Now => PdfDate.Format(DateTimeOffset.Now);

    /// <summary>El autor elegido en Preferencias (vacío si no se dio) y la fecha, para una anotación nueva.</summary>
    private static AnnotationMark NewMark() => new(Preferences.NoteAuthor, Now, Guid.NewGuid().ToString());

    /// <summary>Cambia el texto de un comentario; lo demás (autor, color, lugar, lo que haya puesto otro lector) queda igual.</summary>
    public async Task EditCommentAsync(AnnotationInfo info, string text)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        using var change = Changing();
        await client.EditAnnotationAsync(new EditAnnotationRequest(info.PageIndex, info.Index, info.Subtype, info.Check, text, Now), _lifetime.Token);
        AnnotationAdded(Pages[info.PageIndex]);
    }

    /// <summary>Cambia el color de una nota; su texto, autor, respuestas y estados quedan igual.</summary>
    public async Task RecolorAsync(AnnotationInfo info, uint rgb)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        using var change = Changing();
        await client.RecolorAnnotationAsync(new RecolorAnnotationRequest(info.PageIndex, info.Index, info.Subtype, info.Check, rgb, Now), _lifetime.Token);
        AnnotationAdded(Pages[info.PageIndex]);
    }

    /// <summary>Elimina un comentario con sus respuestas. Ctrl+Z lo devuelve igual.</summary>
    public async Task DeleteCommentAsync(AnnotationInfo info)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        using var change = Changing();
        await client.DeleteAnnotationAsync(new DeleteAnnotationRequest(info.PageIndex, info.Index, info.Subtype, info.Check), _lifetime.Token);
        if (_selectedKey == (info.PageIndex, info.Index)) SelectComment(null);
        AnnotationAdded(Pages[info.PageIndex]);
    }

    /// <summary>Responde a un comentario. Queda en el PDF como una nota que apunta a él.</summary>
    public async Task ReplyAsync(AnnotationInfo info, string text)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        using var change = Changing();
        await client.AddReplyAsync(new AddReplyRequest(info.PageIndex, info.Index, info.Subtype, info.Check, text, "", NewMark()), _lifetime.Token);
        AnnotationAdded(Pages[info.PageIndex]);
    }

    public Task SetResolvedAsync(AnnotationInfo info, bool resolved) => SetStateAsync(info, resolved ? "Completed" : "None");

    /// <summary>
    /// Le pone un estado: Completed, Accepted, Rejected, Cancelled o None (reabierto). Los estados anteriores quedan: en el PDF, cada cambio es una nota oculta con su autor y fecha.
    /// </summary>
    public async Task SetStateAsync(AnnotationInfo info, string state)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        using var change = Changing();
        var mark = NewMark();
        await client.AddReplyAsync(new AddReplyRequest(info.PageIndex, info.Index, info.Subtype, info.Check, StateText(state, mark), state, mark), _lifetime.Token);
        AnnotationAdded(Pages[info.PageIndex]);
    }

    // ---------------------------------------------------------------- Respuesta escrita en el panel

    private CommentEntry? _replyTarget;
    private string _replyText = "";

    /// <summary>A quién se está respondiendo desde el panel (null: no se está respondiendo). Sigue ahí aunque se cambie de pestaña.</summary>
    public CommentEntry? ReplyTarget
    {
        get => _replyTarget;
        set
        {
            if (!Set(ref _replyTarget, value)) return;
            if (value is null) ReplyText = "";
            OnPropertyChanged(nameof(IsReplying));
            OnPropertyChanged(nameof(ReplyTitle));
        }
    }

    public string ReplyText { get => _replyText; set => Set(ref _replyText, value ?? ""); }
    public bool IsReplying => _replyTarget is not null;
    public bool HasPendingReply => _replyTarget is not null && _replyText.Trim().Length > 0;
    public string ReplyTitle => _replyTarget is not { } target ? "" : target.Info.Author.Trim() is { Length: > 0 } author ? L.F($"Responder a {author}") : L.F($"Responder: {target.Header}");

    /// <summary>El motor quitó de verdad lo eliminado (antes de generar un archivo): otra numeración, y nada de eso se deshace.</summary>
    private void NotesRenumbered()
    {
        _edits.Forget(EditKind.Comment);
        HistoryChanged();
        _pageAnnotations.Clear();
        _expanded.Clear();
        _chosen.Clear();
        SelectComment(null);
        if (_commentsPanelOpen) _ = LoadCommentsAsync();
    }
}

/// <summary>
/// La lista del panel. Es siempre la misma y cambia entera de una vez: WPF guarda un tiempo lo que hizo para cada lista que mostró, y
/// con una nueva en cada cambio quedaban miles de comentarios en memoria.
/// </summary>
public sealed class CommentList : ObservableCollection<CommentEntry>
{
    private bool _forget;

    /// <summary>La próxima vez se muestra entera de nuevo.</summary>
    internal void Forget() => _forget = true;

    internal void Show(IReadOnlyList<CommentEntry> entries)
    {
        // Con pocos cambios se tocan solo esos: la lista no se mueve, no parpadea y no pierde el foco del teclado.
        int start = 0, end = 0, shared = Math.Min(Count, entries.Count);
        while (start < shared && this[start] == entries[start]) start++;
        while (end < shared - start && this[Count - 1 - end] == entries[entries.Count - 1 - end]) end++;
        int old = Count - start - end, now = entries.Count - start - end;
        if (old == 0 && now == 0 && !_forget) return;
        if (Count > 0 && !_forget && Math.Max(old, now) <= 60)
        {
            for (int i = 0; i < Math.Min(old, now); i++)
            {
                if (this[start + i] != entries[start + i]) this[start + i] = entries[start + i];
            }
            for (int i = now; i < old; i++) RemoveAt(start + now);
            for (int i = old; i < now; i++) Insert(start + i, entries[start + i]);
            return;
        }
        _forget = false;
        Items.Clear();
        foreach (var entry in entries) Items.Add(entry);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
