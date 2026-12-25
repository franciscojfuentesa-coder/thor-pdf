using System.Buffers.Binary;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>Editar → Imágenes: girar, recortar, hacer transparente y copiar entre documentos. Se mira la página dibujada, guardada y reabierta.</summary>
public class AdjustImageTests
{
    private const string Plain = "/ColorSpace /DeviceRGB /BitsPerComponent 8";

    /// <summary>
    /// Una imagen de 4 × 2 píxeles de 200 × 100 puntos en (100, 600), con un cuadro negro al lado. De izquierda a derecha: arriba rojo, verde, azul y
    /// amarillo; abajo, los mismos a la mitad.
    /// </summary>
    private static byte[] Document(int rotate = 0, string image = Plain, byte[]? data = null, string matrix = "200 0 0 100 100 600", int width = 4, int height = 2, byte[]? mask = null, string state = "")
    {
        data ??= [255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 0, 128, 0, 0, 0, 128, 0, 0, 0, 128, 128, 128, 0];
        var objects = new List<byte[]>
        {
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj($"<< /Type /Page /Parent 2 0 R /Rotate {rotate} /MediaBox [0 0 600 800] /Resources << /ExtGState << /G << {state} >> >> /XObject << /Im1 5 0 R >> >> /Contents 4 0 R >>"),
            MiniPdf.Stream("", $"q /G gs {matrix} cm /Im1 Do Q 0 g 320 600 50 100 re f"),
            MiniPdf.Stream($"/Type /XObject /Subtype /Image /Width {width} /Height {height} {image}{(mask is null ? "" : " /SMask 6 0 R")}", data),
        };
        if (mask is not null) objects.Add(MiniPdf.Stream($"/Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceGray /BitsPerComponent 8", mask));
        return MiniPdf.Build([.. objects]);
    }

    private static byte[] Empty(string size = "0 0 600 800") => MiniPdf.Build(
    [
        MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"), MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
        MiniPdf.Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [{size}] >>"),
    ]);

