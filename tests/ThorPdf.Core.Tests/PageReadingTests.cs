using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ThorPdf.Core.Conversion;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.Core.Tests;

/// <summary>Reconstruir párrafos, listas, tablas y columnas a partir de palabras con su posición, y escribirlas en Word.</summary>
public partial class PageReadingTests
{
    private static readonly ContentStyle Plain = new("Helvetica", false, false, 0), Bold = new("Helvetica-Bold", true, false, 0);

    /// <summary>Una página de 600 × 800 escrita palabra por palabra; cada letra mide media vez el tamaño.</summary>
    private sealed class Sheet
    {
        public readonly List<ContentWord> Words = [];
        public readonly List<ContentShape> Shapes = [];
        public readonly List<ContentLink> Links = [];

        public Sheet Line(float x, float y, string text, bool bold = false, float size = 10, float space = 0.3f)
        {
            foreach (string word in text.Split(' '))
            {
                float width = word.Length * size * 0.5f;
                Words.Add(new ContentWord(word, x, y - 0.8f * size, x + width, y + 0.2f * size, y, size, bold ? 1 : 0));
                x += width + space * size;
            }
            return this;
        }

        public Sheet Rule(float x0, float y0, float x1, float y1)
        {
            Shapes.Add(new ContentShape(ContentShapeKind.Rule, x0, y0, x1, y1));
            return this;
        }

        public PageContent Page => new(600, 800, [Plain, Bold], [.. Words], [.. Shapes], [.. Links]);
    }

    private static PageModel Read(Sheet sheet) => PageReader.Read(sheet.Page, 0);

    private static string[] Texts(IEnumerable<PageBlock> blocks) => [.. blocks.OfType<ParagraphBlock>().Select(p => p.Text)];

    // ---------------------------------------------------------------- Párrafos y listas

    [Fact]
    public void Lines_BecomeParagraphs()
    {
        var page = Read(new Sheet()
            .Line(50, 100, "Este primer párrafo tiene varias palabras y llega hasta casi el margen derecho de la hoja")
            .Line(50, 113, "y sigue en la segunda línea.")
            .Line(50, 140, "Este otro empieza después de un espacio y también ocupa el renglón completo de la hoja, sí")
            .Line(50, 153, "señor."));
        Assert.Equal(2, page.Blocks.Count);
        Assert.EndsWith("hoja y sigue en la segunda línea.", Texts(page.Blocks)[0], StringComparison.Ordinal);
        Assert.EndsWith("sí señor.", Texts(page.Blocks)[1], StringComparison.Ordinal);
    }

    private static Sheet Stack(Sheet sheet, string letters, float x = 30, float y = 105, float pitch = 15)
    {
        for (int i = 0; i < letters.Length; i++) sheet.Line(x, y + i * pitch, letters[i].ToString(), size: 12);
        return sheet;
    }

    /// <summary>Una palabra escrita hacia abajo en el margen no se mete entre los párrafos, y sigue siendo una palabra.</summary>
    [Fact]
    public void StackedLetters_AreOneWord_ApartFromTheParagraphs()
    {
        var body = new Sheet();
        for (int i = 0; i < 9; i++) body.Line(90, 100 + i * 13, "Este párrafo tiene varias palabras y llega hasta casi el margen derecho de la hoja sí");
        var page = Read(Stack(body, "APILADO"));
        Assert.Single(page.Blocks);
        Assert.DoesNotContain("A P", Texts(page.Blocks)[0], StringComparison.Ordinal);
        var side = Assert.Single(page.Rotated);
        Assert.Equal(("APILADO", 15f, 0), (side.Runs.Single().Text, side.Stacked, side.Angle));
    }

    /// <summary>Alternativas, columnas de una tabla y pocas letras no son una palabra apilada.</summary>
    [Fact]
    public void LooseLetters_AreNotAWord()
    {
        Assert.Empty(Read(Stack(new Sheet(), "ABCDE")).Rotated);
        Assert.Empty(Read(Stack(new Sheet(), "SOL")).Rotated);
        var table = Stack(new Sheet(), "SNSSN");
        for (int i = 0; i < 5; i++) table.Line(200, 105 + i * 15, "Fila ficticia de una tabla");
        Assert.Empty(Read(table).Rotated);
        var answers = Stack(new Sheet(), "SNSSN");
        for (int i = 0; i < 5; i++) answers.Line(45, 105 + i * 15, "respuesta");
        Assert.Empty(Read(answers).Rotated);
    }

