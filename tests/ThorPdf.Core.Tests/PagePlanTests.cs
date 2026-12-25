using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pages;
using Xunit;

namespace ThorPdf.Core.Tests;

public sealed class PagePlanTests
{
    // ---------------------------------------------------------------- Pares e impares

    [Theory]
    [InlineData("todas", 1, PageParity.Odd, new[] { 0 })]
    [InlineData("todas", 2, PageParity.Odd, new[] { 0 })]
    [InlineData("todas", 2, PageParity.Even, new[] { 1 })]
    [InlineData("todas", 11, PageParity.Odd, new[] { 0, 2, 4, 6, 8, 10 })]
    [InlineData("todas", 11, PageParity.Even, new[] { 1, 3, 5, 7, 9 })]
    [InlineData("3-8", 11, PageParity.Odd, new[] { 2, 4, 6 })]
    [InlineData("3-8", 11, PageParity.Even, new[] { 3, 5, 7 })]
    [InlineData("9-5, 2", 11, PageParity.Odd, new[] { 8, 6, 4 })]     // en el orden escrito
    [InlineData("2, 9-5", 11, PageParity.Even, new[] { 1, 7, 5 })]
    [InlineData("1-3", 11, PageParity.All, new[] { 0, 1, 2 })]
    public void Parity_KeepsTheOrderWritten(string text, int pages, PageParity parity, int[] expected)
    {
        Assert.True(PageRanges.TryParse(text, pages, parity, out var indices, out string error), error);
        Assert.Equal(expected, indices);
    }

    [Theory]
    [InlineData("todas", 1, PageParity.Even)]
    [InlineData("4", 11, PageParity.Odd)]
    [InlineData("x", 11, PageParity.Odd)]
    public void Parity_WithNothingLeft_Explains(string text, int pages, PageParity parity)
    {
        Assert.False(PageRanges.TryParse(text, pages, parity, out var indices, out string error));
        Assert.NotEmpty(error);
        Assert.Empty(indices);
    }

    // ---------------------------------------------------------------- Dividir

    private static OutlineItem O(int level, string title, int page) => new(level, title, page);

    [Fact]
    public void ByOutline_FollowsTheChosenLevel()
    {
        OutlineItem[] outline = [O(0, "Uno", 2), O(1, "Uno A", 3), O(1, "Uno B", 5), O(0, "Dos", 6), O(2, "Muy adentro", 7)];
        Assert.Equal([0, 1, 2], SplitPlan.Levels(outline, 10));
        Assert.Equal([new(0, 2, "Inicio"), new(2, 4, "Uno"), new(6, 4, "Dos")], SplitPlan.ByOutline(outline, 0, 10, "Inicio"));
        Assert.Equal([new(0, 2, "Inicio"), new(2, 1, "Uno"), new(3, 2, "Uno A"), new(5, 1, "Uno B"), new(6, 4, "Dos")], SplitPlan.ByOutline(outline, 1, 10, "Inicio"));
    }

    [Fact]
    public void ByOutline_RepeatedMissingAndUnorderedBookmarks_LoseNoPages()
    {
        // Dos a la misma página, uno sin destino, uno fuera del documento y uno que vuelve atrás.
        OutlineItem[] outline = [O(0, "Portada", 0), O(0, "Final", 8), O(0, "Repetido", 8), O(0, "Vacío", -1), O(0, "Fuera", 99), O(0, "Medio", 4)];
        var parts = SplitPlan.ByOutline(outline, 0, 10, "Inicio");
        Assert.Equal([new(0, 4, "Portada"), new(4, 4, "Medio"), new(8, 2, "Final")], parts);
        Assert.Equal(Enumerable.Range(0, 10), parts.SelectMany(p => Enumerable.Range(p.From, p.Count)));
        Assert.Empty(SplitPlan.ByOutline([O(0, "Vacío", -1)], 0, 10, "Inicio"));
        Assert.Empty(SplitPlan.Levels([O(0, "Vacío", -1)], 10));
    }

