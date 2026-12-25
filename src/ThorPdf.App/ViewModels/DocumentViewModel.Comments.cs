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

    /// <summary>Cómo se dibujan los comentarios en pantalla.</summary>
    private CommentView CommentsOnPage => _hideResolved ? CommentView.HideResolved : CommentView.Threads;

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
            ShowComments();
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

    private void ShowComments()
    {
        if (!_commentsPanelOpen) return;
        string query = _commentQuery.Trim();
        int all = 0, resolved = 0, visible = 0;
        var entries = new List<CommentEntry>();
        foreach (var thread in _threads.Values.SelectMany(p => p))
        {
            all++;
            if (thread.Root.IsResolved) resolved++;
            if (!thread.Matches(_commentFilter, query) || (_hideResolved && _commentFilter != CommentFilter.Resolved && thread.Root.IsResolved)) continue;
            visible++;
            bool expanded = thread.Replies.Count > 0 && (IsExpanded(thread) || thread.RepliesMatch(query));
            entries.Add(thread.Root with { Expanded = expanded });
            if (expanded) entries.AddRange(thread.Replies);
        }
        (AllComments, ResolvedComments, PendingComments) = (all, resolved, all - resolved);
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

    /// <summary>Notas de la página que la vista no muestra (resueltas, si se ocultan).</summary>
    public IReadOnlySet<int> HiddenNotes(AnnotationInfo[] page) =>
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
        await client.EditAnnotationAsync(new EditAnnotationRequest(info.PageIndex, info.Index, info.Subtype, info.Check, text, Now), _lifetime.Token);
        AnnotationAdded(Pages[info.PageIndex]);
    }

    /// <summary>Cambia el color de una nota; su texto, autor, respuestas y estados quedan igual.</summary>
    public async Task RecolorAsync(AnnotationInfo info, uint rgb)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        await client.RecolorAnnotationAsync(new RecolorAnnotationRequest(info.PageIndex, info.Index, info.Subtype, info.Check, rgb, Now), _lifetime.Token);
        AnnotationAdded(Pages[info.PageIndex]);
    }

    /// <summary>Elimina un comentario con sus respuestas. Ctrl+Z lo devuelve igual.</summary>
    public async Task DeleteCommentAsync(AnnotationInfo info)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        await client.DeleteAnnotationAsync(new DeleteAnnotationRequest(info.PageIndex, info.Index, info.Subtype, info.Check), _lifetime.Token);
        if (_selectedKey == (info.PageIndex, info.Index)) SelectComment(null);
        AnnotationAdded(Pages[info.PageIndex]);
    }

    /// <summary>Responde a un comentario. Queda en el PDF como una nota que apunta a él.</summary>
    public async Task ReplyAsync(AnnotationInfo info, string text)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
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
        var mark = NewMark();
        string name = CommentEntry.StateName(state);
        string text = mark.Author.Length > 0 ? L.F($"{name} por {mark.Author}") : name;
        await client.AddReplyAsync(new AddReplyRequest(info.PageIndex, info.Index, info.Subtype, info.Check, text, state, mark), _lifetime.Token);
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
        ForgetUndo();
        _pageAnnotations.Clear();
        _expanded.Clear();
        SelectComment(null);
        OnPropertyChanged(nameof(CanUndoAnnotation));
        if (_commentsPanelOpen) _ = LoadCommentsAsync();
    }
}

/// <summary>
/// La lista del panel. Es siempre la misma y cambia entera de una vez: WPF guarda un tiempo lo que hizo para cada lista que mostró, y
/// con una nueva en cada cambio quedaban miles de comentarios en memoria.
/// </summary>
public sealed class CommentList : ObservableCollection<CommentEntry>
{
    internal void Show(IEnumerable<CommentEntry> entries)
    {
        Items.Clear();
        foreach (var entry in entries) Items.Add(entry);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
