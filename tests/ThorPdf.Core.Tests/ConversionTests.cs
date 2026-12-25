using System.IO.Compression;
using System.Xml.Linq;
using ThorPdf.Core.Conversion;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.Core.Tests;

public class ConversionTests
{
    // Página de 600 × 800 pt; las palabras se dan en puntos y se pasan a coordenadas relativas.
    private static LayoutWord W(string text, float x0, float top, float width, float size = 10) =>
        new(text, x0 / 600f, top / 800f, (x0 + width) / 600f, (top + size * 1.2f) / 800f, size);

    private static PageLayout Page(params LayoutWord[] words) => new(600, 800, words);

    private static PageLayout SampleTable() => Page(
        W("Informe", 50, 40, 60, 16),
        W("Sucursal", 50, 100, 45), W("Enero", 200, 100, 30), W("Total", 330, 100, 28),
        W("Santiago", 50, 116, 42), W("1.250.000", 180, 116, 50), W("3.962.750", 310, 116, 50),
        W("Viña", 50, 132, 24), W("del", 77, 132, 15), W("Mar", 95, 132, 18), W("830.000", 190, 132, 40), W("2.465.250", 310, 132, 50),
        W("Fin", 50, 200, 16));

    [Fact]
    public void Grid_SplitsColumnsByVerticalGaps_KeepsMultiWordCells()
    {
        var all = TextLayout.Grid(SampleTable());
        Assert.True(all[1].All(c => c is null)); // hueco vertical tras el título, como en el original
        var rows = all.Where(r => r.Any(c => c is not null)).ToList();
        Assert.Equal(["Informe", null, null], rows[0]);
        Assert.Equal(["Sucursal", "Enero", "Total"], rows[1]);
        Assert.Equal(["Viña del Mar", "830.000", "2.465.250"], rows[3]);
        Assert.Equal("Fin", rows[^1][0]);
    }

    [Fact]
    public void Blocks_JoinsWrappedLines_RemovesLineEndHyphen_AndBuildsTables()
    {
        var page = Page(
            W("Primera", 50, 40, 40), W("línea", 93, 40, 30), W("cor-", 126, 40, 22),
            W("tada", 50, 52, 25), W("aquí.", 78, 52, 25),
            W("A", 50, 100, 8), W("B", 300, 100, 8),
            W("1", 50, 114, 6), W("2", 300, 114, 6));
        var blocks = TextLayout.Blocks(page);
        Assert.Equal("Primera línea cortada aquí.", blocks[0].Paragraph!.Text);
        Assert.NotNull(blocks[1].Table);
        Assert.Equal(["1", "2"], blocks[1].Table![1]);
    }

    [Theory]
    [InlineData("42", null, 42d)]
    [InlineData("-7", null, -7d)]
    [InlineData("12,5", null, 12.5d)]
    [InlineData("1.250.000", null, 1250000d)]
    [InlineData("1.234,56", null, 1234.56d)]
    [InlineData("1,234.56", null, 1234.56d)]
    [InlineData("830.000", '.', 830000d)]
    [InlineData("830.000", ',', 830d)]
    public void TryParseNumber_AcceptsUnambiguousNumbers(string text, char? group, double expected)
    {
        Assert.True(TextLayout.TryParseNumber(text, out double value, group));
        Assert.Equal(expected, value, 6);
    }

    [Theory]
    [InlineData("00123")]       // código
    [InlineData("830.000")]     // sin contexto
    [InlineData("12/05/2026")]  // fecha
    [InlineData("$1.000")]      // con símbolo
    [InlineData("1.2.3")]       // versión
    [InlineData("1234567890123456")]
    public void TryParseNumber_LeavesAmbiguousAsText(string text) => Assert.False(TextLayout.TryParseNumber(text, out _));

    [Fact]
    public void InferGroupSeparator_UsesUnambiguousCells()
    {
        Assert.Equal('.', TextLayout.InferGroupSeparator(["Total", "1.250.000", "830.000"]));
        Assert.Equal(',', TextLayout.InferGroupSeparator(["1,250,000", "830,000"]));
        Assert.Null(TextLayout.InferGroupSeparator(["12,5", "1,234.56"])); // contradictorio
        Assert.Null(TextLayout.InferGroupSeparator(["830.000"]));
    }

    [Fact]
    public void Xlsx_WritesNumbersAndText_InSheetsWithSafeNames()
    {
        var rows = TextLayout.Grid(SampleTable()).Select(r => (string?[])r).ToList();
        byte[] xlsx = OoxmlWriter.Xlsx([new SheetData("Página 1", rows), new SheetData("Página 1", []), new SheetData("a/b[c]", [])]);
        using var zip = new ZipArchive(new MemoryStream(xlsx));
        var workbook = Load(zip, "xl/workbook.xml");
        var names = workbook.Descendants().Where(e => e.Name.LocalName == "sheet").Select(e => (string)e.Attribute("name")!).ToArray();
        Assert.Equal(["Página 1", "Página 1 (2)", "abc"], names);

        var sheet = Load(zip, "xl/worksheets/sheet1.xml");
        var cells = sheet.Descendants().Where(e => e.Name.LocalName == "c").ToDictionary(e => (string)e.Attribute("r")!);
        Assert.Equal("830000", cells["B5"].Elements().Single(e => e.Name.LocalName == "v").Value); // «830.000» con contexto chileno
        Assert.Equal("inlineStr", (string?)cells["A5"].Attribute("t"));
        Assert.Equal("Viña del Mar", cells["A5"].Value);
        Assert.NotNull(zip.GetEntry("xl/styles.xml"));
        Assert.Null(zip.GetEntry("docProps/core.xml")); // sin metadatos
    }

