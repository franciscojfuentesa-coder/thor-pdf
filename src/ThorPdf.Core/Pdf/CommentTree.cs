using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Pdf;

/// <summary>Un comentario con sus estados, del más antiguo al más reciente.</summary>
/// <param name="Status">El que vale ahora (null: nadie le puso ninguno).</param>
public sealed record CommentNode(AnnotationInfo Info, AnnotationInfo? Status, IReadOnlyList<AnnotationInfo> History)
{
    /// <summary>
    /// Ya no queda nada por hacer: completado, rechazado o cancelado. «Aceptado» sigue pendiente, igual que lo reabierto
    /// (estado «None» después de otro) y lo marcado, que es una señal personal de quien revisa.
    /// </summary>
    public bool IsResolved => Status?.State is "Completed" || IsDismissed;

    /// <summary>Se cerró sin hacerlo: rechazado o cancelado. No lleva la marca verde, que dice «hecho».</summary>
    public bool IsDismissed => Status?.State is "Rejected" or "Cancelled";
}

/// <summary>
/// Un comentario con sus respuestas. En el PDF, una respuesta es otra nota que apunta a la primera (IRT), y un estado también: una
/// nota oculta con State y StateModel. Es lo que escriben Acrobat y los demás lectores, y lo que escribe THOR.
/// </summary>
public sealed record CommentTree(CommentNode Root, IReadOnlyList<CommentNode> Replies)
{
    /// <summary>Lo usan igual la ventana (panel y tarjeta) y el motor (qué marcar u ocultar al dibujar).</summary>
    public static List<CommentTree> Build(IReadOnlyList<AnnotationInfo> page)
    {
        ArgumentNullException.ThrowIfNull(page);
        var byIndex = page.ToDictionary(a => a.Index);
        var replies = new Dictionary<int, List<AnnotationInfo>>();
        var states = new Dictionary<int, List<AnnotationInfo>>();
        var roots = new List<AnnotationInfo>();
        foreach (var item in page)
        {
            bool isState = item.State.Length > 0;
            if (item.ReplyTo < 0 || item.Grouped)
            {
                if (!isState) roots.Add(item);
                continue;
            }
            if (Target(item, byIndex) is not { } target)
            {
                if (!isState) roots.Add(item); // responde a algo que ya no está: se muestra suelto
                continue;
            }
            var (into, key) = isState ? (states, target.Index) : (replies, First(target, byIndex));
            if (!into.TryGetValue(key, out var list)) into[key] = list = [];
            list.Add(item);
        }
        return [.. roots.Select(r => new CommentTree(Node(r), replies.TryGetValue(r.Index, out var answers) ? [.. answers.OrderBy(When).Select(Node)] : []))];

        CommentNode Node(AnnotationInfo info)
        {
            if (!states.TryGetValue(info.Index, out var all)) return new CommentNode(info, null, []);
            var history = all.OrderBy(When).ToList(); // con la misma fecha, en el orden del PDF
            // Vale el último, lo haya puesto quien lo haya puesto. Las marcas personales van aparte de la revisión.
            var review = history.LastOrDefault(s => s.State is not ("Marked" or "Unmarked"));
            if (review is { State: "None" } && !history.Any(s => s.State is not ("None" or "Marked" or "Unmarked"))) review = null;
            var mark = history.LastOrDefault(s => s.State is "Marked" or "Unmarked");
            return new CommentNode(info, review ?? (mark is { State: "Marked" } ? mark : null), history);
        }
    }

    public static DateTimeOffset When(AnnotationInfo comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        return PdfDate.Parse(comment.Modified) ?? PdfDate.Parse(comment.Created) ?? DateTimeOffset.MinValue;
    }

    /// <summary>A qué comentario se refiere: un estado puede apuntar al estado anterior y no al comentario.</summary>
    private static AnnotationInfo? Target(AnnotationInfo item, Dictionary<int, AnnotationInfo> all)
    {
        var at = item;
        for (int steps = 0; steps <= all.Count; steps++) // con un límite: un PDF dañado puede tener un círculo
        {
            if (at.ReplyTo < 0 || at.ReplyTo == item.Index || !all.TryGetValue(at.ReplyTo, out var next)) return null;
            if (next.State.Length == 0) return next;
            at = next;
        }
        return null;
    }

    private static int First(AnnotationInfo item, Dictionary<int, AnnotationInfo> all)
    {
        var at = item;
        for (int steps = 0; steps <= all.Count && at.ReplyTo >= 0 && !at.Grouped && all.TryGetValue(at.ReplyTo, out var next); steps++) at = next;
        return at.Index;
    }
}