    private static PdfEngine Open(byte[] pdf)
    {
        var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, null));
        return engine;
    }

    /// <summary>El color de un punto de la página tal como se ve, en puntos desde arriba a la izquierda.</summary>
    private static Func<int, int, string> Look(PdfEngine engine, bool turned = false)
    {
        int width = turned ? 800 : 600, height = turned ? 600 : 800;
        byte[] payload = engine.RenderToPayload(new RenderPageRequest(0, width, height, 0));
        return (x, y) =>
        {
            uint p = BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(MessageCodec.PageBitmapHeaderSize + (y * width + x) * 4));
            return $"{(p >> 16) & 255},{(p >> 8) & 255},{p & 255}";
        };
    }

    private const string White = "255,255,255", Red = "255,0,0", Green = "0,255,0", Blue = "0,0,255", Yellow = "255,255,0", Black = "0,0,0";

    [Fact]
    public void Turning_KeepsTheCenter_AndMovesNothingElse()
    {
        byte[] saved;
        using (var engine = Open(Document()))
        {
            var image = Assert.Single(engine.GetImages(0));
            Assert.Equal((0f, 1f), (image.Angle, image.Opacity));
            engine.AdjustImage(new AdjustImageRequest(0, image, Turn: 90));
            var turned = Assert.Single(engine.GetImages(0));
            Assert.Equal(90, turned.Angle, 1);
            Assert.Equal((200.0, 150.0), (Math.Round((turned.X + turned.W / 2) * 600), Math.Round((turned.Y + turned.H / 2) * 800)));
            Assert.Equal((100.0, 200.0), (Math.Round(turned.W * 600), Math.Round(turned.H * 800)));
            saved = engine.SaveWithChanges();
            // Deshacer también después de guardar.
            engine.UndoTextEdit();
            var back = Look(engine);
            Assert.Equal((Red, Yellow, Black), (back(120, 110), back(280, 110), back(340, 150)));
            engine.AdjustImage(new AdjustImageRequest(0, Assert.Single(engine.GetImages(0)), Turn: 30));
            Assert.Equal(30, Assert.Single(engine.GetImages(0)).Angle, 1);
        }
        using var reopened = Open(saved);
        // A favor de las agujas del reloj: la izquierda queda arriba.
        var at = Look(reopened);
        Assert.Equal((Red, Yellow, "128,0,0", White, Black), (at(240, 60), at(240, 240), at(160, 60), at(110, 150), at(340, 150)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void OnATurnedPage_AnglesAndCropsAreAsSeen(int rotate)
    {
        using var engine = Open(Document(rotate));
        bool side = rotate % 180 != 0;
        var image = Assert.Single(engine.GetImages(0));
        Assert.Equal(rotate == 270 ? -90 : rotate, Math.Abs(image.Angle) == 180 ? 180 : image.Angle, 1);
        // Se endereza: el rojo vuelve arriba a la izquierda.
        engine.AdjustImage(new AdjustImageRequest(0, image, Turn: -image.Angle));
        image = Assert.Single(engine.GetImages(0));
        (int pageW, int pageH) = side ? (800, 600) : (600, 800);
        int left = (int)Math.Round(image.X * pageW), top = (int)Math.Round(image.Y * pageH);
        Assert.Equal((200.0, 100.0), (Math.Round(image.W * pageW), Math.Round(image.H * pageH)));
        var at = Look(engine, side);
        Assert.Equal((Red, Yellow, "128,0,0"), (at(left + 20, top + 20), at(left + 180, top + 20), at(left + 20, top + 80)));

        // Un cuarto a la izquierda y la mitad de abajo: lo que queda no se mueve.
        engine.AdjustImage(new AdjustImageRequest(0, image, Left: 0.25f, Bottom: 0.5f));
        at = Look(engine, side);
        Assert.Equal((White, Green, Yellow, White), (at(left + 20, top + 20), at(left + 70, top + 20), at(left + 180, top + 20), at(left + 70, top + 80)));
        var cropped = Assert.Single(engine.GetImages(0));
        Assert.Equal((150.0, 50.0), (Math.Round(cropped.W * pageW), Math.Round(cropped.H * pageH)));
        Assert.Equal(0, cropped.Angle, 1);

        // Mantener la proporción también vale en páginas giradas: el doble de ancho y de alto, desde la misma esquina.
        engine.MoveImage(new MoveImageRequest(0, 0, cropped, cropped.X, cropped.Y, cropped.W * 1.2f, cropped.H * 1.2f, PushBelow: false));
        var larger = Assert.Single(engine.GetImages(0));
        Assert.Equal((180.0, 60.0), (Math.Round(larger.W * pageW), Math.Round(larger.H * pageH)));
        while (engine.CanUndoTextEdit) engine.UndoTextEdit();
        image = Assert.Single(engine.GetImages(0));
        Assert.Equal((side ? 100.0 : 200.0, side ? 200.0 : 100.0), (Math.Round(image.W * pageW), Math.Round(image.H * pageH)));
    }

    [Fact]
    public void Opacity_IsSaved_Combines_AndIsUndone()
    {
        byte[] saved;
        using (var engine = Open(Document()))
        {
            engine.AdjustImage(new AdjustImageRequest(0, Assert.Single(engine.GetImages(0)), Opacity: 0.4f));
            engine.AdjustImage(new AdjustImageRequest(0, Assert.Single(engine.GetImages(0)), Left: 0.5f)); // el recorte la conserva
            saved = engine.SaveWithChanges();
            Assert.Equal(0.4f, Assert.Single(engine.GetImages(0)).Opacity, 2);
            engine.UndoTextEdit();
            engine.UndoTextEdit();
            Assert.Equal(1f, Assert.Single(engine.GetImages(0)).Opacity);
            Assert.Equal(Red, Look(engine)(120, 110));
        }
        using var reopened = Open(saved);
        Assert.Equal(0.4f, Assert.Single(reopened.GetImages(0)).Opacity, 2);
        var at = Look(reopened);
        Assert.Equal((White, "153,153,255", Black), (at(120, 110), at(220, 110), at(340, 150)));
    }

    [Fact]
    public void AnImageThatWasAlreadyTransparent_SaysSo()
    {
        using var engine = Open(Document(state: "/ca 0.5"));
        Assert.Equal(0.5f, Assert.Single(engine.GetImages(0)).Opacity, 2);
        engine.AdjustImage(new AdjustImageRequest(0, Assert.Single(engine.GetImages(0)), Opacity: 1));
        Assert.Equal(Red, Look(engine)(120, 110));
        engine.UndoTextEdit();
        Assert.Equal("255,127,127", Look(engine)(120, 110));
    }

    /// <summary>Una imagen con zonas transparentes las conserva al recortarla y al copiarla.</summary>
    [Fact]
    public void TheImagesOwnMask_IsKept()
    {
        ImageContent copied;
        using (var engine = Open(Document(mask: [255, 0, 255, 0, 255, 0, 255, 0])))
        {
            var image = Assert.Single(engine.GetImages(0));
            copied = engine.GetImageContent(0, image);
            engine.AdjustImage(new AdjustImageRequest(0, image, Left: 0.25f));
            var at = Look(engine);
            Assert.Equal((White, White, Blue, White), (at(120, 110), at(170, 110), at(220, 110), at(280, 110)));
        }
        Assert.False(copied.IsJpeg);
        using var target = Open(Empty());
        target.PasteImage(new PasteImageRequest(0, 0.5f, 0.5f, copied));
        Assert.Single(target.GetImages(0));
    }

    [Fact]
    public void CroppingAPhoto_StaysAsJpeg_AndKeepsTheColors()
    {
        const int W = 400, H = 200;
        var pixels = new byte[W * H * 3];
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++) (pixels[(y * W + x) * 3], pixels[(y * W + x) * 3 + 1], pixels[(y * W + x) * 3 + 2]) = ((byte)(x * 255 / W), (byte)(y * 255 / H), 90);
        }
        byte[] jpeg = JpegEncoder.Encode(pixels, W, H, 3, 90);
        using var engine = Open(Document(image: Plain + " /Filter /DCTDecode", data: jpeg, width: W, height: H));
        var image = Assert.Single(engine.GetImages(0));
        var before = Look(engine);
        string point = before(250, 180);
        engine.AdjustImage(new AdjustImageRequest(0, image, Left: 0.5f, Top: 0.5f));
        var after = Look(engine)(250, 180);
        Assert.All(point.Split(',').Zip(after.Split(',')), c => Assert.InRange(int.Parse(c.First) - int.Parse(c.Second), -4, 4));
        Assert.InRange(engine.SaveWithChanges().Length, 1, jpeg.Length * 4 + 20_000); // sin pérdida pesaría cinco veces más
        var content = engine.GetImageContent(0, Assert.Single(engine.GetImages(0)));
        Assert.Equal((true, 200, 100), (content.IsJpeg, content.Width, content.Height));
    }

    [Fact]
    public void ATiltedImage_IsNotCropped_AndStaysAsItWas()
    {
        using var engine = Open(Document());
        engine.AdjustImage(new AdjustImageRequest(0, Assert.Single(engine.GetImages(0)), Turn: 20));
        var image = Assert.Single(engine.GetImages(0));
        var error = Assert.Throws<EngineException>(() => engine.AdjustImage(new AdjustImageRequest(0, image, Left: 0.3f)));
        Assert.Contains("inclinada", error.Message, StringComparison.Ordinal);
        Assert.Equal(image, Assert.Single(engine.GetImages(0)));
        Assert.Equal(1, engine.UndoDepth);
    }

    /// <summary>Una imagen que sale de la página: moverla no la achica, aunque su recuadro visible sea más chico que ella.</summary>
    [Fact]
    public void MovingAnImagePartlyOutside_KeepsItsSize()
    {
        using var engine = Open(Document(matrix: "200 0 0 100 -100 600"));
        var image = Assert.Single(engine.GetImages(0));
        Assert.Equal(100.0, Math.Round(image.W * 600));
        engine.MoveImage(new MoveImageRequest(0, 0, image, image.X + 0.25f, image.Y, image.W, image.H, PushBelow: false));
        var moved = Assert.Single(engine.GetImages(0));
        Assert.Equal((50.0, 200.0), (Math.Round(moved.X * 600), Math.Round(moved.W * 600)));
    }

    // ---------------------------------------------------------------- Copiar entre documentos

    [Theory]
    [InlineData(0, 0)]
    [InlineData(90, 0)]
    [InlineData(0, 270)]
    [InlineData(90, 180)]
    public void ACopiedImage_LooksTheSame_InAnotherDocument(int from, int to)
    {
        ImageContent copied;
        byte[] source = Document(from);
        PageImageInfo original;
        string colors;
        using (var engine = Open(source))
        {
            engine.AdjustImage(new AdjustImageRequest(0, Assert.Single(engine.GetImages(0)), Opacity: 0.8f));
            original = Assert.Single(engine.GetImages(0));
            colors = Corners(engine, original, from % 180 != 0);
            copied = engine.GetImageContent(0, original);
            engine.UndoTextEdit();
            Assert.Equal(0, engine.UndoDepth); // copiar no cambia el original
        }
        byte[] saved;
        using (var engine = Open(Document(to, matrix: "1 0 0 1 0 0"))) // su propia imagen es de un punto: no cuenta
        {
            var result = engine.PasteImage(new PasteImageRequest(0, 0.5f, 0.6f, copied));
            Assert.False(result.Shrunk);
            saved = engine.SaveWithChanges();
            engine.UndoTextEdit();
            Assert.Empty(engine.GetImages(0));
        }
        using var reopened = Open(saved);
        var pasted = Assert.Single(reopened.GetImages(0));
        (double w1, double h1) = from % 180 != 0 ? (800.0, 600.0) : (600.0, 800.0);
        (double w2, double h2) = to % 180 != 0 ? (800.0, 600.0) : (600.0, 800.0);
        Assert.Equal((Math.Round(original.W * w1), Math.Round(original.H * h1)), (Math.Round(pasted.W * w2), Math.Round(pasted.H * h2)));
        Assert.Equal((0.5, 0.6), (Math.Round(pasted.X + pasted.W / 2, 2), Math.Round(pasted.Y + pasted.H / 2, 2)));
        Assert.Equal(original.Opacity, pasted.Opacity, 2);
        Assert.Equal(colors, Corners(reopened, pasted, to % 180 != 0));
        _ = QpdfDump.Uncompressed(saved, strict: true);

        static string Corners(PdfEngine engine, PageImageInfo i, bool turned)
        {
            var at = Look(engine, turned);
            (int w, int h) = turned ? (800, 600) : (600, 800);
            string Point(float x, float y) => at((int)((i.X + i.W * x) * w), (int)((i.Y + i.H * y) * h));
            return $"{Point(0.1f, 0.1f)} {Point(0.9f, 0.1f)} {Point(0.1f, 0.9f)} {Point(0.9f, 0.9f)}";
        }
    }

    [Fact]
    public void AnImageLargerThanThePage_IsShrunk()
    {
        ImageContent copied;
        using (var engine = Open(Document(matrix: "500 0 0 100 50 600"))) copied = engine.GetImageContent(0, Assert.Single(engine.GetImages(0)));
        using var target = Open(Empty("0 0 200 200"));
        Assert.True(target.PasteImage(new PasteImageRequest(0, 1, 1, copied)).Shrunk);
        var pasted = Assert.Single(target.GetImages(0));
        Assert.Equal((180.0, 36.0), (Math.Round(pasted.W * 200), Math.Round(pasted.H * 200)));
        Assert.InRange(pasted.X + pasted.W, 0.99, 1.0);
    }

    [Fact]
    public void ADocumentThatForbidsCopying_KeepsItsImages()
    {
        byte[] secret;
        using (var engine = Open(Document())) secret = engine.Protect(new ProtectRequest("", "permisos", true, false, true, true, true, true));
        using var locked = Open(secret);
        var error = Assert.Throws<EngineException>(() => locked.GetImageContent(0, Assert.Single(locked.GetImages(0))));
        Assert.Contains("no permite copiar", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DamagedPixels_AreRejected_AndThePageStaysAsItWas()
    {
        using var engine = Open(Empty());
        using var packed = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true)) zlib.Write(new byte[4 * 4 * 4]);
        foreach (var image in new[]
        {
            new ImageContent(false, 5, 4, packed.ToArray(), 10, 0, 0, 10, 1), // faltan
            new ImageContent(false, 3, 4, packed.ToArray(), 10, 0, 0, 10, 1), // sobran
            new ImageContent(false, 4, 4, [1, 2, 3], 10, 0, 0, 10, 1),
            new ImageContent(true, 4, 4, [0xFF, 0xD8, 0xFF, 0], 10, 0, 0, 10, 1),
        })
        {
            Assert.Throws<EngineException>(() => engine.PasteImage(new PasteImageRequest(0, 0.5f, 0.5f, image)));
        }
        Assert.Empty(engine.GetImages(0));
        Assert.Equal(0, engine.UndoDepth);
    }
}
