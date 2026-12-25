using System.Text;
using ThorPdf.Core.Conversion;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>
/// Las palabras que recibe la conversión a Word y Excel. Un PDF puede declarar la letra de tamaño 1 y agrandarla con una escala (así salen los
/// de PowerPoint): cada letra terminaba separada de la siguiente («O bj e t i vo s»).
/// </summary>
public class ConversionLayoutTests
{
    private static readonly string[] Titles = ["Objetivos", "Agenda", "Introducción", "Tipos de Proyectos"];

    private static PageLayout Read(string content, int rotate = 0)
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Rotate {rotate} /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>"),
            MiniPdf.Stream("", content),
            MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
        ]), null));
        return engine.GetPageLayout(new ExtractTextRequest(0));
    }

    /// <summary>Las formas en que un PDF puede pedir la misma letra de 40 puntos.</summary>
    public static TheoryData<string, string> SameSize => new()
    {
        { "BT /F1 40 Tf 50 {0} Td ({1}) Tj ET\n", "directo" },
        { "BT /F1 1 Tf 40 0 0 40 50 {0} Tm ({1}) Tj ET\n", "tamaño 1 y escala del texto" },
        { "q .1 0 0 .1 0 0 cm BT /F1 400 Tf 500 {0}0 Td ({1}) Tj ET Q\n", "tamaño grande y página reducida" },
        { "q 40 0 0 40 50 {0} cm BT /F1 1 Tf ({1}) Tj ET Q\n", "tamaño 1 y escala de la página" },
    };

    [Theory]
    [MemberData(nameof(SameSize))]
    public void Words_AreNotSplit_HoweverTheSizeIsWritten(string how, string name)
    {
        var content = new StringBuilder();
        for (int i = 0; i < Titles.Length; i++) content.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, how, 700 - i * 150, Titles[i]);
        var page = Read(content.ToString());
        Assert.True(page.Words.Select(w => w.Text).SequenceEqual(["Objetivos", "Agenda", "Introducción", "Tipos", "de", "Proyectos"]), $"{name}: {string.Join('|', page.Words.Select(w => w.Text))}");
        Assert.All(page.Words, w => Assert.InRange(w.FontSize, 39.5f, 40.5f)); // también sale con su tamaño, no con letra de 6 puntos
        Assert.Equal(Titles, TextLayout.Blocks(page).Select(b => b.Paragraph?.Text));
        Assert.Equal(Titles, TextLayout.Grid(page).Where(r => r.Any(c => c is not null)).Select(r => Assert.Single(r)));
    }

    /// <summary>Lo que ya se separaba bien lo sigue haciendo: palabras, y columnas a distinta distancia.</summary>
    [Theory]
    [InlineData("BT /F1 {0} Tf {1} 0 0 {1} {2} {3} Tm ({4}) Tj ET\n", 1, 12)]
    [InlineData("BT /F1 {0} Tf {1} 0 0 {1} {2} {3} Tm ({4}) Tj ET\n", 12, 1)]
    public void Columns_StayApart(string how, int size, int scale)
    {
        string[][] rows = [["Ciudad", "Enero", "Total"], ["Viña del Mar", "125", "1.250"], ["Arica", "80", "830"]];
        var content = new StringBuilder();
        for (int r = 0; r < rows.Length; r++)
        {
            for (int c = 0; c < 3; c++) content.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, how, size, scale, 60 + c * 130, 700 - r * 20, rows[r][c]);
        }
        Assert.Equal(rows, TextLayout.Grid(Read(content.ToString())));
    }

    [Fact]
    public void SpacedLetters_AreOneWord_AndRotatedPagesToo()
    {
        Assert.Equal(["Agenda", "uno"], Read("BT /F1 20 Tf 8 Tc 50 700 Td (Agenda uno) Tj ET").Words.Select(w => w.Text));
        // Texto escrito de lado en una página girada: se ve derecho.
        Assert.Equal(["Objetivos", "y", "Agenda"], Read("BT /F1 1 Tf 0 40 -40 0 200 100 Tm (Objetivos y Agenda) Tj ET", rotate: 90).Words.Select(w => w.Text));
    }
}
