using System.Globalization;
using System.Windows;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;

namespace ThorPdf.App.ViewModels;

/// <summary>Qué comentarios muestra el panel.</summary>
public enum CommentFilter { All, Pending, Resolved }

/// <summary>Un comentario en el panel lateral, o una respuesta a otro.</summary>
public sealed record CommentEntry(AnnotationInfo Info)
{
    private const int PreviewChars = 600;

    /// <summary>El último estado que le puso alguien (null: ninguno).</summary>
    public AnnotationInfo? Status { get; init; }

    public bool IsReply { get; init; }

    /// <summary>Cuántas respuestas tiene.</summary>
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
            ? when.LocalDateTime.ToString("g", CultureInfo.CurrentCulture) : "";
        return author.Length == 0 ? date : date.Length == 0 ? author : author + " · " + date;
    }

    public string StatusText => Status is null ? "" : StateName(Status.State);

    public bool HasStatus => StatusText.Length > 0;

    public string StatusToolTip => Status is null ? "" : Describe(Status) is { Length: > 0 } by ? L.F($"{StatusText} por {by}") : StatusText;

    /// <summary>
    /// Ya no hay nada pendiente: alguien lo dio por completado, rechazado o cancelado. «Aceptado» no lo cierra: falta hacerlo;
    /// «Marcado» es una señal personal de quien revisa.
    /// </summary>
    public bool IsResolved => Status?.State is "Completed" or "Rejected" or "Cancelled";

    internal static string StateName(string state) => state switch
    {
        "Completed" => L.T("Completado"),
        "Accepted" => L.T("Aceptado"),
        "Rejected" => L.T("Rechazado"),
        "Cancelled" => L.T("Cancelado"),
        "Marked" => L.T("Marcado"),
        _ => "",
    };

    public Thickness Indent => new(IsReply ? 20 : 2, 3, 2, 3);

    public System.Windows.Media.Brush ColorBrush => Info.Rgb < 0
        ? System.Windows.Media.Brushes.Transparent
        : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)(Info.Rgb >> 16), (byte)(Info.Rgb >> 8), (byte)Info.Rgb));

    public string AccessibleName => string.Join(". ", new[] { Header, Byline, StatusText, HasText ? Text : "" }.Where(t => t.Length > 0));
}

/// <summary>
/// Un comentario con sus respuestas. En el PDF, una respuesta es otra nota que apunta a la primera (IRT), y un estado también:
/// una nota oculta con State y StateModel. Es lo que escriben Acrobat y los demás lectores.
/// </summary>
public sealed record CommentThread(CommentEntry Root, IReadOnlyList<CommentEntry> Replies)
{
    /// <summary>Arma los hilos de una página a partir de sus comentarios, en el orden del PDF.</summary>
    public static List<CommentThread> Build(IReadOnlyList<AnnotationInfo> page)
    {
        var byIndex = page.ToDictionary(a => a.Index);
        var replies = new Dictionary<int, List<AnnotationInfo>>();
        var states = new Dictionary<(int Index, bool Mark), AnnotationInfo>();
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
            if (isState)
            {
                // Vale el último, lo haya puesto quien lo haya puesto. «Ninguno» y «sin marcar» lo quitan. La marca va aparte de la revisión.
                var key = (target.Index, item.State is "Marked" or "Unmarked");
                if (!states.TryGetValue(key, out var last) || When(item) >= When(last)) states[key] = item;
                continue;
            }
            int root = First(target, byIndex);
            if (!replies.TryGetValue(root, out var list)) replies[root] = list = [];
            list.Add(item);
        }
        return [.. roots.Select(r =>
        {
            var answers = replies.GetValueOrDefault(r.Index, []).OrderBy(When).Select(a => new CommentEntry(a) { IsReply = true, Status = Status(a.Index) }).ToList();
            return new CommentThread(new CommentEntry(r) { Status = Status(r.Index), Replies = answers.Count }, answers);
        })];

        AnnotationInfo? Status(int index) =>
            states.TryGetValue((index, false), out var review) && review.State != "None" ? review
            : states.TryGetValue((index, true), out var mark) && mark.State == "Marked" ? mark : null;
    }

    private static DateTimeOffset When(AnnotationInfo a) => PdfDate.Parse(a.Modified) ?? PdfDate.Parse(a.Created) ?? DateTimeOffset.MinValue;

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

    public bool Matches(CommentFilter filter, string query)
    {
        if (filter != CommentFilter.All && Root.IsResolved != (filter == CommentFilter.Resolved)) return false;
        return query.Length == 0 || Has(Root.Info, query) || Replies.Any(r => Has(r.Info, query));
    }

    /// <summary>Busca en el texto y el autor, sin distinguir mayúsculas ni tildes.</summary>
    private static bool Has(AnnotationInfo info, string query)
    {
        const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        return compare.IndexOf(info.Contents, query, Loose) >= 0 || compare.IndexOf(info.Author, query, Loose) >= 0;
    }
}
