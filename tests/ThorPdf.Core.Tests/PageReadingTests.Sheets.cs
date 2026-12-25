using System.IO.Compression;
using System.Xml.Linq;
using ThorPdf.Core.Conversion;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.Core.Tests;

/// <summary>Lo mismo, hacia Excel, PowerPoint y texto plano.</summary>
public partial class PageReadingTests
{
    private const string NsS = "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}";

    /// <summary>Un libro abierto: nombre de cada hoja, sus celdas («A1» → tipo y contenido) y las celdas unidas.</summary>
    private sealed class Book
    {
        public readonly List<(string Name, Dictionary<string, (bool Number, string Value, string Format)> Cells, string[] Merged, bool Picture)> Sheets = [];
        public readonly string All;
        public readonly string[] Parts;

        public Book(byte[] xlsx)
        {
            using var zip = new ZipArchive(new MemoryStream(xlsx));
            Parts = [.. zip.Entries.Select(e => e.FullName)];
            XDocument Xml(string name)
            {
                using var s = zip.GetEntry(name)!.Open();
                return XDocument.Load(s);
            }
            All = string.Concat(zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal) || e.FullName.EndsWith(".rels", StringComparison.Ordinal)).Select(e => Xml(e.FullName).ToString()));
            var styles = Xml("xl/styles.xml");
            var formats = styles.Descendants(NsS + "numFmt").ToDictionary(f => f.Attribute("numFmtId")!.Value, f => f.Attribute("formatCode")!.Value);
            var cellFormats = styles.Descendants(NsS + "cellXfs").Single().Elements().Select(x => x.Attribute("numFmtId")?.Value ?? "0").Select(id => formats.GetValueOrDefault(id, id)).ToList();
            int n = 0;
            foreach (var sheet in Xml("xl/workbook.xml").Descendants(NsS + "sheet"))
            {
                string path = $"xl/worksheets/sheet{++n}.xml";
                var xml = Xml(path);
                Sheets.Add((sheet.Attribute("name")!.Value,
                    xml.Descendants(NsS + "c").Where(c => c.HasElements).ToDictionary(c => c.Attribute("r")!.Value, c => (c.Attribute("t")?.Value != "inlineStr",
                        string.Concat(c.Descendants().Where(e => e.Name.LocalName is "v" or "t").Select(e => e.Value)), cellFormats[int.Parse(c.Attribute("s")?.Value ?? "0", System.Globalization.CultureInfo.InvariantCulture)])),
                    [.. xml.Descendants(NsS + "mergeCell").Select(m => m.Attribute("ref")!.Value)], xml.Descendants(NsS + "drawing").Any()));
            }
        }
    }

    /// <summary>Una tabla con líneas: cada celda mide 100 × 20 y el texto va a la izquierda.</summary>
    private static Sheet Table(Sheet sheet, float top, params string[][] rows)
    {
        int columns = rows[0].Length;
        for (int r = 0; r <= rows.Length; r++) sheet.Rule(50, top + 20 * r, 50 + 100 * columns, top + 20 * r);
        for (int c = 0; c <= columns; c++) sheet.Rule(50 + 100 * c, top, 50 + 100 * c, top + 20 * rows.Length);
        for (int r = 0; r < rows.Length; r++)
        {
            for (int c = 0; c < columns; c++) if (rows[r][c].Length > 0) sheet.Line(55 + 100 * c, top + 14 + 20 * r, rows[r][c], bold: r == 0);
        }
        return sheet;
    }

    private static async Task<(Book Book, ConversionReport Report)> Excel(SheetMode mode, params PageContent[] pages)
    {
        var result = await SheetConversion.ConvertAsync(new Source(pages), mode, NumberRegion.Chile);
        return (new Book(result.Xlsx), result.Report);
    }

    [Fact]
    public async Task Excel_KeepsEachKindOfData()
    {
        var (book, _) = await Excel(SheetMode.Tables, Table(new Sheet(), 100,
            ["Dato", "Valor", "Otro"], ["Monto", "$1.250.000", "-35.900"], ["Tasa", "12,5 %", "25/12/2026"], ["Código", "001234", "12.345.678-9"]).Page);
        var cells = Assert.Single(book.Sheets).Cells;
        Assert.Equal((true, "1250000"), (cells["B2"].Number, cells["B2"].Value));
        Assert.Contains("$", cells["B2"].Format, StringComparison.Ordinal);
        Assert.Equal((true, "-35900"), (cells["C2"].Number, cells["C2"].Value));
        Assert.Equal((true, "0.125"), (cells["B3"].Number, cells["B3"].Value));
        Assert.Contains("%", cells["B3"].Format, StringComparison.Ordinal);
        Assert.Equal((true, new DateTime(2026, 12, 25).ToOADate()), (cells["C3"].Number, double.Parse(cells["C3"].Value, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal((false, "001234"), (cells["B4"].Number, cells["B4"].Value));
        Assert.Equal((false, "12.345.678-9"), (cells["C4"].Number, cells["C4"].Value));
        Assert.Equal((false, "Dato"), (cells["A1"].Number, cells["A1"].Value));
    }

    /// <summary>Un PDF hostil puede traer texto que Excel ejecutaría si fuera una fórmula, o vínculos. Queda como texto y no hay nada activo.</summary>
    [Fact]
    public async Task Excel_CarriesNothingActive()
    {
        var sheet = Table(new Sheet(), 100, ["Nombre", "Dato"], ["=cmd|'/c", "=1+1"], ["@SUM(A1)", "+56912345678"]);
        sheet.Links.Add(new ContentLink(50, 100, 200, 140, "https://ejemplo.invalid/"));
        foreach (var mode in new[] { SheetMode.Pages, SheetMode.Tables, SheetMode.Joined, SheetMode.Picture })
        {
            var (book, _) = await Excel(mode, sheet.Page);
            Assert.DoesNotContain("<f>", book.All.Replace("<f ", "<f>", StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.DoesNotContain("ejemplo.invalid", book.All, StringComparison.Ordinal);
            Assert.DoesNotContain("TargetMode=\"External\"", book.All, StringComparison.Ordinal);
            Assert.DoesNotContain(book.Parts, p => p.Contains("vba", StringComparison.OrdinalIgnoreCase) || p.Contains("docProps", StringComparison.Ordinal) || p.Contains("externalLinks", StringComparison.Ordinal) || p.Contains("connections", StringComparison.Ordinal));
            if (mode != SheetMode.Picture) Assert.Equal((false, "=1+1"), (book.Sheets[0].Cells["B2"].Number, book.Sheets[0].Cells["B2"].Value));
        }
    }

    [Fact]
    public async Task Excel_TellsApartItsModes()
    {
        var first = Table(new Sheet().Line(50, 60, "Un párrafo aparte de la tabla."), 100, ["Mes", "Gasto"], ["Enero", "1.500"], ["Febrero", "2.700"]);
        var second = new Sheet().Line(50, 100, "Aquí no hay ninguna tabla, solo un párrafo.");

        var (pages, all) = await Excel(SheetMode.Pages, first.Page, second.Page);
        Assert.Equal(2, pages.Sheets.Count);
        Assert.Contains(pages.Sheets[0].Cells.Values, c => c.Value.Contains("aparte", StringComparison.Ordinal));
        Assert.Contains(pages.Sheets[1].Cells.Values, c => c.Value.Contains("ninguna tabla", StringComparison.Ordinal));
        Assert.Equal(2, all.Sheets);

        var (tables, report) = await Excel(SheetMode.Tables, first.Page, second.Page);
        Assert.DoesNotContain(Assert.Single(tables.Sheets).Cells.Values, c => c.Value.Contains("aparte", StringComparison.Ordinal));
        Assert.Equal([1], report.TextLeftOut); // y se dice qué quedó fuera
        Assert.Equal([2], report.PagesWithoutTables);

        var (picture, _) = await Excel(SheetMode.Picture, first.Page, second.Page);
        Assert.All(picture.Sheets, s => Assert.True(s.Picture && s.Cells.Count == 0 && s.Name.Contains("imagen", StringComparison.Ordinal)));
    }

    /// <summary>Unidas, la tabla que sigue queda entera y con sus títulos una sola vez; por separado, cada parte en su hoja.</summary>
    [Fact]
    public async Task Excel_JoinsATableThatContinues()
    {
        string[][] rows = [["Fecha", "Detalle", "Monto"], .. Enumerable.Range(1, 31).Select(i => new[] { $"{i:00}/12/2026", $"Compra{i}", $"${i}.000" })];
        PageContent[] pages = [Table(new Sheet(), 100, rows).Page, Table(new Sheet(), 60, [rows[0], ["01/01/2027", "Compra32", "$32.000"], ["02/01/2027", "Compra33", "$33.000"]]).Page];
        var (apart, _) = await Excel(SheetMode.Tables, pages);
        Assert.Equal(2, apart.Sheets.Count);
        var (joined, report) = await Excel(SheetMode.Joined, pages);
        var cells = Assert.Single(joined.Sheets).Cells;
        Assert.Equal(1, report.JoinedTables);
        Assert.Single(cells.Values, c => c.Value == "Detalle");
        Assert.Equal("Compra33", cells["B34"].Value);
        Assert.Equal("33000", cells["C34"].Value);
    }

    [Fact]
    public async Task Excel_WithoutTables_OrText_SaysSo()
    {
        var text = new Sheet().Line(50, 100, "Solo un párrafo.").Page;
        await Assert.ThrowsAsync<NoTablesException>(() => Excel(SheetMode.Tables, text));
        await Assert.ThrowsAsync<NoTablesException>(() => Excel(SheetMode.Joined, text));
        await Assert.ThrowsAsync<NoTextException>(() => Excel(SheetMode.Pages, new Sheet().Page));
    }

    /// <summary>Lo ambiguo no se adivina.</summary>
    [Fact]
    public async Task Excel_KeepsDoubtfulData_AsText_AndCountsIt()
    {
        var result = await SheetConversion.ConvertAsync(new Source(Table(new Sheet(), 100, ["Fecha", "Cantidad"], ["05/06/2026", "1.250"], ["07/08/2026", "3.400"]).Page), SheetMode.Tables, region: null);
        var cells = new Book(result.Xlsx).Sheets[0].Cells;
        Assert.Equal((false, "05/06/2026"), (cells["A2"].Number, cells["A2"].Value));
        Assert.Equal((false, "1.250"), (cells["B2"].Number, cells["B2"].Value));
        Assert.Equal(4, result.Report.AmbiguousCells);
    }

    [Fact]
    public async Task PlainText_ReadsColumnsInOrder_WithHeadersApart()
    {
        string[] names = ["", "roja", "verde", "azul"];
        PageContent Page(int n)
        {
            var sheet = new Sheet().Line(50, 30, "Informe ficticio").Line(290, 780, $"{n}");
            for (int i = 0; i < 8; i++)
            {
                sheet.Line(50, 100 + 13 * i, $"izquierda{i} de la hoja {names[n]} con palabras y").Line(320, 100 + 13 * i, $"derecha{i} de la hoja {names[n]} con palabras y");
            }
            return sheet.Page;
        }
        var result = await TextConversion.ConvertAsync(new Source(Page(1), Page(2), Page(3)), n => $"[{n}]");
        string first = result.Text[..result.Text.IndexOf("[2]", StringComparison.Ordinal)];
        Assert.True(first.StartsWith("[1]\n\nInforme ficticio\n\n", StringComparison.Ordinal), first);
        Assert.True(first.IndexOf("izquierda7", StringComparison.Ordinal) < first.IndexOf("derecha0", StringComparison.Ordinal), first);
        Assert.EndsWith("\n\n1", first.TrimEnd(), StringComparison.Ordinal);
        Assert.DoesNotContain('\r', result.Text);
        Assert.Equal(1, first.Split("izquierda3").Length - 1);
    }

    [Fact]
    public async Task PowerPoint_HasOneSlidePerPage_WithItsPicture_AndItsTextInTheNotes()
    {
        var wide = new PageContent(800, 600, [Plain], [new ContentWord("Acostada", 50, 50, 100, 62, 60, 10, 0)], [], []);
        var result = await SlideConversion.ConvertAsync(new Source(new Sheet().Line(50, 100, "Primera lámina").Page, wide, new Sheet().Page));
        using var zip = new ZipArchive(new MemoryStream(result.Pptx));
        Assert.Equal(3, zip.Entries.Count(e => e.FullName.StartsWith("ppt/slides/slide", StringComparison.Ordinal)));
        Assert.Equal(3, zip.Entries.Count(e => e.FullName.StartsWith("ppt/media/", StringComparison.Ordinal)));
        Assert.All(zip.Entries.Where(e => e.FullName.StartsWith("ppt/media/", StringComparison.Ordinal)), e => Assert.True(e.Length > 100));
        string Part(string name)
        {
            using var r = new StreamReader(zip.GetEntry(name)!.Open());
            return r.ReadToEnd();
        }
        Assert.Contains("lámina", Part("ppt/notesSlides/notesSlide1.xml"), StringComparison.Ordinal);
        Assert.Contains("Acostada", Part("ppt/notesSlides/notesSlide2.xml"), StringComparison.Ordinal);
        Assert.Equal([3], result.Report.BlankPages); // vacía porque también lo está en el PDF
        // La acostada, en una presentación vertical: entera, centrada y con su proporción.
        var ext = System.Text.RegularExpressions.Regex.Match(Part("ppt/slides/slide2.xml"), "<a:ext cx=\"(\\d+)\" cy=\"(\\d+)\"/></a:xfrm><a:prstGeom");
        Assert.Equal(800 / 600.0, long.Parse(ext.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) / (double)long.Parse(ext.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), 3);
    }

    /// <summary>Ninguna conversión sigue después de cancelar.</summary>
    [Fact]
    public async Task EveryConversion_CanBeCancelled()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        var source = new Source(new Sheet().Line(50, 100, "Texto").Page);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SheetConversion.ConvertAsync(source, SheetMode.Pages, null, ct: stop.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SlideConversion.ConvertAsync(source, ct: stop.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TextConversion.ConvertAsync(source, n => "", ct: stop.Token));
    }

    [Theory]
    [InlineData(595, 842, 150, 1239, 1754, 150)]
    [InlineData(612, 792, 72, 612, 792, 72)]
    [InlineData(612, 792, 1200, 7032, 9100, 827)] // no cabe entera: sale a la mayor resolución que se puede
    [InlineData(100, 14400, 600, 113, 16384, 82)]
    public void ImageSize_StaysWithinWhatTheEngineDraws(double w, double h, int dpi, int width, int height, int real)
    {
        var size = ImageSize.Of(w, h, dpi);
        Assert.Equal((width, height, real), (size.Width, size.Height, (int)Math.Round(size.Dpi)));
        Assert.True((long)size.Width * size.Height <= Limits.MaxBitmapPixels && Math.Max(size.Width, size.Height) <= Limits.MaxBitmapDimension);
    }
}