    [Fact]
    public void Lists_KeepTheirMark_AndTheirContinuation()
    {
        var page = Read(new Sheet().Line(50, 100, "Reglas:")
            .Line(60, 115, "1.").Line(75, 115, "Primera regla, que es bastante larga y por eso ocupa casi todo el ancho de la hoja en que")
            .Line(75, 128, "está escrita.").Line(60, 141, "2.").Line(75, 141, "Segunda regla.")
            .Line(60, 160, "•").Line(75, 160, "Una viñeta."));
        var items = page.Blocks.OfType<ParagraphBlock>().Where(p => p.Mark is not null).ToList();
        Assert.Equal([(ListKind.Decimal, 1), (ListKind.Decimal, 2), (ListKind.Bullet, 0)], items.Select(p => (p.Mark!.Kind, p.Mark.Value)));
        Assert.EndsWith("que está escrita.", items[0].Text, StringComparison.Ordinal);
        Assert.Equal("Una viñeta.", items[2].Text);
    }

    /// <summary>Un navegador dibuja la viñeta en vez de escribirla.</summary>
    [Fact]
    public void ADrawnDot_IsABullet_ButAColoredMarkIsNot()
    {
        var sheet = new Sheet().Line(75, 100, "Con viñeta dibujada").Line(75, 115, "Y otra más");
        sheet.Shapes.Add(new ContentShape(ContentShapeKind.Drawing, 64, 95, 67, 98));
        sheet.Shapes.Add(new ContentShape(ContentShapeKind.Drawing, 64, 110, 67, 113));
        Assert.All(Read(sheet).Blocks.OfType<ParagraphBlock>(), p => Assert.Equal(ListKind.Bullet, p.Mark?.Kind));
        for (int i = 0; i < 2; i++) sheet.Shapes[i] = sheet.Shapes[i] with { Rgb = 0xD02020 }; // la leyenda de un gráfico
        Assert.All(Read(sheet).Blocks.OfType<ParagraphBlock>(), p => Assert.Null(p.Mark));
    }

    [Theory]
    [InlineData("1.", ListKind.Decimal, 1)]
    [InlineData("12)", ListKind.Decimal, 12)]
    [InlineData("b)", ListKind.LowerLetter, 2)]
    [InlineData("(C)", ListKind.UpperLetter, 3)]
    [InlineData("iv.", ListKind.LowerRoman, 4)]
    [InlineData("•", ListKind.Bullet, 0)]
    [InlineData("\uF0B7", ListKind.Bullet, 0)]
    public void Marks_AreRecognized(string word, ListKind kind, int value)
    {
        var mark = ListMarks.Parse(word);
        Assert.Equal((kind, value), (mark!.Kind, mark.Value));
    }

    [Theory]
    [InlineData("2031.")]
    [InlineData("001.")]
    [InlineData("etc.")]
    [InlineData("Hola")]
    [InlineData("12")]
    [InlineData("")]
    public void OtherWords_AreNotMarks(string word) => Assert.Null(ListMarks.Parse(word));

    [Fact]
    public void Letters_ThatAreAlsoRomanNumbers_FollowThePrevious()
    {
        Assert.Equal(5, ListMarks.Continue(ListMarks.Parse("iv)")!, ListMarks.Parse("v)")!)!.Value);
        Assert.Equal((ListKind.LowerLetter, 22), ListMarks.Continue(ListMarks.Parse("u)")!, ListMarks.Parse("v)")!) is { } v ? (v.Kind, v.Value) : default);
        Assert.Null(ListMarks.Continue(ListMarks.Parse("1.")!, ListMarks.Parse("2)")!));
    }

    // ---------------------------------------------------------------- Tablas y columnas

    [Fact]
    public void ARuledTable_KeepsItsCells_AndTheMergedOnes()
    {
        var sheet = new Sheet().Line(55, 112, "Grupo").Line(155, 112, "Montos del mes").Line(55, 132, "Uno").Line(155, 132, "10").Line(255, 132, "20");
        foreach (float y in new[] { 100f, 120, 140 }) sheet.Rule(50, y, 350, y);
        sheet.Rule(50, 100, 50, 140).Rule(150, 100, 150, 140).Rule(250, 120, 250, 140).Rule(350, 100, 350, 140);
        var table = Assert.IsType<TableBlock>(Assert.Single(Read(sheet).Blocks));
        Assert.Equal((TableKind.Ruled, 2, 3), (table.Kind, table.Rows, table.Columns));
        Assert.Equal([(0, 0, 1, "Grupo"), (0, 1, 2, "Montos del mes"), (1, 0, 1, "Uno"), (1, 1, 1, "10"), (1, 2, 1, "20")], table.Cells.Select(c => (c.Row, c.Column, c.ColumnSpan, c.Text)));
    }

