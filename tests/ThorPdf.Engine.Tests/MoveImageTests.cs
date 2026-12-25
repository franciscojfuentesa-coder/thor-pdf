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

            bool undoable = engine.MoveImage(new MoveImageRequest(0, 0, image, 0.4f, 0.5f, 0.3f, 0.15f)).Undoable;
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

    /// <summary>Deshacer se ve en la página y llega al archivo, no solo al recuadro que muestra la ventana.</summary>
    [Fact]
    public void UndoingAMove_ReturnsTheImageItself_NotOnlyItsBox()
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(WithImage(), null));
        byte[] before = engine.RenderToPayload(new RenderPageRequest(0, 595, 842, 0));
        var image = Assert.Single(engine.GetImages(0));
        engine.MoveImage(new MoveImageRequest(0, 0, image, 0.4f, 0.5f, 0.3f, 0.15f));
        Assert.NotEqual(before, engine.RenderToPayload(new RenderPageRequest(0, 595, 842, 0)));
        engine.UndoTextEdit();
        Assert.Equal(before, engine.RenderToPayload(new RenderPageRequest(0, 595, 842, 0)));
        byte[] saved = engine.SaveWithChanges();
        engine.Open(new OpenDocumentRequest(saved, null));
        Assert.Equal(before, engine.RenderToPayload(new RenderPageRequest(0, 595, 842, 0)));
    }

    /// <summary>
    /// PDFium guarda una sola vez cada transparencia y la borra del archivo al quitar la imagen que la usaba, aunque después otra la necesite: esa quedaba sin
    /// transparencia.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATransparentImage_StaysTransparent_WhenAnotherLikeItIsDeleted(bool undo)
    {
        byte[] pdf = MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Resources << /ExtGState << /G << /ca 0.4 >> >> /XObject << /Im1 5 0 R >> >> /Contents 4 0 R >>"),
            MiniPdf.Stream("", "q /G gs 100 0 0 80 100 600 cm /Im1 Do Q q /G gs 100 0 0 80 300 600 cm /Im1 Do Q"),
            MiniPdf.Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8", new byte[] { 255, 0, 0 }),
        ]);
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, null));
        engine.MoveImage(new MoveImageRequest(0, 0, engine.GetImages(0)[0], 0.4f, 0.5f, 1 / 6f, 0.1f, PushBelow: false));
        engine.DeleteImage(0, engine.GetImages(0)[0]);
        if (undo) engine.UndoTextEdit();
        var other = engine.GetImages(0)[^1];
        engine.MoveImage(new MoveImageRequest(0, other.Id, other, 0.5f, 0.7f, 1 / 6f, 0.1f, PushBelow: false));
        for (int i = 0; i < 2; i++)
        {
            byte[] page = engine.RenderToPayload(new RenderPageRequest(0, 600, 800, 0));
            Assert.Equal((255, 153, 153), (page[8 + (600 * 600 + 350) * 4 + 2], page[8 + (600 * 600 + 350) * 4 + 1], page[8 + (600 * 600 + 350) * 4]));
            engine.Open(new OpenDocumentRequest(engine.SaveWithChanges(), null));
        }
    }

    [Fact]
    public void DeleteImage_RemovesIt()
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(WithImage(), null));
        var image = Assert.Single(engine.GetImages(0));
        Assert.True(engine.DeleteImage(0, image));
        Assert.Empty(engine.GetImages(0));
        engine.UndoTextEdit();
        Assert.Single(engine.GetImages(0));
    }

    [Fact]
    public void ReplaceImage_FitsTheNewOneWithoutDistortion()
    {
        // JPEG de 4 × 2 píxeles (proporción 2:1) en un recuadro de 119 × 84,2 pt: queda de 119 × 59,5, centrado.
        byte[] pixels = new byte[4 * 2 * 3];
        Array.Fill(pixels, (byte)200);
        byte[] jpeg = ThorPdf.Core.Imaging.JpegEncoder.Encode(pixels, 4, 2, 3, 80);
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(WithImage(), null));
        var image = Assert.Single(engine.GetImages(0));
        Assert.True(engine.ReplaceImage(new ReplaceImageRequest(0, 0, image, jpeg)));
        var replaced = Assert.Single(engine.GetImages(0));
        Assert.Equal(image.X, replaced.X, 2);
        Assert.Equal(image.W, replaced.W, 2);
        Assert.Equal(59.5f / 842f, replaced.H, 2);
        Assert.Equal(image.Y + (84.2f - 59.5f) / 2 / 842f, replaced.Y, 2);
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
