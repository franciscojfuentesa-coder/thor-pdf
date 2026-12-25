using System.Globalization;
using System.Windows;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;

namespace ThorPdf.App.ViewModels;

/// <summary>Qué comentarios muestra el panel.</summary>
public enum CommentFilter { All, Pending, Resolved }

/// <summary>En qué orden van las conversaciones. Las respuestas siempre siguen a su comentario.</summary>
public enum CommentSort { Page, Newest, Oldest, Author }

/// <summary>Un comentario en el panel lateral, o una respuesta a otro.</summary>
public sealed record CommentEntry(AnnotationInfo Info)
{
    private const int PreviewChars = 600;

    /// <summary>El último estado que le puso alguien (null: ninguno).</summary>
    public AnnotationInfo? Status { get; init; }

    /// <summary>Todos los estados que tuvo, del más antiguo al más reciente.</summary>
    public IReadOnlyList<AnnotationInfo> History { get; init; } = [];

    /// <summary>Completado, rechazado o cancelado: ya no hay nada pendiente.</summary>
    public bool IsResolved { get; init; }

    /// <summary>Rechazado o cancelado: está resuelto, pero su marca es gris y no verde.</summary>
    public bool IsDismissed => Status?.State is "Rejected" or "Cancelled";
    public string StatusGlyph => IsDismissed ? "\uE711" : "\uE73E";

    public bool IsReply { get; init; }

    /// <summary>Se puede cambiar o eliminar: lo permiten el documento y su autor.</summary>
    public bool CanEdit { get; init; }
    public bool CanDelete { get; init; }

    /// <summary>En el panel, sus respuestas están a la vista.</summary>
    public bool Expanded { get; init; }

    /// <summary>Título sobre la primera conversación de cada página o autor, según el orden.</summary>
    public string Group { get; init; } = "";
    public bool HasGroup => Group.Length > 0;

    /// <summary>Lo bloqueó su autor: no se puede responder ni cambiar su estado.</summary>
    public bool IsBlocked => (Info.Flags & 64) != 0;
    public bool CanAnswer => !IsBlocked;

    /// <summary>Se están eligiendo varios, y este está elegido.</summary>
    public bool Choosing { get; init; }
    public bool Chosen { get; init; }

    public bool HasReplies => !IsReply && Replies > 0;
    public string ExpandGlyph => Expanded ? "\uE70D" : "\uE76C";
    public string RepliesText => L.F($"{Replies} respuestas");
    public string ExpandToolTip => Expanded ? L.T("Contraer la conversación") : L.T("Mostrar las respuestas");
    public bool IsRoot => !IsReply;
    public string ResolveText => IsResolved ? L.T("Reabrir") : L.T("Marcar como resuelto");
    public string ResolveGlyph => IsResolved ? "\uE7A7" : "\uE73E";

    /// <summary>Cuántas respuestas tiene (o dependen de ella).</summary>
    public int Replies { get; init; }

    public string Kind => IsReply ? L.T("Respuesta") : Info.Subtype switch
    {
        1 => L.T("Nota"),
        3 => L.T("Cuadro de texto"),
        4 => L.T("Línea"),
        5 => L.T("Rectángulo"),
        6 => L.T("Elipse"),
        7 => L.T("Polígono"),
        8 => L.T("Polilínea"),
        9 => L.T("Resaltado"),
        10 => L.T("Subrayado"),
        11 => L.T("Subrayado ondulado"),
        12 => L.T("Tachado"),
        13 => Info.Contents == "Firma" ? L.T("Firma") : L.T("Sello"),
        14 => L.T("Marca de inserción"),
        15 => L.T("Dibujo"),
        17 => L.T("Archivo adjunto"),
        18 => L.T("Sonido"),
        19 => L.T("Película"),
        22 => L.T("Marca de impresora"),
        25 => L.T("Marca de agua"),
        28 => L.T("Redacción"),
        _ => L.T("Comentario"),
    };

    public string Header => L.F($"{Kind} · pág. {Info.PageIndex + 1}");

    /// <summary>El principio del texto: el panel muestra unas líneas y el resto se lee al abrirlo.</summary>
    public string Text => Info.Contents.Length > PreviewChars ? Info.Contents[..PreviewChars] + "…" : Info.Contents;

    public bool HasText => Info.Contents.Trim().Length > 0;

    /// <summary>«Ana Pérez · 1 ene 2026 12:00»; vacío si el PDF no lo dice.</summary>
    public string Byline => Describe(Info);

    public bool HasByline => Byline.Length > 0;

    internal static string Describe(AnnotationInfo info)
    {
        string author = info.Author.Trim();
        string date = PdfDate.Parse(info.Modified.Length > 0 ? info.Modified : info.Created) is { } when
            ? Dates.Short(when) : "";
        return author.Length == 0 ? date : date.Length == 0 ? author : author + " · " + date;
    }

