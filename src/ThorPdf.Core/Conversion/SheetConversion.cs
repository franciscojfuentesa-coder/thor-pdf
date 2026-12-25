using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Conversion;

/// <summary>Cómo debe quedar el libro de Excel.</summary>
public enum SheetMode
{
    /// <summary>Una hoja por página, con todo su texto y sus tablas.</summary>
    Pages,

    /// <summary>Solo las tablas, cada una en su hoja.</summary>
    Tables,

    /// <summary>Solo las tablas, y la que sigue en otra página queda entera en una sola hoja.</summary>
    Joined,

    /// <summary>La imagen de cada página: para mirar, no para calcular.</summary>
    Picture,
}

/// <summary>Se pidieron solo las tablas y no se encontró ninguna.</summary>
public sealed class NoTablesException() : Exception("No se encontraron tablas.");

public sealed record SheetResult(byte[] Xlsx, ConversionReport Report);

/// <summary>Convierte un documento a Excel.</summary>
public static class SheetConversion
{
    public static async Task<SheetResult> ConvertAsync(IPageSource source, SheetMode mode, NumberRegion? region, IReadOnlyList<int>? pages = null, IProgress<ConversionProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        pages ??= [.. Enumerable.Range(0, source.PageCount)];
        var contents = new List<PageContent>(pages.Count);
        for (int i = 0; i < pages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new ConversionProgress(ConversionStage.Reading, i + 1, pages.Count));
            contents.Add(await source.ReadAsync(pages[i], ct).ConfigureAwait(false));
        }
        if (mode != SheetMode.Picture && contents.TrueForAll(c => c.Words.Length == 0)) throw new NoTextException();
        var document = await Task.Run(() => DocumentReader.Read(contents), ct).ConfigureAwait(false);
        contents.Clear();
        var report = new ConversionReport { Pages = pages.Count };
        var builder = new SheetBuilder(document, region, source.HasFont, report);
        var sheets = new List<Sheet>();
        if (mode is SheetMode.Tables or SheetMode.Joined)
        {
            var tables = await Task.Run(() => builder.Tables(mode == SheetMode.Joined), ct).ConfigureAwait(false);
            if (tables.Count == 0) throw new NoTablesException();
            sheets.AddRange(await Task.Run(() => builder.SheetsOf(tables), ct).ConfigureAwait(false));
            foreach (var page in document.Pages)
            {
                bool any = PageModel.Walk(page.Blocks).OfType<TableBlock>().Any(t => t.IsData);
                if (page.Kind == PageKind.Picture) report.PicturePages.Add(page.Index + 1);
                else if (!any) report.PagesWithoutTables.Add(page.Index + 1);
                else if (Outside(page.Blocks).Any()) report.TextLeftOut.Add(page.Index + 1);
            }
        }
        long used = 0;
        foreach (var page in document.Pages)
        {
            ct.ThrowIfCancellationRequested();
            int number = page.Index + 1;
            report.HiddenWords += page.Covered;
            if (page.Truncated) report.CutPages.Add(number);
            if (page.Kind == PageKind.Recognized && mode != SheetMode.Picture) report.RecognizedPages.Add(number);
            if (mode is SheetMode.Tables or SheetMode.Joined) continue;
            progress?.Report(new ConversionProgress(ConversionStage.Pictures, number, pages.Count));
            if (mode == SheetMode.Pages && page.Kind is PageKind.Text or PageKind.Recognized)
            {
                sheets.Add(await Task.Run(() => builder.SheetOf(page), ct).ConfigureAwait(false));
                continue;
            }
            if (page.Kind == PageKind.Blank)
            {
                report.BlankPages.Add(number);
                sheets.Add(new Sheet { Name = L.F($"Página {number}"), Landscape = page.Width > page.Height });
                continue;
            }
            // Una página sin texto, o la modalidad visual: su imagen, con un nombre que lo dice.
            PictureData? picture = null;
            if (used >= WordConversion.MaxPictures) report.PicturesLeftOut++;
            else
            {
                picture = await WordConversion.DrawAsync(source, page, pages[page.Index], new FigureBlock { Box = new Box(0, 0, page.Width, page.Height), WithText = true }, ct).ConfigureAwait(false);
                used += picture?.Data.Length ?? 0;
            }
            if (picture is not null)
            {
                report.Pictures++;
                report.PicturePages.Add(number);
            }
            sheets.Add(new Sheet { Name = L.F($"Página {number} (imagen)"), Landscape = page.Width > page.Height, Picture = picture, PictureWidth = page.Width, PictureHeight = page.Height });
        }
        report.Sheets = sheets.Count;
        progress?.Report(new ConversionProgress(ConversionStage.Writing, pages.Count, pages.Count));
        byte[] xlsx = await Task.Run(() => SheetWriter.Write(sheets), ct).ConfigureAwait(false);
        return new SheetResult(xlsx, report);
    }

    /// <summary>Los párrafos que no están en una tabla de datos.</summary>
    private static IEnumerable<ParagraphBlock> Outside(IEnumerable<PageBlock> blocks) => blocks.SelectMany(b => b switch
    {
        ParagraphBlock p => [p],
        ColumnsBlock c => Outside(c.Columns.SelectMany(x => x)),
        TableBlock { IsData: false } t => Outside(t.Cells.SelectMany(c => c.Blocks)),
        _ => Enumerable.Empty<ParagraphBlock>(),
    });
}
