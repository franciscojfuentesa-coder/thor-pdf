using System.Collections.ObjectModel;
using ThorPdf.App.Engine;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;

namespace ThorPdf.App.ViewModels;

/// <summary>Los comentarios del documento: el panel con su búsqueda y su filtro, y cambiar o eliminar una nota.</summary>
public sealed partial class DocumentViewModel
{
    private bool _commentsPanelOpen;
    private ObservableCollection<CommentEntry> _comments = [];
    private string _commentsStatus = "";
    private string _commentQuery = "";
    private CommentFilter _commentFilter;
    private int _commentSearch;

    // Los comentarios leídos, por página, ya agrupados con sus respuestas.
    private readonly SortedDictionary<int, List<CommentThread>> _threads = [];
    private bool _threadsTruncated;

    /// <summary>Lo que muestra el panel: cada comentario seguido de sus respuestas.</summary>
    public ObservableCollection<CommentEntry> Comments { get => _comments; private set => Set(ref _comments, value); }

    /// <summary>Estado de la lista («12 comentarios»).</summary>
    public string CommentsStatus { get => _commentsStatus; private set => Set(ref _commentsStatus, value); }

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

    /// <summary>Al escribir se espera un instante: con miles de comentarios largos no se busca en cada letra.</summary>
    private async Task FilterSoonAsync()
    {
        int search = ++_commentSearch;
        await Task.Delay(150);
        if (search == _commentSearch) ShowComments();
    }

    private void ShowComments()
    {
        string query = _commentQuery.Trim();
        var all = _threads.Values.SelectMany(p => p).ToList();
        var shown = all.Where(t => t.Matches(_commentFilter, query)).ToList();
        Comments = new ObservableCollection<CommentEntry>(shown.SelectMany(t => t.Replies.Prepend(t.Root)));
        CommentsStatus = all.Count == 0 ? L.T("Este documento no tiene comentarios.")
            : shown.Count == 0 ? L.T("Ningún comentario coincide con la búsqueda y el filtro.")
            : shown.Count < all.Count ? L.F($"Se muestran {shown.Count} de {all.Count} comentarios.")
            : _threadsTruncated ? L.F($"Se muestran los primeros {all.Count} comentarios.")
            : L.F($"{all.Count} comentarios.");
    }

    /// <summary>Carga la lista de comentarios de todo el documento (al abrir el panel).</summary>
    public async Task LoadCommentsAsync()
    {
        _commentsPanelOpen = true;
        if (_client is not { IsFaulted: false } client) return;
        try
        {
            var list = await client.ListAnnotationsAsync(_lifetime.Token);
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

    /// <summary>Tras un cambio se lee solo esa página: con un documento largo, la lista entera tarda.</summary>
    private async Task RefreshCommentsAsync(int pageIndex)
    {
        if (!_commentsPanelOpen || _client is not { IsFaulted: false } client) return;
        try
        {
            var list = await client.ListPageAnnotationsAsync(pageIndex, _lifetime.Token);
            if (list.Items.Length == 0) _threads.Remove(pageIndex);
            else _threads[pageIndex] = CommentThread.Build(list.Items);
            ShowComments();
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or ObjectDisposedException)
        {
            CommentsStatus = L.T("No se pudo leer la lista de comentarios.");
        }
    }

    /// <summary>Un comentario con sus respuestas y su texto completo, leído ahora del motor. Null si ya no está.</summary>
    public async Task<CommentThread?> ReadCommentAsync(AnnotationInfo info)
    {
        if (_client is not { } client) return null;
        var list = await client.ListPageAnnotationsAsync(info.PageIndex, _lifetime.Token);
        return CommentThread.Build(list.Items).FirstOrDefault(t => Same(t.Root.Info, info) || t.Replies.Any(r => Same(r.Info, info)));

        static bool Same(AnnotationInfo a, AnnotationInfo b) =>
            a.Index == b.Index && a.Subtype == b.Subtype && (b.Incomplete || a.Check == b.Check);
    }

    /// <summary>Fecha de un cambio hecho ahora, como la escribe el PDF.</summary>
    private static string Now => PdfDate.Format(DateTimeOffset.Now);

    /// <summary>Cambia el texto de un comentario; lo demás (autor, color, lugar, lo que haya puesto otro lector) queda igual.</summary>
    public async Task EditCommentAsync(AnnotationInfo info, string text)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        await client.EditAnnotationAsync(new EditAnnotationRequest(info.PageIndex, info.Index, info.Subtype, info.Check, text, Now), _lifetime.Token);
        AnnotationAdded(Pages[info.PageIndex]);
    }

    /// <summary>Elimina un comentario con sus respuestas. Ctrl+Z lo devuelve igual.</summary>
    public async Task DeleteCommentAsync(AnnotationInfo info)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        await client.DeleteAnnotationAsync(new DeleteAnnotationRequest(info.PageIndex, info.Index, info.Subtype, info.Check), _lifetime.Token);
        AnnotationAdded(Pages[info.PageIndex]);
    }

    /// <summary>El motor quitó de verdad lo eliminado (antes de generar un archivo): otra numeración, y nada de eso se deshace.</summary>
    private void NotesRenumbered()
    {
        _undoDepth = 0;
        _pageAnnotations.Clear();
        OnPropertyChanged(nameof(CanUndoAnnotation));
        if (_commentsPanelOpen) _ = LoadCommentsAsync();
    }
}