    [Fact]
    public void Docx_HasParagraphsTablesAndPageBreaks()
    {
        var page = SampleTable();
        byte[] docx = OoxmlWriter.Docx([new WordPage(TextLayout.Blocks(page), 600, 800), new WordPage(TextLayout.Blocks(page), 600, 800)]);
        using var zip = new ZipArchive(new MemoryStream(docx));
        var doc = Load(zip, "word/document.xml");
        Assert.Equal(2, doc.Descendants().Count(e => e.Name.LocalName == "tbl"));
        Assert.Single(doc.Descendants().Where(e => e.Name.LocalName == "br" && e.Attributes().Any(a => a.Value == "page")));
        Assert.Contains("Viña del Mar", doc.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Una página sin texto va como imagen, entera y dentro de los márgenes; las demás no cambian.</summary>
    [Theory]
    [InlineData(595, 842)]
    [InlineData(1920, 1080)]
    [InlineData(200, 14000)]
    public void Docx_CarriesPagesWithoutText_AsPictures(float width, float height)
    {
        byte[] jpeg = Convert.FromBase64String("/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDACgcHiMeGSgjISMtKygwPGRBPDc3PHtYXUlkkYCZlo+AjIqgtObDoKrarYqMyP/L2u71////m8H////6/+b9//j/wAALCAAIAAgBAREA/8QAFAABAAAAAAAAAAAAAAAAAAAABP/EABQQAQAAAAAAAAAAAAAAAAAAAAD/2gAIAQEAAD8AO//Z");
        byte[] docx = OoxmlWriter.Docx([new WordPage(TextLayout.Blocks(SampleTable()), 595, 842), new WordPage([], width, height, jpeg), new WordPage([], 595, 842)]);
        if (Environment.GetEnvironmentVariable("THOR_MUESTRAS") is { Length: > 0 } folder) File.WriteAllBytes(Path.Combine(folder, $"imagen-{width}x{height}.docx"), docx);
        using var zip = new ZipArchive(new MemoryStream(docx));
        using (var image = zip.GetEntry("word/media/pagina2.jpg")!.Open())
        {
            var back = new MemoryStream();
            image.CopyTo(back);
            Assert.Equal(jpeg, back.ToArray());
        }
        var relation = Assert.Single(Load(zip, "word/_rels/document.xml.rels").Root!.Elements());
        var doc = Load(zip, "word/document.xml");
        Assert.Equal((string?)relation.Attribute("Id"), doc.Descendants().Single(e => e.Name.LocalName == "blip").Attributes().Single(a => a.Name.LocalName == "embed").Value);
        Assert.Equal("media/pagina2.jpg", (string?)relation.Attribute("Target"));
        Assert.Contains("jpg", Load(zip, "[Content_Types].xml").Root!.Elements().Select(e => (string?)e.Attribute("Extension")));

        var size = doc.Descendants().Single(e => e.Name.LocalName == "extent");
        double cx = (double)size.Attribute("cx")! / 12700, cy = (double)size.Attribute("cy")! / 12700;
        Assert.InRange(cx, 1, 595 - 72);
        Assert.InRange(cy, 1, 842 - 72);
        Assert.Equal(width / height, cx / cy, 0.02 * width / height); // sin deformarla
        Assert.Equal(2, doc.Descendants().Count(e => e.Name.LocalName == "br")); // tres páginas
    }

    [Fact]
    public void Pptx_HasOneSlidePerPage_WithImageAndNotes()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        byte[] pptx = OoxmlWriter.Pptx([new SlideData(png, 595, 842, "Hola <mundo> & \u0001más"), new SlideData(png, 842, 595, "")]);
        using var zip = new ZipArchive(new MemoryStream(pptx));
        var pres = Load(zip, "ppt/presentation.xml");
        Assert.Equal(2, pres.Descendants().Count(e => e.Name.LocalName == "sldId"));
        Assert.NotNull(zip.GetEntry("ppt/media/image2.png"));
        var notes = Load(zip, "ppt/notesSlides/notesSlide1.xml");
        Assert.Contains("Hola <mundo> & más", notes.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));
        foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal) || e.FullName.EndsWith(".rels", StringComparison.Ordinal)))
        {
            Load(zip, entry.FullName); // todo XML bien formado
        }
    }

    [Fact]
    public void PageLayout_RoundTripsAndRejectsBadPositions()
    {
        var page = SampleTable();
        var back = MessageCodec.DecodePageLayout(MessageCodec.Encode(page));
        Assert.Equal(page.Words, back.Words);

        var bad = new PageLayout(600, 800, [new LayoutWord("x", 0.5f, 0.5f, 1.5f, 0.6f, 10)]);
        Assert.ThrowsAny<Exception>(() => MessageCodec.DecodePageLayout(MessageCodec.Encode(bad)));
    }

    private static XDocument Load(ZipArchive zip, string name)
    {
        using var s = zip.GetEntry(name)!.Open();
        return XDocument.Load(s);
    }
}
