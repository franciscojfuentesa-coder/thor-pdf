using System.Text;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Conversion;

public sealed record TextResult(string Text, ConversionReport Report);

/// <summary>
/// El texto del documento en el orden en que se lee: una columna después de la otra, párrafos enteros, tablas con tabuladores, y el encabezado y el pie de cada página en su lugar, sin
/// mezclarse con lo demás.
/// </summary>
public static class TextConversion
{
    /// <param name="pageTitle">La línea que separa las páginas, a partir de su número.</param>
    public static async Task<TextResult> ConvertAsync(IPageSource source, Func<int, string> pageTitle, IReadOnlyList<int>? pages = null, IProgress<ConversionProgress>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(pageTitle);
        pages ??= [.. Enumerable.Range(0, source.PageCount)];
        var document = await ReadAsync(source, pages, progress, ct).ConfigureAwait(false);
        var report = new ConversionReport { Pages = pages.Count };
        var sb = new StringBuilder();
        foreach (var page in document.Pages)
        {
            int number = pages[page.Index] + 1;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(pageTitle(number)).Append("\n\n").Append(PageText(page));
            report.HiddenWords += page.Covered;
            if (page.Kind is PageKind.Picture or PageKind.Blank) report.PicturePages.Add(number);
            if (page.Kind == PageKind.Recognized) report.RecognizedPages.Add(number);
            if (page.Truncated) report.CutPages.Add(number);
        }
        return new TextResult(OoxmlWriter.Clean(sb.ToString()).ReplaceLineEndings("\n"), report);
    }

    internal static async Task<DocumentModel> ReadAsync(IPageSource source, IReadOnlyList<int> pages, IProgress<ConversionProgress>? progress, CancellationToken ct)
    {
        var contents = new List<PageContent>(pages.Count);
        for (int i = 0; i < pages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new ConversionProgress(ConversionStage.Reading, i + 1, pages.Count));
            contents.Add(await source.ReadAsync(pages[i], ct).ConfigureAwait(false));
        }
        return await Task.Run(() => DocumentReader.Read(contents), ct).ConfigureAwait(false);
    }

    /// <summary>Encabezado, contenido y pie de una página, separados por una línea en blanco.</summary>
    internal static string PageText(PageModel page)
    {
        var parts = new[] { string.Join('\n', page.Header.Select(p => p.Text)), DocumentReader.PlainText(page).Trim('\r', '\n'), string.Join('\n', page.Footer.Select(p => p.Text)) };
        string text = string.Join("\n\n", parts.Where(p => p.Length > 0));
        return text.Length == 0 ? "" : text + "\n";
    }
}
