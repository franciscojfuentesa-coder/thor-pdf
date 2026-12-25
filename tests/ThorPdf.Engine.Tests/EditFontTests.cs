using System.Text;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;
using static ThorPdf.Engine.Tests.MiniPdf;

namespace ThorPdf.Engine.Tests;

/// <summary>Al editar texto se conserva la fuente; si le faltan letras se sabe cuáles antes de tocar nada, y se puede reemplazar solo en ellas.</summary>
public class EditFontTests
{
    private const string Original = "Informe anual de ventas de la empresa";

    private static byte[] Font(string file) => File.ReadAllBytes(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), file));

    private static byte[] Page(string content) => Build(
    [
        Obj("<< /Type /Catalog /Pages 2 0 R >>"),
        Obj("<< /Type /Pages /Count 1 /Kids [3 0 R] >>"),
        Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>"),
        Stream("", content),
        Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
    ]);

    /// <summary>Un documento con su texto en Times New Roman incrustada, ya guardado.</summary>
    private static void OpenEmbedded(PdfEngine e)
    {
        e.Open(new OpenDocumentRequest(Page(""), null));
        e.AddText(new AddTextRequest(0, 0.1f, 0.1f, 0.8f, Original, 14, 0, -1, "Times New Roman", Font("times.ttf")));
        byte[] pdf = e.SaveWithChanges();
        e.Open(new OpenDocumentRequest(pdf, null));
    }

    private static byte[] Picture(PdfEngine e) =>
        e.RenderToPayload(new RenderPageRequest(0, 1200, 1600, 0, ReadingMode.Original, CommentView.AsInFile)).AsSpan(MessageCodec.PageBitmapHeaderSize, 1200 * 1600 * 4).ToArray();

    [Fact]
    public void MissingLettersAreKnownBeforeChangingAnything()
    {
        using var e = new PdfEngine();
        OpenEmbedded(e);
        byte[] before = Picture(e);
        Assert.Equal(new CheckLettersResult("", true), e.CheckLetters(new CheckLettersRequest(0, 0, "ventas anuales\nde la empresa")));
        Assert.Equal(new CheckLettersResult("ñó9€", true), e.CheckLetters(new CheckLettersRequest(0, 0, "ñandú ventas ñó 99 €".Replace("ú", "", StringComparison.Ordinal))));
        Assert.Equal("Ω\U0001F600", e.CheckLetters(new CheckLettersRequest(0, 0, "Ω\U0001F600Ω")).Missing);
        Assert.True(before.AsSpan().SequenceEqual(Picture(e)));
        Assert.False(e.CanUndoTextEdit);

        // Sin incrustar: el ASCII siempre está; una tilde que no se había usado, puede que no.
        e.Open(new OpenDocumentRequest(Page("BT /F1 12 Tf 60 700 Td (Hola mundo) Tj ET"), null));
        Assert.Equal(new CheckLettersResult("ñ", false), e.CheckLetters(new CheckLettersRequest(0, 0, "Zapato 123 ñ")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSubstitute_IsUsedForEverythingOrOnlyForWhatIsMissing_AndSavingLooksTheSame(bool onlyMissing)
    {
        const string New = "Informe añual de ventas: 1.250 € de la empresa";
        using var e = new PdfEngine();
        OpenEmbedded(e);
        var block = e.GetTextBlocks(0).Single();
        var result = e.ReplaceTextBlock(new ReplaceTextRequest(0, 0, block.Text, New, "Arial", Font("arial.ttf")) { OnlyMissing = onlyMissing });
        Assert.Equal("Arial", result.SubstituteFont);
        var after = e.GetTextBlocks(0).Single();
        Assert.Equal(New, after.Text);
        Assert.Equal(onlyMissing, after.FontName == block.FontName);
        Assert.Equal(onlyMissing, after.MixedStyles);
        Assert.Equal(block.FontSize, after.FontSize);
        Assert.Equal(block.X, after.X, 0.0006f);
        byte[] pending = Picture(e);
        e.Open(new OpenDocumentRequest(e.SaveWithChanges(), null));
        Assert.True(pending.AsSpan().SequenceEqual(Picture(e)), "Lo guardado se ve distinto de lo que se veía al editar.");
        Assert.Equal(New, e.GetTextBlocks(0).Single().Text);
    }

    [Fact]
    public void WithTheSameLetters_FontSizeAndWidthOfTheLettersStay()
    {
        // Letra estrechada al 80 %, como la deja un programa que tuvo que hacerla caber.
        using var e = new PdfEngine();
        e.Open(new OpenDocumentRequest(Page("BT /F1 12 Tf 80 Tz 60 700 Td (Total de la cuenta corriente del mes) Tj ET"), null));
        var before = e.GetTextBlocks(0).Single();
        byte[] old = Picture(e);
        for (int i = 0; i < 10; i++) e.ReplaceTextBlock(new ReplaceTextRequest(0, 0, before.Text, before.Text + " "));
        var after = e.GetTextBlocks(0).Single();
        Assert.Equal((before.FontName, before.Lines), (after.FontName, after.Lines));
        Assert.Equal(before.X, after.X, 0.00002f);
        Assert.Equal(before.FontSize, after.FontSize, 0.01f);
        Assert.Equal(before.W, after.W, 0.001f);
        int different = 0;
        byte[] now = Picture(e);
        for (int i = 0; i < old.Length; i += 4) if (Math.Abs(old[i] - now[i]) > 60) different++;
        Assert.True(different < 20, $"{different} píxeles distintos.");
    }

    [Fact]
    public void ALetterThatNoFontHas_IsRefusedByName_AndNothingChanges()
    {
        using var e = new PdfEngine();
        OpenEmbedded(e);
        byte[] before = Picture(e);
        var error = Assert.Throws<EngineException>(() => e.ReplaceTextBlock(new ReplaceTextRequest(0, 0, Original, "Informe \uE123 anual", "Arial", Font("arial.ttf")) { OnlyMissing = true }));
        Assert.Contains("\uE123", error.Message, StringComparison.Ordinal);
        Assert.Equal(Original, e.GetTextBlocks(0).Single().Text);
        Assert.True(before.AsSpan().SequenceEqual(Picture(e)));
    }
}
