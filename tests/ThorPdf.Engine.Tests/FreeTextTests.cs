using System.Text;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;
using static ThorPdf.Engine.Tests.MiniPdf;

namespace ThorPdf.Engine.Tests;

/// <summary>Cambiar un cuadro de texto ya puesto: queda en su lugar, es el mismo comentario y se puede deshacer, antes y después de guardar.</summary>
public class FreeTextTests
{
    private const string When = "D:20261225100000-03'00'", Later = "D:20261225113000-03'00'";

    private static byte[] Page(int rotate = 0, string annots = "", params byte[][] more) => Build(
    [
        Obj("<< /Type /Catalog /Pages 2 0 R >>"),
        Obj("<< /Type /Pages /Count 1 /Kids [3 0 R] >>"),
        Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Rotate {rotate} /Annots [{annots}] /Contents 4 0 R >>"),
        Stream("", "0.9 0.9 0.9 rg 100 100 50 50 re f"),
        .. more,
    ]);

    private static PdfEngine Open(byte[] pdf)
    {
        var e = new PdfEngine();
        e.Open(new OpenDocumentRequest(pdf, null));
        return e;
    }

    /// <summary>Otro documento en el mismo motor: dos abiertos a la vez en un proceso hacen caer PDFium al cerrarlos (en THOR hay uno por proceso).</summary>
    private static void Load(PdfEngine e, byte[] pdf) => e.Open(new OpenDocumentRequest(pdf, null));

    private static AnnotationInfo Box(PdfEngine e) => e.ListPageAnnotations(0).Items.Last(a => a.Subtype == 3);

    private static byte[] Picture(PdfEngine e, int rotate = 0)
    {
        var (w, h) = rotate % 180 == 0 ? (600, 800) : (800, 600);
        return e.RenderToPayload(new RenderPageRequest(0, w, h, 0, ReadingMode.Original, CommentView.AsInFile)).AsSpan(MessageCodec.PageBitmapHeaderSize, w * h * 4).ToArray();
    }

    /// <summary>Píxeles que cambian de verdad (más que el redondeo de un borde suavizado).</summary>
    private static int Different(byte[] a, byte[] b, int over = 24)
    {
        int count = 0;
        for (int i = 0; i < a.Length; i += 4) if (Math.Abs(a[i] - b[i]) > over || Math.Abs(a[i + 1] - b[i + 1]) > over || Math.Abs(a[i + 2] - b[i + 2]) > over) count++;
        return count;
    }

    private static void Add(PdfEngine e, string text, float size = 14, uint rgb = 0x1F4FD8, float width = 0.4f) =>
        e.AddFreeText(new AddFreeTextRequest(0, 0.2f, 0.3f, width, size, rgb, text, new AnnotationMark("Francisca", When, "id-1")));

    private static void Edit(PdfEngine e, string text, float? size = null, uint? rgb = null, byte[]? font = null)
    {
        var box = Box(e);
        e.EditFreeText(new EditFreeTextRequest(0, box.Index, box.Check, text, size ?? box.FontSize, rgb ?? (uint)box.Rgb, Later) { FallbackFont = font });
    }

    private static byte[]? SystemFont() => new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"), "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf" }
        .Where(File.Exists).Select(File.ReadAllBytes).FirstOrDefault();

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void Editing_KeepsPlaceAuthorAndSize_AndLooksLikeWrittenThere(int rotate)
    {
        using var e = Open(Page(rotate));
        Add(e, "Texto de antes");
        var before = Box(e);
        byte[] old = Picture(e, rotate);
        Assert.Equal((14f, false, 0x1F4FD8), (before.FontSize, before.ForeignDrawing, before.Rgb));

        Edit(e, "Texto nuevo, con ñandú, 1.250 € y «comillas»\nen dos líneas");
        var after = Box(e);
        Assert.Equal((before.Index, "Francisca", When, Later, 14f), (after.Index, after.Author, after.Created, after.Modified, after.FontSize));
        Assert.Equal((before.Bounds.X, before.Bounds.Y), (after.Bounds.X, after.Bounds.Y));
        byte[] edited = Picture(e, rotate);

        e.UndoAnnotation();
        Assert.Equal(before, Box(e));
        Assert.Equal(0, Different(old, Picture(e, rotate), 0));

        Load(e, Page(rotate));
        Add(e, "Texto nuevo, con ñandú, 1.250 € y «comillas»\nen dos líneas");
        Assert.Equal(Box(e).Bounds, after.Bounds);
        Assert.Equal(0, Different(Picture(e, rotate), edited));
    }

