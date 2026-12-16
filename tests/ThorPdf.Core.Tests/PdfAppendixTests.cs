using System.Text;
using ThorPdf.Core.Pdf;
using Xunit;

namespace ThorPdf.Core.Tests;

public class PdfAppendixTests
{
    // Salida real de PDFium (FPDF_SaveAsCopy) para un documento de 3 páginas.
    internal const string PdfiumOutput = @"%PDF-1.7
%¡³Å×
1 0 obj
<</Pages 2 0 R /Type/Catalog>>
endobj
2 0 obj
<</Count 3/Kids[ 4 0 R  5 0 R  6 0 R ]/Type/Pages>>
endobj
3 0 obj
<</CreationDate(D:20261208215026+00'00')/Creator(PDFium)/Producer(PDFium)>>
endobj
4 0 obj
<</MediaBox[ 0 0 595 842]/Parent 2 0 R /Resources<<>>/Rotate 0/Type/Page>>
endobj
5 0 obj
<</MediaBox[ 0 0 595 842]/Parent 2 0 R /Resources<<>>/Rotate 0/Type/Page>>
endobj
6 0 obj
<</MediaBox[ 0 0 595 842]/Parent 2 0 R /Resources<<>>/Rotate 0/Type/Page>>
endobj
xref
0 7
0000000000 65535 f
0000000017 00000 n
0000000066 00000 n
0000000136 00000 n
0000000230 00000 n
0000000323 00000 n
0000000416 00000 n
trailer
<<
/Root 1 0 R
/Info 3 0 R
/Size 7/ID[<3B2640ADB94CCB35CF7D1C81F919C0B2><3B2640ADB94CCB35CF7D1C81F919C0B2>]>>
startxref
509
%%EOF
";

    private static byte[] Sample => Encoding.Latin1.GetBytes(PdfiumOutput);

    [Fact]
    public void Append_AddsOutlineInfoAndIncrementalTrailer()
    {
        var outline = new List<OutlineNode>
        {
            new("Uno", 0, 0), new("Uno.a", 1, 2), new("Borrada", 1, -1), new("Dos", 0, 1),
        };
        var info = new List<KeyValuePair<string, string>> { new("Title", "Título"), new("CreationDate", "D:20200101120000Z") };
        string text = Encoding.Latin1.GetString(PdfAppendix.Append(Sample, outline, info));

        Assert.StartsWith(PdfiumOutput, text, StringComparison.Ordinal);
        Assert.Contains("/Type/Outlines", text, StringComparison.Ordinal);
        Assert.Contains("/Outlines 7 0 R", text, StringComparison.Ordinal);
        Assert.Contains("/Prev 509", text, StringComparison.Ordinal);
        Assert.Contains("/Dest[6 0 R/XYZ null null null]", text, StringComparison.Ordinal); // Uno.a → 3.ª página (objeto 6)
        Assert.Contains("(D:20200101120000Z)", text, StringComparison.Ordinal);
        Assert.Contains("/Title <FEFF", text, StringComparison.Ordinal);
        Assert.Equal(3, text.Split("/Title <FEFF").Length - 1 - 1); // Uno, Uno.a, Dos (+ el título del documento)
        Assert.EndsWith("%%EOF\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Append_PrunesEntriesWhosePagesWereRemoved()
    {
        var outline = new List<OutlineNode> { new("Fuera", 0, -1), new("Hija", 1, -1) };
        string text = Encoding.Latin1.GetString(PdfAppendix.Append(Sample, outline, []));
        Assert.Equal(PdfiumOutput, text); // nada que añadir: el PDF queda igual
    }

    [Fact]
    public void Append_RejectsAlreadyIncrementalOrForeignFiles()
    {
        byte[] once = PdfAppendix.Append(Sample, [new("A", 0, 0)], []);
        Assert.Throws<FormatException>(() => PdfAppendix.Append(once, [new("B", 0, 0)], []));
        Assert.Throws<FormatException>(() => PdfAppendix.Append(Encoding.Latin1.GetBytes("%PDF-1.7\nbasura"), [new("A", 0, 0)], []));
    }
}

public class BlankInfoTests
{
    [Fact]
    public void BlankInfo_KeepsLengthAndRemovesValues()
    {
        byte[] pdf = System.Text.Encoding.Latin1.GetBytes(PdfAppendixTests.PdfiumOutput);
        byte[] blank = PdfAppendix.BlankInfo(pdf);
        string text = System.Text.Encoding.Latin1.GetString(blank);
        Assert.Equal(pdf.Length, blank.Length);
        Assert.DoesNotContain("PDFium", text, StringComparison.Ordinal);
        Assert.Contains("startxref", text, StringComparison.Ordinal);
    }
}

public class RootCheckTests
{
    [Fact]
    public void RootLooksValid_DetectsWrongGeneration()
    {
        string ok = PdfAppendixTests.PdfiumOutput;
        Assert.True(PdfAppendix.RootLooksValid(System.Text.Encoding.Latin1.GetBytes(ok)));
        string bad = ok.Replace("/Root 1 0 R", "/Root 1 1 R", StringComparison.Ordinal);
        Assert.NotEqual(ok, bad);
        Assert.False(PdfAppendix.RootLooksValid(System.Text.Encoding.Latin1.GetBytes(bad)));
    }
}
