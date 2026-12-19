using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>Girar una sola página en el documento abierto: cambio pendiente que se guarda con SaveWithChanges.</summary>
public class RotatePageTests
{
    [Fact]
    public void RotatePage_SwapsSize_OnlyForThatPage_AndIsSaved()
    {
        byte[] pdf = MiniPdf.SecretDocument();
        byte[] saved;
        using (var engine = new PdfEngine())
        {
            var info = engine.Open(new OpenDocumentRequest(pdf, null));
            Assert.Equal(595, info.Pages[0].WidthPt, 0.5);
            var size = engine.RotatePage(new RotatePageRequest(0, 1));
            Assert.Equal(842, size.WidthPt, 0.5);
            Assert.Equal(595, size.HeightPt, 0.5);
            saved = engine.SaveWithChanges();
        }

        using var reopened = new PdfEngine();
        var after = reopened.Open(new OpenDocumentRequest(saved, null));
        Assert.Equal(842, after.Pages[0].WidthPt, 0.5); // página 1 girada
        Assert.Equal(595, after.Pages[1].WidthPt, 0.5); // página 2 sin cambios
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(saved, 0, 4));
    }

    [Fact]
    public void RotatePage_HalfTurn_KeepsSize()
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(MiniPdf.SecretDocument(), null));
        var size = engine.RotatePage(new RotatePageRequest(1, 2));
        Assert.Equal(595, size.WidthPt, 0.5);
        Assert.Equal(842, size.HeightPt, 0.5);
    }
}
