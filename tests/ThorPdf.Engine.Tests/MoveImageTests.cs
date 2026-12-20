using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>Editar → Imágenes: mover y cambiar el tamaño de una imagen, guardar y deshacer.</summary>
public class MoveImageTests
{
    private static byte[] WithImage() => MiniPdf.Build(
    [
        MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
        MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
        MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Im1 5 0 R >> >> /Contents 4 0 R >>"),
        MiniPdf.Stream("", "q 119 0 0 84.2 59.5 673.6 cm /Im1 Do Q"),
        MiniPdf.Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceRGB /BitsPerComponent 8",
            new byte[] { 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 0 }),
    ]);

    [Fact]
    public void MoveImage_MovesAndResizes_IsSaved_AndCanBeUndone()
    {
        byte[] saved;
        using (var engine = new PdfEngine())
        {
            engine.Open(new OpenDocumentRequest(WithImage(), null));
            var image = Assert.Single(engine.GetImages(0));
            Assert.Equal(0.1f, image.X, 2);
            Assert.Equal(0.1f, image.Y, 2);
            Assert.Equal(0.2f, image.W, 2);

            bool undoable = engine.MoveImage(new MoveImageRequest(0, 0, image, 0.4f, 0.5f, 0.3f, 0.15f));
            Assert.True(undoable);
            var moved = Assert.Single(engine.GetImages(0));
            Assert.Equal(0.4f, moved.X, 2);
            Assert.Equal(0.5f, moved.Y, 2);
            Assert.Equal(0.3f, moved.W, 2);
            Assert.Equal(0.15f, moved.H, 2);
            saved = engine.SaveWithChanges();

            engine.UndoTextEdit();
            Assert.Equal(0.1f, Assert.Single(engine.GetImages(0)).X, 2);
        }

        using var reopened = new PdfEngine();
        reopened.Open(new OpenDocumentRequest(saved, null));
        Assert.Equal(0.4f, Assert.Single(reopened.GetImages(0)).X, 2);
    }

    [Fact]
    public void MoveImage_RejectsAStaleImage()
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(WithImage(), null));
        var wrong = new PageImageInfo(0, 0.5f, 0.5f, 0.1f, 0.1f);
        Assert.Throws<EngineException>(() => engine.MoveImage(new MoveImageRequest(0, 0, wrong, 0.2f, 0.2f, 0.1f, 0.1f)));
    }
}