    [Fact]
    public void AnOpenTable_IsFound_ByItsColumns_AndTheTitleBelowIsNotARow()
    {
        var sheet = new Sheet();
        string[][] rows = [["Fecha", "Detalle", "Monto"], ["01/02/2031", "Compra ficticia", "1.250"], ["02/02/2031", "Abono", "-300"], ["03/02/2031", "Pago", "12"]];
        for (int r = 0; r < rows.Length; r++) sheet.Line(50, 100 + 15 * r, rows[r][0]).Line(150, 100 + 15 * r, rows[r][1]).Line(400 - rows[r][2].Length * 5, 100 + 15 * r, rows[r][2]);
        sheet.Line(50, 163, "Otra sección", bold: true, size: 13);
        var page = Read(sheet);
        var table = Assert.IsType<TableBlock>(page.Blocks[0]);
        Assert.Equal((TableKind.Open, 4, 3), (table.Kind, table.Rows, table.Columns));
        Assert.Equal(rows.SelectMany(r => r), table.Cells.OrderBy(c => c.Row).ThenBy(c => c.Column).Select(c => c.Text));
        Assert.Equal(TextAlign.Right, table.Cells.Last().Align);
        Assert.Equal(["Otra sección"], Texts(page.Blocks));
    }

    /// <summary>Dos columnas de texto se leen una después de la otra, no renglón por renglón, y no son una tabla.</summary>
    [Fact]
    public void TwoColumns_AreReadOneAfterTheOther()
    {
        var sheet = new Sheet();
        for (int i = 0; i < 8; i++) sheet.Line(50, 100 + 13 * i, $"izquierda número {(char)('a' + i)} con su texto corrido").Line(320, 100 + 13 * i, $"derecha número {(char)('a' + i)} con su texto corrido");
        var columns = Assert.IsType<ColumnsBlock>(Assert.Single(Read(sheet).Blocks));
        Assert.Equal(2, columns.Columns.Count);
        string text = DocumentReader.PlainText(DocumentReader.Read([sheet.Page]));
        Assert.True(text.LastIndexOf("izquierda", StringComparison.Ordinal) < text.IndexOf("derecha", StringComparison.Ordinal));
    }

    /// <summary>Una línea justificada con pocas palabras deja espacios enormes: sigue siendo un renglón del párrafo.</summary>
    [Fact]
    public void AStretchedLine_IsNotATable()
    {
        // Las dos primeras terminan en 335; la segunda, con cinco palabras separadas por cuatro veces el tamaño de la letra.
        var sheet = new Sheet().Line(50, 100, "aaaaaaaaaa bbbbbbbbbb cccccccccc dddddddddd eeeeeeeeee ffff").Line(50, 113, "corta medio final otras cinco", space: 4).Line(50, 126, "cierre.");
        Assert.Equal(["aaaaaaaaaa bbbbbbbbbb cccccccccc dddddddddd eeeeeeeeee ffff corta medio final otras cinco cierre."], Texts(Read(sheet).Blocks));
    }

    // ---------------------------------------------------------------- El documento

    private static PageContent[] Report() => [.. Enumerable.Range(1, 4).Select(n =>
    {
        var sheet = new Sheet().Line(50, 30, "Informe ficticio", size: 8).Line(50, 80, $"Capítulo {n}", bold: true, size: 16).Line(290, 780, $"Página {n} de 4", size: 8);
        for (int i = 0; i < 6; i++) sheet.Line(50, 110 + 13 * i, $"línea {(char)('a' + i)} del capítulo {(char)('p' + n)} que se extiende por toda la hoja para parecer texto corrido");
        return sheet.Page;
    })];

    [Fact]
    public void Headers_Numbers_AndTitles_AreFound()
    {
        var document = DocumentReader.Read(Report());
        Assert.Equal((10, 0), ((int)document.BodySize, document.NumberOffset));
        foreach (var page in document.Pages)
        {
            Assert.Equal(["Informe ficticio"], page.Header.Select(p => p.Text));
            Assert.Equal([PageField.Page, PageField.Total], Assert.Single(page.Footer).Runs.Select(r => r.Field).Where(f => f != PageField.None));
            Assert.Equal([$"Capítulo {page.Index + 1}"], page.Blocks.OfType<ParagraphBlock>().Where(p => p.Heading == 1).Select(p => p.Text));
        }
    }