    [Fact]
    public void SavedClosedAndReopened_CanBeEditedAgain_AndTheOldTextIsGone()
    {
        byte[] first, second;
        string oldDrawing;
        using (var e = Open(Page()))
        {
            Add(e, "Clave secreta 9.999");
            first = e.SaveWithChanges();
        }
        string dump = Encoding.Latin1.GetString(QpdfDump.Uncompressed(first));
        int at = dump.IndexOf(" m\n", dump.IndexOf("0.122 0.31 0.847 rg\n", StringComparison.Ordinal), StringComparison.Ordinal);
        oldDrawing = dump.Substring(at - 10, 200);
        using (var e = Open(first))
        {
            _ = Picture(e);
            var before = Box(e);
            Assert.Equal((14f, 0x1F4FD8, "Clave secreta 9.999"), (before.FontSize, before.Rgb, before.Contents));
            Edit(e, "Otra cosa", 20, 0xD42020);
            Edit(e, "Otra cosa más", 20, 0xD42020);
            second = e.SaveWithChanges();
            Assert.True(second.AsSpan().StartsWith(first), "El original cambió.");
        }
        // Solo mira lo agregado: lo anterior está en la parte del archivo que se conserva intacta.
        byte[] added = second[first.Length..];
        Assert.True(added.Length < 9000, $"Quedaron dibujos sin uso: {added.Length} bytes.");
        using (var e = Open(second))
        {
            var box = Box(e);
            Assert.Single(e.ListPageAnnotations(0).Items);
            Assert.Equal((20f, 0xD42020, "Otra cosa más", "Francisca", When, Later), (box.FontSize, box.Rgb, box.Contents, box.Author, box.Created, box.Modified));
            byte[] rebuilt = e.BuildDocument(new BuildDocumentRequest([new PagePick(0, 0, 0)]));
            string clean = Encoding.Latin1.GetString(QpdfDump.Uncompressed(rebuilt, strict: true));
            Assert.DoesNotContain("Clave secreta", clean, StringComparison.Ordinal);
            Assert.DoesNotContain(oldDrawing, clean, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AWrappedBox_KeepsItsWidth_AndOneLineMayGrow()
    {
        using var e = Open(Page());
        Add(e, "Un texto largo que se reparte en varias líneas dentro del ancho del cuadro", width: 0.25f);
        var before = Box(e);
        Edit(e, before.Contents);
        Assert.Equal(before.Bounds, Box(e).Bounds);
        Edit(e, "Un texto todavía más largo que antes, que se sigue repartiendo en varias líneas dentro del mismo ancho que ya tenía el cuadro");
        Assert.Equal(before.Bounds.Width, Box(e).Bounds.Width, 0.0005f);
        Assert.True(Box(e).Bounds.Height > before.Bounds.Height * 1.3f);
        Edit(e, "Corto");
        Assert.Equal(before.Bounds.Width, Box(e).Bounds.Width, 0.0005f);

        Load(e, Page());
        Add(e, "Corto");
        Edit(e, "Ahora es una línea bastante más");
        Assert.True(Box(e).Bounds.Width is > 0.25f and <= 0.41f, Box(e).Bounds.ToString());
        Assert.True(Box(e).Bounds.Height < 0.04f);
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(1.8f)]
    public void AResizedBox_TellsAndKeepsTheSizeThatIsSeen(float factor)
    {
        using var e = Open(Page());
        Add(e, "Título del informe\ncon dos líneas", 20);
        var b = Box(e).Bounds;
        byte[] small = Picture(e);
        e.MoveAnnotation(new MoveAnnotationRequest(0, 0, 3, b.X, b.Y, b.X + b.Width * factor, b.Y + b.Height * factor));
        Assert.True(Different(small, Picture(e)) > 100, "El dibujo no cambió de tamaño.");
        Assert.Equal(20 * factor, Box(e).FontSize, 0.3f);
        byte[] resized = Picture(e);
        Edit(e, "Título del informe\ncon dos líneas");
        Assert.True(Different(resized, Picture(e), 90) < 40, $"Saltó de tamaño: {Different(resized, Picture(e), 90)}");
        Load(e, e.SaveWithChanges());
        Assert.Equal(20 * factor, Box(e).FontSize, 0.3f);
        Assert.True(Different(resized, Picture(e), 90) < 40);
    }

    private static byte[] Foreign(string extra = "", string others = "") => Page(0, "5 0 R" + others,
        Obj("<< /Type /Annot /Subtype /FreeText /Rect [100 600 300 660] /Contents (Hecho en otro programa) /T (Ana) /NM (x-9) /CreationDate (D:20250101100000Z) /M (D:20250101100000Z) " +
            $"/DA (/TiRo 16 Tf 1 0 0 rg) /F 4 /AP << /N 6 0 R >> {extra} >>"),
        Stream("/Type /XObject /Subtype /Form /BBox [0 0 200 60] /Resources << /Font << /F1 7 0 R >> >>", "0.8 1 0.8 rg 0 0 200 60 re f BT /F1 16 Tf 1 0 0 rg 4 40 Td (Hecho en otro programa) Tj ET"),
        Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Times-Roman >>"),
        Obj("<< /Type /Annot /Subtype /Text /Rect [10 10 30 30] /Contents (Respuesta) /IRT 5 0 R /T (Luis) >>"));

    [Fact]
    public void ABoxFromAnotherProgram_IsReplaced_KeepingWhoMadeIt_AndUndoGivesBackTheOriginal()
    {
        byte[] saved;
        using (var e = Open(Foreign()))
        {
            byte[] old = Picture(e);
            var before = Box(e);
            Assert.Equal((16f, true, "Ana"), (before.FontSize, before.ForeignDrawing, before.Author));
            Edit(e, "Cambiado en THOR", rgb: 0x0000FF);
            var after = Box(e);
            Assert.Single(e.ListPageAnnotations(0).Items);
            Assert.Equal(("Cambiado en THOR", "Ana", "D:20250101100000Z", Later, 0x0000FF, 16f), (after.Contents, after.Author, after.Created, after.Modified, after.Rgb, after.FontSize));
            Assert.Equal(before.Bounds.X, after.Bounds.X, 0.001f);
            Assert.Equal(before.Bounds.Y, after.Bounds.Y, 0.001f);
            Assert.Equal(before.Bounds.Width, after.Bounds.Width, 0.001f);
            Assert.Equal(before.Bounds.Height, after.Bounds.Height, 0.001f);
            e.UndoAnnotation();
            Assert.Equal(before, Box(e));
            Assert.Equal(0, Different(old, Picture(e), 0));
            Edit(e, "Cambiado en THOR");
            saved = e.SaveWithChanges();
        }
        using var again = Open(saved);
        Assert.Equal("Cambiado en THOR", Assert.Single(again.ListPageAnnotations(0).Items).Contents);
        Edit(again, "Y otra vez"); // ahora el dibujo es de THOR, con la letra que tenía
        Assert.False(Box(again).ForeignDrawing);
    }

    [Fact]
    public void ABoxFromAnotherProgram_WithRepliesOrACallout_IsNotTouched()
    {
        foreach (byte[] pdf in new[] { Foreign(others: " 8 0 R"), Foreign("/CL [10 10 50 50 100 630] /IT /FreeTextCallout") })
        {
            using var e = Open(pdf);
            var before = e.ListPageAnnotations(0).Items;
            var error = Assert.Throws<EngineException>(() => Edit(e, "Otro texto"));
            Assert.Equal(WorkerErrorCode.InvalidRequest, error.Code);
            Assert.Equal(before, e.ListPageAnnotations(0).Items);
        }
    }

    [Fact]
    public void ABoxFromThor_KeepsItsReplies()
    {
        using var e = Open(Page());
        Add(e, "Revisar esto");
        var box = Box(e);
        e.AddReply(new AddReplyRequest(0, box.Index, 3, box.Check, "Ya está", "", new AnnotationMark("Luis", When, "id-2")));
        Edit(e, "Revisar esto otro");
        Load(e, e.SaveWithChanges());
        var items = e.ListPageAnnotations(0).Items;
        Assert.Equal(2, items.Length);
        Assert.Equal((0, "Ya está"), (items[1].ReplyTo, items[1].Contents));
        Assert.Equal("Revisar esto otro", items[0].Contents);
    }

    [Fact]
    public void LettersHelveticaLacks_AreDrawnWithTheOtherFont_OrRefusedByName()
    {
        using var e = Open(Page());
        Add(e, "Resistencia");
        byte[] before = Picture(e);
        var error = Assert.Throws<EngineException>(() => Edit(e, "Resistencia de 5 Ω ≤ 7 \U0001F600"));
        Assert.Contains("Ω ≤ \U0001F600", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, Different(before, Picture(e), 0));
        if (SystemFont() is not { } font) return;
        error = Assert.Throws<EngineException>(() => Edit(e, "Letra \uE123 inexistente", font: font));
        Assert.EndsWith(": \uE123", error.Message, StringComparison.Ordinal);
        Edit(e, "Resistencia de 5", font: font);
        byte[] without = Picture(e);
        Edit(e, "Resistencia de 5 Ω", font: font);
        Assert.True(Different(without, Picture(e)) > 30, "La letra no se ve.");
        byte[] saved = e.SaveWithChanges();
        Assert.True(saved.Length < 30_000, $"Quedó una fuente incrustada: {saved.Length} bytes.");
        byte[] picture = Picture(e);
        Load(e, saved);
        Assert.Equal("Resistencia de 5 Ω", Box(e).Contents);
        Assert.Equal(0, Different(picture, Picture(e)));
    }

    [Fact]
    public void ALockedBox_AndAStaleRequest_AreRefused()
    {
        using var changed = Open(Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Foreign()).Replace("/F 4 ", "/F 132", StringComparison.Ordinal).Replace("/AP <<", "/AP<<", StringComparison.Ordinal)));
        Assert.True(Box(changed).IsLocked);
        Assert.Throws<EngineException>(() => Edit(changed, "Otro texto"));
        Load(changed, Page());
        Add(changed, "Uno");
        var box = Box(changed);
        Assert.Throws<EngineException>(() => changed.EditFreeText(new EditFreeTextRequest(0, box.Index, box.Check ^ 2, "Dos", 12, 0, Later)));
        Assert.Throws<EngineException>(() => changed.EditFreeText(new EditFreeTextRequest(0, 7, 0, "Dos", 12, 0, Later)));
        Assert.Equal("Uno", Box(changed).Contents);
    }

    /// <summary>Lo pintado en la página, sin contar el cuadrado gris del fondo.</summary>
    private static (int L, int T, int R, int B) Painted(byte[] picture)
    {
        var (l, t, r, b) = (999, 999, -1, -1);
        for (int i = 0; i < picture.Length; i += 4)
        {
            if (picture[i] > 200 && picture[i + 1] > 200 && picture[i + 2] > 200) continue;
            int x = i / 4 % 600, y = i / 4 / 600;
            (l, t, r, b) = (Math.Min(l, x), Math.Min(t, y), Math.Max(r, x), Math.Max(b, y));
        }
        return (l, t, r, b);
    }

    [Theory]
    [InlineData("sello")]
    [InlineData("firma")]
    [InlineData("dibujo")]
    [InlineData("rectángulo")]
    [InlineData("cuadro")]
    public void MakingItBiggerOrSmaller_AlsoChangesWhatIsSeen(string kind)
    {
        using var e = Open(Page());
        _ = Picture(e);
        switch (kind)
        {
            case "sello": e.AddStamp(new AddStampRequest(0, StampKind.Approved, 0xE0322D, 0.4f, 0.4f)); break;
            case "firma": e.AddSignature(new AddSignatureRequest(0, 0, 1.5f, 0.3f, 0.3f, 0.5f, 0.4f, [[new(0, 0), new(1, 1)], [new(0, 1), new(1, 0)]])); break;
            case "dibujo": e.AddInk(new AddInkRequest(0, 0, 2, [[new(0.3f, 0.3f), new(0.5f, 0.4f), new(0.3f, 0.4f)]])); break;
            case "rectángulo": e.AddShape(new AddShapeRequest(0, ShapeKind.Rectangle, 0, 2, 0.3f, 0.3f, 0.5f, 0.4f)); break;
            default: Add(e, "Texto del cuadro\nque cambia", 16); break;
        }
        foreach (bool saved in new[] { false, true })
        {
            if (saved) Load(e, e.SaveWithChanges());
            var before = Painted(Picture(e));
            var a = e.ListPageAnnotations(0).Items.Single();
            // Un pelo hacia fuera: cuando el recuadro nuevo contiene al anterior, PDFium cambia también el marco del dibujo.
            foreach (var (factor, hair) in new[] { (1.7f, 0f), (1.7f, 0.0002f), (0.6f, 0f) })
            {
                e.MoveAnnotation(new MoveAnnotationRequest(0, a.Index, a.Subtype, a.Bounds.X - hair, a.Bounds.Y - hair, a.Bounds.X + a.Bounds.Width * factor, a.Bounds.Y + a.Bounds.Height * factor));
                var after = Painted(Picture(e));
                Assert.True(Math.Abs((after.R - after.L) - (before.R - before.L) * factor) < 5 && Math.Abs((after.B - after.T) - (before.B - before.T) * factor) < 5, $"{kind} x{factor} {hair} guardado={saved}: {before} → {after}");
                e.UndoAnnotation();
                Assert.Equal(before, Painted(Picture(e)));
            }
        }
    }
}
