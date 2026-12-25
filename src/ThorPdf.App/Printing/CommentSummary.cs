using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;

namespace ThorPdf.App.Printing;

/// <summary>
/// El texto de los comentarios en hojas aparte: lo que en la página se ve como un ícono, en papel no se puede abrir. Va en negro sobre blanco, sin los colores del tema.
/// </summary>
internal static class CommentSummary
{
    private const double Margin = 56, Indent = 22, TitleSize = 18, HeadSize = 12.5, TextSize = 12;
    private static readonly Typeface Plain = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Strong = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    /// <summary>Las hojas del resumen, del tamaño del papel. Ninguna si esas páginas no tienen comentarios.</summary>
    public static List<Drawing> Draw(string title, IEnumerable<CommentThread> threads, Size paper)
    {
        var sheets = new List<DrawingGroup>();
        DrawingContext? dc = null;
        double width = Math.Max(60, paper.Width - 2 * Margin), bottom = Math.Max(Margin + 60, paper.Height - Margin), y = 0;
        int page = -1;
        foreach (var thread in threads)
        {
            if (dc is null)
            {
                NewSheet();
                Write(L.F($"Comentarios de «{title}»"), Strong, TitleSize, 0, 0);
            }
            if (thread.Root.Info.PageIndex != page)
            {
                page = thread.Root.Info.PageIndex;
                y += 12;
                Write(L.F($"Página {page + 1}"), Strong, 14, 0, 40);
            }
            Entry(thread.Root, 0);
            foreach (var reply in thread.Replies) Entry(reply, Indent);
        }
        dc?.Close();
        for (int i = 0; i < sheets.Count; i++)
        {
            using var foot = sheets[i].Append();
            var number = Text(L.F($"Resumen de comentarios · {i + 1} de {sheets.Count}"), Plain, 10, width);
            foot.DrawText(number, new Point(paper.Width - Margin - number.Width, bottom + 14));
        }
        foreach (var sheet in sheets) sheet.Freeze();
        return [.. sheets];

        void NewSheet()
        {
            dc?.Close();
            var sheet = new DrawingGroup();
            sheets.Add(sheet);
            dc = sheet.Open();
            y = Margin;
        }

        void Entry(CommentEntry entry, double indent)
        {
            y += 6;
            string head = string.Join(" · ", new[] { entry.Kind, entry.Byline, entry.StatusText }.Where(t => t.Length > 0));
            Write(head, Strong, HeadSize, indent, 30); // el encabezado no queda solo al pie
            string body = entry.Info.Contents.Trim();
            if (body.Length > 0) Write(body, Plain, TextSize, indent, 0);
            else if (!entry.IsReply) Write(L.T("(sin texto)"), Plain, TextSize, indent, 0);
        }

        // Escribe, y lo que no cabe sigue en la hoja siguiente.
        void Write(string text, Typeface face, double size, double indent, double keepBelow)
        {
            text = text.ReplaceLineEndings("\n");
            double room = width - indent;
            if (y + size * 1.4 + keepBelow > bottom) NewSheet();
            while (text.Length > 0)
            {
                int fits = Fits(text, face, size, room, bottom - y);
                if (fits == 0)
                {
                    if (y <= Margin) return; // un papel donde no cabe ni un renglón
                    NewSheet();
                    continue;
                }
                var part = Text(text[..fits], face, size, room);
                dc!.DrawText(part, new Point(Margin + indent, y));
                y += part.Height + 2;
                text = text[fits..].TrimStart(' ', '\n');
                if (text.Length > 0) NewSheet();
            }
        }
    }

    /// <summary>Cuántas letras caben en ese alto, cortando entre palabras si se puede.</summary>
    private static int Fits(string text, Typeface face, double size, double width, double height)
    {
        // De una vez no se mide más de lo que cabría en una hoja: un comentario puede tener 100.000 letras.
        int high = Math.Min(text.Length, 12_000), low = 0;
        if (high == text.Length && Text(text, face, size, width).Height <= height) return text.Length;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (Text(text[..middle], face, size, width).Height <= height) low = middle;
            else high = middle - 1;
        }
        int space = low == 0 ? -1 : text.LastIndexOfAny([' ', '\n'], low - 1);
        int cut = space > low / 2 ? space + 1 : low;
        return cut > 0 && cut < text.Length && char.IsHighSurrogate(text[cut - 1]) ? cut - 1 : cut;
    }

    private static FormattedText Text(string text, Typeface face, double size, double width) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, Brushes.Black, 1) { MaxTextWidth = width };
}