    /// <summary>Los títulos de una tabla que sigue en otra hoja se repiten como un encabezado, pero son su primera fila.</summary>
    [Fact]
    public void ARepeatedTableHeading_StaysInItsTable()
    {
        PageContent Statement(int n)
        {
            var sheet = new Sheet().Line(50, 25, "Banco Imaginario", size: 8);
            string[][] rows = [["Fecha", "Detalle", "Saldo"], [$"0{n}/01/2031", "Compra", $"{n}00"], [$"0{n}/02/2031", "Pago", $"{n}50"], [$"0{n}/03/2031", "Abono", $"{n}70"]];
            for (int r = 0; r < rows.Length; r++) sheet.Line(50, 50 + 15 * r, rows[r][0]).Line(200, 50 + 15 * r, rows[r][1]).Line(350, 50 + 15 * r, rows[r][2]);
            return sheet.Page;
        }
        var document = DocumentReader.Read([Statement(1), Statement(2), Statement(3)]);
        Assert.All(document.Pages, p =>
        {
            Assert.Equal(["Banco Imaginario"], p.Header.Select(h => h.Text));
            Assert.Equal((4, 3), Assert.Single(p.Blocks.OfType<TableBlock>()) is var t ? (t.Rows, t.Columns) : default);
        });
    }

    [Theory]
    [InlineData("ABCDEF+TimesNewRomanPS-BoldMT", "Times New Roman")]
    [InlineData("ArialMT", "Arial")]
    [InlineData("Calibri,Bold", "Calibri")]
    [InlineData("OpenSans-SemiBold", "Open Sans")]
    [InlineData("SegoeUI-Light", "Segoe UI")]
    [InlineData("", "")]
    [InlineData("<script>", "")]
    [InlineData("a\"b&c", "")]
    public void FontNames_AreTheOnesWordKnows(string inside, string family) => Assert.Equal(family, FontNames.Family(inside));

    // ---------------------------------------------------------------- Word

    private sealed class Source(params PageContent[] pages) : IPageSource
    {
        public int PageCount => pages.Length;
        public Task<PageContent> ReadAsync(int page, CancellationToken ct) => Task.FromResult(pages[page]);
        public Task<PartImage> DrawAsync(RenderPartRequest r, CancellationToken ct)
        {
            var pixels = new byte[r.PixelWidth * r.PixelHeight * 4];
            Array.Fill(pixels, (byte)200);
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return Task.FromResult(new PartImage(pixels, r.PixelWidth, r.PixelHeight));
        }
        public byte[]? Jpeg(PartImage image, int quality) => null;
        public bool HasFont(string family) => family != "Fuente Rara";
    }

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static async Task<(XDocument Document, ConversionReport Report, string All, string[] Names)> ToWord(WordMode mode, params PageContent[] pages)
    {
        var result = await WordConversion.ConvertAsync(new Source(pages), mode);
        using var zip = new ZipArchive(new MemoryStream(result.Docx));
        var all = new StringBuilder();
        XDocument? document = null;
        foreach (var entry in zip.Entries.Where(e => !e.FullName.StartsWith("word/media/", StringComparison.Ordinal)))
        {
            using var stream = entry.Open();
            var xml = XDocument.Load(stream);
            if (entry.FullName == "word/document.xml") document = xml;
            all.Append(xml);
        }
        return (document!, result.Report, all.ToString(), [.. zip.Entries.Select(e => e.FullName)]);
    }