    public string StatusText => Status is null ? "" : StateName(Status.State);

    public bool HasStatus => StatusText.Length > 0;

    public string StatusToolTip => Status is null ? "" : Describe(Status) is { Length: > 0 } by ? L.F($"{StatusText} por {by}") : StatusText;

    internal static string StateName(string state) => state switch
    {
        "Completed" => L.T("Completado"),
        "Accepted" => L.T("Aceptado"),
        "Rejected" => L.T("Rechazado"),
        "Cancelled" => L.T("Cancelado"),
        "Marked" => L.T("Marcado"),
        "None" => L.T("Reabierto"),
        _ => "",
    };

    public Thickness Indent => new(IsReply ? 18 : 2, 3, 2, 3);

    /// <summary>La línea fina que une las respuestas con su comentario.</summary>
    public Thickness ReplyLine => new(IsReply ? 1 : 0, 0, 0, 0);

    public System.Windows.Media.Brush ColorBrush => Info.Rgb < 0
        ? System.Windows.Media.Brushes.Transparent
        : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)(Info.Rgb >> 16), (byte)(Info.Rgb >> 8), (byte)Info.Rgb));

    public string AccessibleName => string.Join(". ", new[] { Group, Header, Chosen ? L.T("Elegido") : "", IsBlocked ? L.T("Bloqueado") : "", Byline, StatusText, HasText ? Text : "" }.Where(t => t.Length > 0));
}

/// <summary>Un comentario con sus respuestas, para el panel y la tarjeta (los arma <see cref="CommentTree"/>).</summary>
public sealed record CommentThread(CommentEntry Root, IReadOnlyList<CommentEntry> Replies)
{
    /// <summary>Arma los hilos de una página a partir de sus comentarios, en el orden del PDF.</summary>
    public static List<CommentThread> Build(IReadOnlyList<AnnotationInfo> page) =>
    [
        .. CommentTree.Build(page).Select(t => new CommentThread(
            new CommentEntry(t.Root.Info) { Status = t.Root.Status, History = t.Root.History, IsResolved = t.Root.IsResolved, Replies = t.Replies.Count },
            [.. t.Replies.Select(r => new CommentEntry(r.Info) { IsReply = true, Status = r.Status, History = r.History, IsResolved = r.IsResolved, Replies = Below(r.Info.Index, t.Replies) })])),
    ];

    /// <summary>Cuántas respuestas dependen de esa respuesta: se eliminan con ella.</summary>
    private static int Below(int index, IReadOnlyList<CommentNode> replies)
    {
        var family = new HashSet<int> { index };
        for (bool grew = true; grew;)
        {
            grew = false;
            foreach (var r in replies) grew |= family.Contains(r.Info.ReplyTo) && family.Add(r.Info.Index);
        }
        return family.Count - 1;
    }

    public bool Matches(CommentFilter filter, string query)
    {
        if (filter != CommentFilter.All && Root.IsResolved != (filter == CommentFilter.Resolved)) return false;
        return query.Length == 0 || Has(Root.Info, query) || Replies.Any(r => Has(r.Info, query));
    }

    /// <summary>«Ana» y «ana» son el mismo autor.</summary>
    public static StringComparer Authors => StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);

    /// <summary>Las conversaciones en el orden pedido. Lo que no tiene fecha o autor va al final, y lo que empata, por página.</summary>
    public static IEnumerable<CommentThread> Sort(IEnumerable<CommentThread> threads, CommentSort sort)
    {
        static DateTimeOffset? When(CommentThread t) => PdfDate.Parse(t.Root.Info.Modified.Length > 0 ? t.Root.Info.Modified : t.Root.Info.Created);
        return sort switch
        {
            CommentSort.Newest => threads.Select(t => (Thread: t, When: When(t))).OrderByDescending(t => t.When ?? DateTimeOffset.MinValue).Select(t => t.Thread),
            CommentSort.Oldest => threads.Select(t => (Thread: t, When: When(t))).OrderBy(t => t.When ?? DateTimeOffset.MaxValue).Select(t => t.Thread),
            CommentSort.Author => threads.OrderBy(t => t.Root.Info.Author.Trim().Length == 0)
                .ThenBy(t => t.Root.Info.Author.Trim(), Authors),
            _ => threads,
        };
    }

    public bool RepliesMatch(string query) => query.Length > 0 && Replies.Any(r => Has(r.Info, query));

    /// <summary>Busca en el texto y el autor, sin distinguir mayúsculas ni tildes.</summary>
    private static bool Has(AnnotationInfo info, string query)
    {
        const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        return compare.IndexOf(info.Contents, query, Loose) >= 0 || compare.IndexOf(info.Author, query, Loose) >= 0;
    }
}