    [Theory]
    [InlineData(10, 3, new[] { 3, 3, 3, 1 })]
    [InlineData(4, 4, new[] { 4 })]
    [InlineData(2, 9, new[] { 2 })]
    public void Every_CoversAllPages(int pages, int each, int[] counts) => Assert.Equal(counts, SplitPlan.Every(pages, each).Select(p => p.Count));

    /// <summary>Un documento de mentira: cada página pesa lo suyo y todo archivo tiene además una parte fija.</summary>
    private static async Task<(List<BuiltPart> Parts, int Builds)> BySize(int[] weights, long max)
    {
        var parts = new List<BuiltPart>();
        int builds = 0;
        await SplitPlan.BySizeAsync(weights.Length, weights.Sum(w => (long)w), max,
            p => { builds++; return Task.FromResult(new byte[500 + weights.Skip(p.From).Take(p.Count).Sum()]); },
            p => { parts.Add(p); return Task.CompletedTask; });
        Assert.Equal(Enumerable.Range(0, weights.Length), parts.SelectMany(p => Enumerable.Range(p.Part.From, p.Part.Count)));
        Assert.All(parts, p => Assert.True(p.TooBig ? p.Part.Count == 1 && p.Pdf.Length > max : p.Pdf.Length <= max, $"{p}: {p.Pdf.Length}"));
        return (parts, builds);
    }

    [Fact]
    public async Task BySize_EvenPages_NeedFewAttempts()
    {
        var (parts, builds) = await BySize([.. Enumerable.Repeat(10_000, 200)], 500_000);
        Assert.Equal(5, parts.Count); // 49 páginas por parte es lo más que cabe
        Assert.InRange(builds, 5, 15);
    }

    [Fact]
    public async Task BySize_VeryDifferentPages_NeverPassTheLimit()
    {
        var random = new Random(3);
        for (int round = 0; round < 20; round++)
        {
            int[] weights = [.. Enumerable.Range(0, 300).Select(_ => random.Next(10) == 0 ? random.Next(200_000) : random.Next(3_000))];
            var (parts, builds) = await BySize(weights, 250_000);
            Assert.DoesNotContain(parts, p => p.TooBig);
            Assert.InRange(builds, parts.Count, parts.Count * 9);
        }
    }

    [Fact]
    public async Task BySize_APageThatDoesNotFit_GoesAlone_AndIsMarked()
    {
        var (parts, _) = await BySize([1000, 1000, 900_000, 1000], 10_000);
        Assert.Equal([false, true, false], parts.Select(p => p.TooBig));
        Assert.Equal([2, 1, 1], parts.Select(p => p.Part.Count));
        var (one, builds) = await BySize([1000], 1_000_000);
        Assert.Equal((1, 1), (one.Count, builds));
    }

    // ---------------------------------------------------------------- Intercalar

    [Theory]
    [InlineData(3, 3, false, "A1 B1 A2 B2 A3 B3")]
    [InlineData(3, 3, true, "A1 B3 A2 B2 A3 B1")]
    [InlineData(4, 2, false, "A1 B1 A2 B2 A3 A4")]
    [InlineData(1, 3, true, "A1 B3 B2 B1")]
    public void Interleave_KeepsWhatIsLeftOver(int first, int second, bool reversed, string expected) =>
        Assert.Equal(expected, string.Join(' ', Interleave.Plan(first, 4, second, reversed).Select(p => $"{(p.Source == 0 ? "A" : "B")}{p.PageIndex + 1}")));

    // ---------------------------------------------------------------- Tamaño y recorte

    [Fact]
    public void PaperSizes_AreExact()
    {
        var sizes = PaperSize.All.ToDictionary(p => p.Name, p => (p.WidthPt, p.HeightPt));
        Assert.Equal((612, 792), (Math.Round(sizes["Carta"].WidthPt), Math.Round(sizes["Carta"].HeightPt)));
        Assert.Equal((612, 936), (Math.Round(sizes["Oficio"].WidthPt), Math.Round(sizes["Oficio"].HeightPt))); // 8,5 × 13 pulgadas
        Assert.Equal((612, 1008), (Math.Round(sizes["Legal"].WidthPt), Math.Round(sizes["Legal"].HeightPt)));
        Assert.Equal((595, 842), (Math.Round(sizes["A4"].WidthPt), Math.Round(sizes["A4"].HeightPt)));
    }