    [Theory]
    [InlineData(WordMode.Editable)]
    [InlineData(WordMode.Balanced)]
    [InlineData(WordMode.Layout)]
    public async Task Word_IsWellFormed_AndCarriesNothingElse(WordMode mode)
    {
        var (document, report, all, names) = await ToWord(mode, Report());
        Assert.Equal(4, report.Pages);
        string text = string.Concat(document.Descendants(W + "t").Select(t => t.Value));
        Assert.Contains("Capítulo 3", text, StringComparison.Ordinal);
        Assert.Contains("para parecer texto corrido", text, StringComparison.Ordinal);
        Assert.DoesNotContain(names, n => n.StartsWith("docProps", StringComparison.Ordinal) || n.Contains("vba", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("attachedTemplate", all, StringComparison.Ordinal);
        Assert.Equal(names.Length, names.Distinct().Count());
    }

    [Fact]
    public async Task Word_HasRealHeadings_Lists_Tables_Links_AndPageSizes()
    {
        var first = new Sheet().Line(50, 80, "Título grande", bold: true, size: 18).Line(60, 110, "1.").Line(75, 110, "Uno").Line(60, 125, "2.").Line(75, 125, "Dos").Line(50, 160, "Vea el sitio ahora mismo");
        first.Links.Add(new ContentLink(65, 150, 110, 164, "https://ejemplo.invalid/"));
        string[][] rows = [["Código", "Monto", "Total"], ["001", "5", "10"], ["002", "7", "14"]];
        for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++) first.Line(50 + 120 * c, 200 + 15 * r, rows[r][c]);
        var wide = new Sheet().Line(50, 80, "Hoja apaisada con algo de texto").Page with { Width = 800, Height = 600 };
        var (document, report, all, _) = await ToWord(WordMode.Balanced, first.Page, wide);
        Assert.Equal(["Heading1"], document.Descendants(W + "pStyle").Select(s => (string)s.Attribute(W + "val")!).Where(s => s.StartsWith("Heading", StringComparison.Ordinal)).Distinct());
        Assert.Equal(2, document.Descendants(W + "numPr").Count());
        Assert.Equal((3, 9), (document.Descendants(W + "tr").Count(), document.Descendants(W + "tc").Count()));
        Assert.Equal((1, 1), (report.Tables, report.Links));
        Assert.Contains("https://ejemplo.invalid/", all, StringComparison.Ordinal);
        Assert.Equal([(12000, 16000), (16000, 12000)], document.Descendants(W + "pgSz").Select(s => ((int)s.Attribute(W + "w")!, (int)s.Attribute(W + "h")!)));
    }

    [Fact]
    public async Task Word_TellsWhatToReview()
    {
        var odd = new Sheet().Line(50, 80, "Con letra rara").Page with { Styles = [new ContentStyle("FuenteRara", false, false, 0), Bold] };
        var picture = new PageContent(600, 800, [], [], [new ContentShape(ContentShapeKind.Image, 0, 0, 600, 800)], []);
        var blank = new PageContent(600, 800, [], [], [], []);
        var (_, report, _, _) = await ToWord(WordMode.Balanced, odd, picture, blank);
        Assert.Equal([2], report.PicturePages);
        Assert.Equal([3], report.BlankPages);
        Assert.Equal([("Fuente Rara", "Arial")], report.Fonts.Select(f => (f.Key, f.Value)));
        Assert.True(report.HasLimits);
    }

    /// <summary>Caracteres que no caben en un XML, y texto que parece XML, no dañan el archivo.</summary>
    [Fact]
    public async Task Word_SurvivesStrangeText()
    {
        var sheet = new Sheet().Line(50, 80, "a<b>&\"c\" \u0001\u0008x \uD83D\uDE00 \uD800 ]]>");
        var (document, _, _, _) = await ToWord(WordMode.Balanced, sheet.Page);
        string text = string.Concat(document.Descendants(W + "t").Select(t => t.Value));
        Assert.Contains("a<b>&\"c\"", text, StringComparison.Ordinal);
        Assert.Contains("\uD83D\uDE00", text, StringComparison.Ordinal);
        Assert.DoesNotContain(text, c => c < ' ');
    }

    // ---------------------------------------------------------------- PNG

    [Theory]
    [InlineData(3, 3)]      // paleta
    [InlineData(3000, 2)]   // color
    [InlineData(3000, 6)]   // color y transparencia
    public void Png_IsValid_AndSmall(int colors, int type)
    {
        const int width = 80, height = 50;
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            BitConverter.TryWriteBytes(pixels.AsSpan(i * 4), i % colors * 97 % 0x1000000);
            pixels[i * 4 + 3] = type == 6 ? (byte)(i % 256) : (byte)255;
        }
        byte[] png = PngWriter.Encode(pixels, width, height, 150);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], png[..8]);
        Assert.Equal((byte)type, png[25]);
        var data = new MemoryStream();
        for (int at = 8; at < png.Length;)
        {
            int size = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            if (Encoding.ASCII.GetString(png, at + 4, 4) == "IDAT") data.Write(png, at + 8, size);
            uint crc = 0xFFFFFFFF;
            foreach (byte b in png.AsSpan(at + 4, size + 4))
            {
                crc ^= b;
                for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
            Assert.Equal(~crc, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at + 8 + size)));
            at += 12 + size;
        }
        data.Position = 0;
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(data, CompressionMode.Decompress)) z.CopyTo(raw);
        Assert.Equal(height * (1 + width * type switch { 3 => 1, 2 => 3, _ => 4 }), raw.Length);
        Assert.Throws<ArgumentException>(() => PngWriter.Encode(pixels.AsSpan(4), width, height));
    }
}
