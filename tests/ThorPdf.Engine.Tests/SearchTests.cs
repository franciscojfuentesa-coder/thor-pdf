using System.Text;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>Buscar en una página de verdad: con y sin tildes, con el texto que rodea cada resultado y el resaltado en su lugar.</summary>
public class SearchTests
{
    private static readonly string[] Lines =
    [
        "La página once explica cómo leer.",
        "Esta pagina va sin tilde, y PÁGINA con mayúsculas.",
        "Un año tiene doce meses; ano es otra palabra.",
        "Pingüino, corazón, ¿qué?, São Tomé.",
    ];

    /// <summary>Un renglón cada 60 puntos desde y = 760, en Helvetica 20 con codificación de Windows.</summary>
    private static byte[] Document()
    {
        var content = new StringBuilder();
        for (int i = 0; i < Lines.Length; i++) content.Append($"BT /F1 20 Tf 50 {760 - i * 60} Td ({Lines[i]}) Tj ET\n");
        return MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>"),
            MiniPdf.Stream("", content.ToString()),
            MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
        ]);
    }

    private static PdfEngine Open(byte[] pdf)
    {
        var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, null));
        return engine;
    }

    /// <summary>Renglón (desde 0) en que cae cada coincidencia.</summary>
    private static int[] LinesOf(SearchHits hits) => [.. hits.Rects.GroupBy(r => r.Match).Select(g => (int)Math.Round((g.First().Y * 842 - (842 - 760 - 15)) / 60))];

    [Fact]
    public void WithoutAccents_FindsEveryForm_InItsPlace()
    {
        using var engine = Open(Document());
        var hits = engine.Search(new SearchPageRequest(0, "pagina", false, false, IgnoreAccents: true, Excerpts: 10));
        Assert.Equal(3, hits.MatchCount);
        Assert.Equal([0, 1, 1], LinesOf(hits));
        Assert.Equal(["página", "pagina", "PÁGINA"], hits.Excerpts.Select(e => e.Text.Substring(e.Start, e.Length)));
        Assert.Equal(3, hits.Rects.Select(r => (r.X, r.Y)).Distinct().Count()); // sin repetir

        Assert.Equal(3, engine.Search(new SearchPageRequest(0, "PÁGINA", false, false, IgnoreAccents: true)).MatchCount);
        Assert.Equal(1, engine.Search(new SearchPageRequest(0, "pagina", false, false)).MatchCount); // como siempre
        Assert.Equal(2, engine.Search(new SearchPageRequest(0, "página", false, false)).MatchCount);
        Assert.Equal(1, engine.Search(new SearchPageRequest(0, "PÁGINA", true, false)).MatchCount);
        Assert.Empty(engine.Search(new SearchPageRequest(0, "PÁGINA", true, false)).Excerpts);

        Assert.Equal(["ano"], Texts(engine, "ano"));
        Assert.Equal(["año"], Texts(engine, "año"));
        Assert.Equal(["São Tomé"], Texts(engine, "sao tome"));
        Assert.Equal(["Pingüino"], Texts(engine, "pinguino"));
        Assert.Equal(["¿qué?"], Texts(engine, "¿que?"));
        Assert.Equal(["leer.\u0020Esta"], Texts(engine, "leer. esta")); // sigue en el renglón siguiente
    }

    private static string[] Texts(PdfEngine engine, string query) =>
        [.. engine.Search(new SearchPageRequest(0, query, false, false, IgnoreAccents: true, Excerpts: 10)).Excerpts.Select(e => e.Text.Substring(e.Start, e.Length))];

    /// <summary>
    /// Sin tildes se encuentra todo lo que encuentra PDFium con ellas, y con el mismo recuadro: el camino nuevo no pierde resultados.
    /// </summary>
    [Fact]
    public void WithoutAccents_ContainsTheExactResults()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Lectores"), "*.pdf").Select(File.ReadAllBytes).Append(Document()).Append(MiniPdf.SecretDocument());
        int compared = 0;
        foreach (byte[] pdf in files)
        {
            using var engine = new PdfEngine();
            DocumentInfo info;
            try { info = engine.Open(new OpenDocumentRequest(pdf, null)); }
            catch (EngineException) { continue; }
            for (int page = 0; page < info.PageCount; page++)
            {
                foreach (string query in new[] { "e", "página", "a", "texto", "de", "o e", "no" })
                {
                    var exact = engine.Search(new SearchPageRequest(page, query, false, false));
                    var plain = engine.Search(new SearchPageRequest(page, query, false, false, IgnoreAccents: true));
                    Assert.True(plain.MatchCount >= exact.MatchCount, $"«{query}»: {plain.MatchCount} sin tildes y {exact.MatchCount} exactas.");
                    var boxes = plain.Rects.Select(r => (r.X, r.Y, r.Width, r.Height)).ToHashSet();
                    Assert.All(exact.Rects, r => Assert.Contains((r.X, r.Y, r.Width, r.Height), boxes));
                    compared += exact.MatchCount;
                }
            }
        }
        Assert.True(compared > 20);
    }

    [Fact]
    public void Excerpts_AreOnlyTheOnesRequested()
    {
        using var engine = Open(Document());
        var hits = engine.Search(new SearchPageRequest(0, "e", false, false, IgnoreAccents: true, Excerpts: 2));
        Assert.True(hits.MatchCount > 5);
        Assert.Equal(2, hits.Excerpts.Length);
        Assert.Equal(hits.MatchCount, hits.Rects.Select(r => r.Match).Distinct().Count());
        Assert.Equal(0, engine.Search(new SearchPageRequest(0, "inexistente", false, false, IgnoreAccents: true, Excerpts: 5)).MatchCount);
    }
}