    [Fact]
    public void Shape_BeforeTurning_IsUndoneByTurning()
    {
        var shape = new PageShape(0.1f, 0.2f, 0.3f, 0.4f, 600, 900, true);
        Assert.Equal(shape, shape.BeforeTurning(1).BeforeTurning(3));
        Assert.Equal(shape, shape.BeforeTurning(2).BeforeTurning(-2));
        Assert.Equal(shape, shape.BeforeTurning(1).BeforeTurning(1).BeforeTurning(1).BeforeTurning(1));
        // Girada una vez a la derecha, lo que se ve arriba es su lado izquierdo.
        Assert.Equal(new PageShape(0.5f, 0, 0, 0), new PageShape(0, 0.5f, 0, 0).BeforeTurning(1));
        Assert.Equal((900f, 600f), (shape.BeforeTurning(1).WidthPt, shape.BeforeTurning(1).HeightPt));
    }

    [Fact]
    public void Shape_PlacesTheOldPageInTheNewOne()
    {
        Assert.Equal((0, 0, 200, 300), new PageShape(0, 0, 0, 0).PlaceOf(200, 300));
        Assert.Equal((100, 50, 200, 300), new PageShape(0, 0, 0, 0, 400, 400).PlaceOf(200, 300));
        Assert.Equal((100, 0, 400, 600), new PageShape(0, 0, 0, 0, 600, 600, true).PlaceOf(200, 300));
        Assert.Equal((-100, 0, 200, 300), new PageShape(0.5f, 0, 0, 0).PlaceOf(200, 300));
    }

    [Fact]
    public void BuildDocument_CarriesShapesAndBlankPages()
    {
        var request = new BuildDocumentRequest([PagePick.Blank(612, 936), new(0, 4, 1, new PageShape(0.1f, 0, 0.2f, 0, 595, 842, true)), new(2, 0, 0)]);
        Assert.Equal(request.Pages, MessageCodec.DecodeBuildDocument(MessageCodec.Encode(request)).Pages);
        Assert.False(MessageCodec.DecodeBuildDocument(MessageCodec.Encode(request)).KeepSources);
        Assert.True(MessageCodec.DecodeBuildDocument(MessageCodec.Encode(request with { KeepSources = true })).KeepSources);
    }

    public static TheoryData<PagePick> Hostile =>
    [
        new PagePick(-1, 0, 0),                                              // en blanco y sin tamaño
        new PagePick(-1, 0, 0, new PageShape(0.1f, 0, 0, 0, 600, 600)),      // en blanco y recortada
        new PagePick(-1, 3, 0, PageShape.Blank(600, 600)),
        new PagePick(-2, 0, 0, PageShape.Blank(600, 600)),
        new PagePick(0, 0, 0, new PageShape(0.6f, 0, 0.6f, 0)),              // no queda nada
        new PagePick(0, 0, 0, new PageShape(-0.1f, 0, 0, 0)),
        new PagePick(0, 0, 0, new PageShape(float.NaN, 0, 0, 0)),
        new PagePick(0, 0, 0, new PageShape(0, 0, 0, 0, 600, 0)),
        new PagePick(0, 0, 0, new PageShape(0, 0, 0, 0, 1e9f, 600)),
        new PagePick(0, 0, 0, new PageShape(0, 0, 0, 0, float.NaN, float.NaN)),
    ];

    [Theory]
    [MemberData(nameof(Hostile))]
    public void BuildDocument_RejectsImpossibleShapes(PagePick pick)
    {
        byte[] payload = MessageCodec.Encode(new BuildDocumentRequest([pick]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeBuildDocument(payload));
    }

    [Fact]
    public void BuildDocument_RejectsATruncatedList()
    {
        byte[] payload = MessageCodec.Encode(new BuildDocumentRequest([new(0, 0, 0, new PageShape(0.1f, 0, 0, 0)), new(0, 1, 0)]));
        for (int length = 0; length < payload.Length; length++) Assert.Throws<ProtocolException>(() => MessageCodec.DecodeBuildDocument(payload[..length]));
    }
}
