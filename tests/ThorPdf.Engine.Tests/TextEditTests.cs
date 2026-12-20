using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>Editar texto: párrafos deducidos de la página, reemplazo con el texto repartido en el mismo ancho y deshacer.</summary>
public class TextEditTests
{
    private const string Line1 = "La temporada cerro con una cosecha mayor que la del ano anterior, gracias al nuevo";
    private const string Line2 = "sistema de riego instalado en los invernaderos del sector norte.";

    private static byte[] Paragraphs() => MiniPdf.Build(
    [
        MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
        MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
        MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>"),
        MiniPdf.Stream("", string.Join('\n',
            "BT /F1 18 Tf 72 760 Td (Resumen de la temporada) Tj ET",
            $"BT /F1 11 Tf 72 730 Td ({Line1}) Tj ET",
            $"BT /F1 11 Tf 72 716.5 Td ({Line2}) Tj ET",
            "BT /F1 11 Tf 72 640 Td (Las ventas crecieron de forma sostenida.) Tj ET")),
        MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
    ]);

    [Fact]
    public void GetTextBlocks_FindsTitleAndParagraphs()
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(Paragraphs(), null));
        var blocks = engine.GetTextBlocks(0);
        Assert.Equal(3, blocks.Length);
        Assert.Equal("Resumen de la temporada", blocks[0].Text);
        Assert.Equal($"{Line1} {Line2}", blocks[1].Text);
        Assert.Equal(2, blocks[1].Lines);
        Assert.Equal(11, blocks[1].FontSize, 0.1);
        Assert.Equal("Helvetica", blocks[1].FontName);
    }

    [Fact]
    public void ReplaceTextBlock_ReflowsInTheSameWidth_IsSaved_AndCanBeUndone()
    {
        string longer = $"{Line1} {Line2[..^1]} y del sector sur, que ademas permitio ahorrar cerca de un 30 % de agua durante el verano.";
        byte[] saved;
        using (var engine = new PdfEngine())
        {
            engine.Open(new OpenDocumentRequest(Paragraphs(), null));
            var block = engine.GetTextBlocks(0)[1];
            var result = engine.ReplaceTextBlock(new ReplaceTextRequest(0, 1, block.Text, longer));
            Assert.Equal("", result.SubstituteFont); // las letras están en la fuente
            Assert.Equal(2, result.OriginalLines);
            Assert.True(result.NewLines >= 3);

            var after = engine.GetTextBlocks(0);
            Assert.Equal(longer, after[1].Text);
            Assert.Equal("Resumen de la temporada", after[0].Text);
            Assert.True(after[1].W <= block.W * 1.05f); // no se sale del ancho original
            saved = engine.SaveWithChanges();

            Assert.True(engine.CanUndoTextEdit);
            engine.UndoTextEdit();
            Assert.Equal(block.Text, engine.GetTextBlocks(0)[1].Text);
            Assert.False(engine.CanUndoTextEdit);
        }

        using var reopened = new PdfEngine();
        reopened.Open(new OpenDocumentRequest(saved, null));
        Assert.Equal(longer, reopened.GetTextBlocks(0)[1].Text);
    }

    [Fact]
    public void ReplaceTextBlock_UsesAStandardFont_WhenLettersAreMissing()
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(Paragraphs(), null));
        var block = engine.GetTextBlocks(0)[2];
        const string spanish = "Año de cosecha en Ñuñoa: según el informe, subió un 12 % (8.500 €) «récord».";
        var result = engine.ReplaceTextBlock(new ReplaceTextRequest(0, 2, block.Text, spanish));
        Assert.Equal("Helvetica", result.SubstituteFont);
        Assert.Equal(spanish, engine.GetTextBlocks(0)[2].Text);
    }

    [Fact]
    public void ReplaceTextBlock_RejectsAStaleBlock()
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(Paragraphs(), null));
        Assert.Throws<EngineException>(() => engine.ReplaceTextBlock(new ReplaceTextRequest(0, 1, "otro texto", "nuevo")));
    }

    [Fact]
    public void Wrap_SplitsByWidth_KeepsUserLineBreaks_AndCutsLongWords()
    {
        static double M(string s) => s.Length * 5.0;
        var lines = TextBlockBuilder.Wrap("uno dos tres cuatro\ncinco", 50, 0, M);
        Assert.Equal(["uno dos", "tres", "cuatro", "cinco"], lines);
        var cut = TextBlockBuilder.Wrap("abcdefghijklmn", 30, 0, M);
        Assert.All(cut, l => Assert.True(M(l) <= 30));
        Assert.Equal("abcdefghijklmn", string.Concat(cut));
    }

    [Fact]
    public void StandardFontFor_KeepsFamilyAndStyle()
    {
        Assert.Equal("Times-Bold", PdfEngine.StandardFontFor("TimesNewRomanPS-BoldMT", bold: true, italic: false));
        Assert.Equal("Helvetica-Oblique", PdfEngine.StandardFontFor("Calibri-Italic", bold: false, italic: true));
        Assert.Equal("Courier", PdfEngine.StandardFontFor("Consolas", bold: false, italic: false));
    }
}
