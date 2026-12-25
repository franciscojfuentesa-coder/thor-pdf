using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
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
        var (name, file) = ThorPdf.Core.Pdf.FontFallback.For(block.FontName, block.Bold, block.Italic);
        byte[] font = File.ReadAllBytes(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), file));
        var result = engine.ReplaceTextBlock(new ReplaceTextRequest(0, 2, block.Text, spanish, name, font));
        Assert.Equal("Arial", result.SubstituteFont);
        Assert.Equal(spanish, engine.GetTextBlocks(0)[2].Text);
    }

    /// <summary>
    /// En Arial el espacio y el que no se corta (U+00A0) comparten dibujo, igual que el guion y el opcional (U+00AD): el texto quedaba con los segundos y un
    /// RUT o un correo con guion no se encontraba al buscarlo.
    /// </summary>
    [Fact]
    public void ReplaceTextBlock_WithAnotherFont_WritesCommonSpacesAndHyphens()
    {
        const string written = "Señal técnico-práctica del 12-3";
        byte[] font = File.ReadAllBytes(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"));
        var codes = FontCodes.Read(font);
        (codes[0xA0], codes[0xAD]) = (codes[' '], codes['-']);
        font = FontCodes.Write(font, codes); // así viene la de Windows; se asegura aquí por si alguna no
        byte[] saved;
        using (var engine = new PdfEngine())
        {
            engine.Open(new OpenDocumentRequest(Paragraphs(), null));
            engine.ReplaceTextBlock(new ReplaceTextRequest(0, 2, engine.GetTextBlocks(0)[2].Text, written.Replace("l t", "l\u00A0t", StringComparison.Ordinal), "Arial", font));
            Assert.Contains(written, engine.ExtractText(new ExtractTextRequest(0)).Text, StringComparison.Ordinal);
            saved = engine.SaveWithChanges();
        }
        using var reopened = new PdfEngine();
        reopened.Open(new OpenDocumentRequest(saved, null));
        Assert.Contains(written, reopened.ExtractText(new ExtractTextRequest(0)).Text, StringComparison.Ordinal);
        Assert.Equal(1, reopened.Search(new SearchPageRequest(0, "técnico-práctica del 12-3", false, false)).MatchCount);
    }

    /// <summary>En un PDF muy grande también se deshacen varios pasos (sin copiar el documento).</summary>
    [Fact]
    public void ReplaceTextBlock_OnAHugeDocument_UndoesSeveralSteps()
    {
        byte[] padding = new byte[70 * 1024 * 1024];
        byte[] pdf = MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>"),
            MiniPdf.Stream("", "BT /F1 11 Tf 72 700 Td (Texto de prueba en un documento grande.) Tj ET"),
            MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
            MiniPdf.Stream("", padding), // datos de relleno sin usar
        ]);
        byte[] saved;
        using (var engine = new PdfEngine())
        {
            engine.Open(new OpenDocumentRequest(pdf, null));
            var block = Assert.Single(engine.GetTextBlocks(0));
            var first = engine.ReplaceTextBlock(new ReplaceTextRequest(0, 0, block.Text, "Texto cambiado en un documento grande."));
            Assert.True(first.Undoable);
            Assert.Equal(1, first.UndoDepth);
            var second = engine.ReplaceTextBlock(new ReplaceTextRequest(0, 0, "Texto cambiado en un documento grande.", "Otra vez cambiado."));
            Assert.Equal(2, second.UndoDepth);
            engine.UndoTextEdit();
            Assert.Equal("Texto cambiado en un documento grande.", engine.GetTextBlocks(0)[0].Text);
            Assert.True(engine.CanUndoTextEdit);
            engine.UndoTextEdit();
            Assert.Equal("Texto de prueba en un documento grande.", engine.GetTextBlocks(0)[0].Text);
            Assert.False(engine.CanUndoTextEdit);
            engine.ReplaceTextBlock(new ReplaceTextRequest(0, 0, "Texto de prueba en un documento grande.", "Texto cambiado en un documento grande."));

            // Guardar desde memoria nativa (sin copia administrada) da un PDF que se vuelve a abrir igual.
            using var native = engine.SaveNativeWithChanges();
            saved = native.Memory.ToArray();
        }
        using var reopened = new PdfEngine();
        reopened.Open(new OpenDocumentRequest(saved, null));
        Assert.Equal("Texto cambiado en un documento grande.", Assert.Single(reopened.GetTextBlocks(0)).Text);
    }

    [Fact]
    public void ReplaceTextBlock_PushesTheNextParagraphDown_AndKeepsItWhenAsked()
    {
        string longer = string.Join(' ', Enumerable.Repeat("Una frase mas para que el parrafo crezca varias lineas.", 6));
        float before, after, kept;
        int grown;
        using (var engine = new PdfEngine())
        {
            engine.Open(new OpenDocumentRequest(Paragraphs(), null));
            var blocks = engine.GetTextBlocks(0);
            before = blocks[2].Y;
            var result = engine.ReplaceTextBlock(new ReplaceTextRequest(0, 1, blocks[1].Text, longer));
            grown = result.NewLines - result.OriginalLines;
            Assert.True(grown > 0);
            Assert.True(result.MovedBelow > 0);
            Assert.False(result.NoRoom);
            after = engine.GetTextBlocks(0).Last().Y;
        }
        Assert.Equal(before + grown * 13.5f / 842f, after, 2);

        using (var engine = new PdfEngine())
        {
            engine.Open(new OpenDocumentRequest(Paragraphs(), null));
            var blocks = engine.GetTextBlocks(0);
            var result = engine.ReplaceTextBlock(new ReplaceTextRequest(0, 1, blocks[1].Text, longer, PushBelow: false));
            Assert.Equal(0, result.MovedBelow);
            kept = engine.GetTextBlocks(0).Last().Y;
        }
        Assert.Equal(before, kept, 3);
    }

    /// <summary>Un libro con un adorno en el pie (imagen con borde) que sobresale del límite: no debe impedir correr el texto.</summary>
    [Theory]
    [InlineData(0, 0)]    // sin adorno
    [InlineData(8, 28)]   // entero dentro del pie
    [InlineData(8, 40)]   // sobresale unos puntos
    public void ReplaceTextBlock_PushesWhatFollows_WithAFooterOrnament(int ornamentBottom, int ornamentHeight)
    {
        var content = new List<string> { "q 0.96 0.93 0.86 rg 0 0 432 648 re f Q" };
        for (int p = 0, y = 560; p < 5; p++, y -= 8)
        {
            for (int l = 0; l < 4; l++, y -= 14) content.Add($"BT /F1 11 Tf 45 {y} Td (Parrafo {p} linea {l} con texto del libro que ocupa todo el ancho) Tj ET");
        }
        content.Add("BT /F1 10 Tf 380 20 Td (01) Tj ET");
        if (ornamentHeight > 0) content.Add($"q 40 0 0 {ornamentHeight} 196 {ornamentBottom} cm /I1 Do Q");
        byte[] pdf = MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 432 648] /Resources << /Font << /F1 5 0 R >> /XObject << /I1 6 0 R >> >> /Contents 4 0 R >>"),
            MiniPdf.Stream("", string.Join('\n', content)),
            MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
            MiniPdf.Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8", new byte[] { 200, 80, 20 }),
        ]);
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, null));
        var before = engine.GetTextBlocks(0);
        var block = before.Single(b => b.Text.StartsWith("Parrafo 1", StringComparison.Ordinal));
        var ornament = ornamentHeight > 0 ? Assert.Single(engine.GetImages(0)) : null;

        var result = engine.ReplaceTextBlock(new ReplaceTextRequest(0, block.Id, block.Text, block.Text + " y una linea mas de texto agregada"));
        Assert.False(result.NoRoom);
        Assert.Equal(12, result.MovedBelow); // los tres párrafos siguientes, sin el pie
        var after = engine.GetTextBlocks(0);
        float Y(TextBlockInfo[] blocks, string start) => blocks.Single(b => b.Text.StartsWith(start, StringComparison.Ordinal)).Y;
        Assert.Equal(Y(before, "Parrafo 4") + (result.NewLines - result.OriginalLines) * 14f / 648, Y(after, "Parrafo 4"), 3);
        Assert.Equal(Y(before, "01"), Y(after, "01"), 4);
        if (ornament is not null) Assert.Equal(ornament.Y, Assert.Single(engine.GetImages(0)).Y, 4);

        // Cuando de verdad no cabe, no se mueve nada y se avisa.
        var grown = after.Single(b => b.Text.StartsWith("Parrafo 1", StringComparison.Ordinal));
        var full = engine.ReplaceTextBlock(new ReplaceTextRequest(0, grown.Id, grown.Text, string.Join(' ', Enumerable.Repeat(block.Text, 5))));
        Assert.True(full.NoRoom);
        Assert.Equal(0, full.MovedBelow);
    }

    private static float BottomOf(TextBlockInfo[] blocks, string text) => blocks.Where(b => b.Text.Contains(text, StringComparison.Ordinal)).Max(b => b.Y + b.H);

    [Fact]
    public void AddText_WritesWithTheNearbyStyle_AndPushesWhatFollows()
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(Paragraphs(), null));
        var before = engine.GetTextBlocks(0);
        float last = BottomOf(before, "sostenida");
        var result = engine.AddText(new AddTextRequest(0, 72f / 595, (842f - 660) / 842, 0.7f, "Nota agregada", 11, 0, 1));
        Assert.Equal("", result.SubstituteFont);
        Assert.True(result.MovedBelow > 0);
        Assert.False(result.NoRoom);
        var after = engine.GetTextBlocks(0);
        Assert.Contains(after, b => b.Text.Contains("Nota agregada", StringComparison.Ordinal));
        Assert.True(BottomOf(after, "sostenida") > last + 0.005f);
        engine.UndoTextEdit();
        Assert.DoesNotContain(engine.GetTextBlocks(0), b => b.Text.Contains("Nota", StringComparison.Ordinal));
    }

    [Fact]
    public void MoveTextBlock_MovesTheParagraph_AndMakesRoom()
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(Paragraphs(), null));
        var blocks = engine.GetTextBlocks(0);
        float firstBottom = BottomOf(blocks, Line1);
        // El último párrafo va al lugar del primero: el primero se corre hacia abajo.
        var result = engine.MoveTextBlock(new MoveTextRequest(0, 2, blocks[2].Text, blocks[1].X, blocks[1].Y));
        Assert.True(result.MovedBelow > 0);
        var after = engine.GetTextBlocks(0);
        var moved = after.First(b => b.Text.StartsWith("Las ventas", StringComparison.Ordinal));
        Assert.Equal(blocks[1].Y, moved.Y, 2);
        Assert.True(BottomOf(after, Line1) > firstBottom + 0.01f);
    }

    [Fact]
    public void AddImage_GoesBetweenParagraphs_PushesTheRest_AndShrinksWhenNeeded()
    {
        using (var engine = new PdfEngine())
        {
            engine.Open(new OpenDocumentRequest(Paragraphs(), null));
            float last = BottomOf(engine.GetTextBlocks(0), "sostenida");
            var result = engine.AddImage(new AddImageRequest(0, 72f / 595, (842f - 705) / 842, 0.5f, Jpeg(400, 200)));
            Assert.False(result.Shrunk);
            Assert.True(result.MovedBelow > 0);
            var image = Assert.Single(engine.GetImages(0));
            Assert.Equal(0.5f, image.W, 2);
            Assert.Equal(148.75f / 842, image.H, 2);
            Assert.True(BottomOf(engine.GetTextBlocks(0), "sostenida") > last + 0.1f);
        }
        using (var engine = new PdfEngine())
        {
            engine.Open(new OpenDocumentRequest(Paragraphs(), null));
            var result = engine.AddImage(new AddImageRequest(0, 72f / 595, (842f - 705) / 842, 0.5f, Jpeg(400, 900)));
            Assert.True(result.Shrunk);
            Assert.False(result.NoRoom);
            var image = Assert.Single(engine.GetImages(0));
            Assert.True(image.H < 669f / 842);
            Assert.True(BottomOf(engine.GetTextBlocks(0), "sostenida") < 0.95f); // no pasó al pie de página
        }
    }

    private static byte[] Jpeg(int w, int h)
    {
        byte[] pixels = new byte[w * h * 3];
        Array.Fill(pixels, (byte)90);
        return ThorPdf.Core.Imaging.JpegEncoder.Encode(pixels, w, h, 3, 70);
    }

    [Fact]
    public void ResizingAnImage_MovesTheTextBelowUpOrDown()
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(Paragraphs(), null));
        engine.AddImage(new AddImageRequest(0, 72f / 595, (842f - 705) / 842, 0.5f, Jpeg(400, 200)));
        var image = Assert.Single(engine.GetImages(0));
        float last = BottomOf(engine.GetTextBlocks(0), "sostenida");

        var grown = engine.MoveImage(new MoveImageRequest(0, 0, image, image.X, image.Y, image.W * 1.2f, image.H * 1.2f));
        Assert.True(grown.MovedBelow > 0);
        Assert.Equal(last + image.H * 0.2f, BottomOf(engine.GetTextBlocks(0), "sostenida"), 2);

        var bigger = Assert.Single(engine.GetImages(0));
        engine.MoveImage(new MoveImageRequest(0, 0, bigger, bigger.X, bigger.Y, image.W * 0.6f, image.H * 0.6f));
        Assert.Equal(last - image.H * 0.4f, BottomOf(engine.GetTextBlocks(0), "sostenida"), 2);
    }

    [Fact]
    public void SeveralImageSteps_AreUndoneOneByOne_AndTheTextGoesBack()
    {
        byte[] saved;
        using (var engine = new PdfEngine())
        {
        engine.Open(new OpenDocumentRequest(Paragraphs(), null));
        var original = engine.GetTextBlocks(0);
        float last = BottomOf(original, "sostenida");

        Assert.Equal(1, engine.AddImage(new AddImageRequest(0, 72f / 595, (842f - 705) / 842, 0.5f, Jpeg(400, 200))).UndoDepth);
        var image = Assert.Single(engine.GetImages(0));
        Assert.Equal(2, engine.MoveImage(new MoveImageRequest(0, 0, image, image.X, image.Y, image.W * 1.2f, image.H * 1.2f)).UndoDepth);
        var text = engine.AddText(new AddTextRequest(0, 72f / 595, (842f - 660) / 842, 0.7f, "Nota agregada", 11, 0, 1));
        Assert.Equal(3, text.UndoDepth);
        float pushed = BottomOf(engine.GetTextBlocks(0), "sostenida");
        Assert.True(pushed > last + 0.1f);

        engine.UndoTextEdit(); // quita la nota
        Assert.DoesNotContain(engine.GetTextBlocks(0), b => b.Text.Contains("Nota", StringComparison.Ordinal));
        engine.UndoTextEdit(); // la imagen vuelve a su tamaño
        Assert.Equal(image.H, Assert.Single(engine.GetImages(0)).H, 3);
        engine.UndoTextEdit(); // se quita la imagen y el texto vuelve a su lugar
        Assert.Empty(engine.GetImages(0));
        Assert.Equal(last, BottomOf(engine.GetTextBlocks(0), "sostenida"), 3);
        Assert.False(engine.CanUndoTextEdit);

        // Lo deshecho queda así al guardar.
        saved = engine.SaveWithChanges();
        }
        using var check = new PdfEngine();
        check.Open(new OpenDocumentRequest(saved, null));
        Assert.Empty(check.GetImages(0));
    }

    [Fact]
    public void AddImage_IgnoresAPictureThatStartsAbove()
    {
        // Una ilustración grande que empieza más arriba y baja detrás del texto no cuenta como «lo de abajo».
        byte[] pdf = MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> /XObject << /Im1 6 0 R >> >> /Contents 4 0 R >>"),
            MiniPdf.Stream("", string.Join('\n',
                "q 480 0 0 660 60 100 cm /Im1 Do Q",
                "BT /F1 11 Tf 72 640 Td (Las ventas crecieron de forma sostenida.) Tj ET")),
            MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
            MiniPdf.Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8", new byte[] { 200 }),
        ]);
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, null));
        float last = BottomOf(engine.GetTextBlocks(0), "sostenida");
        var result = engine.AddImage(new AddImageRequest(0, 72f / 595, (842f - 705) / 842, 0.5f, Jpeg(400, 200)));
        Assert.False(result.NoRoom);
        Assert.False(result.Shrunk);
        Assert.Equal(2, engine.GetImages(0).Length);
        Assert.True(BottomOf(engine.GetTextBlocks(0), "sostenida") > last + 0.1f);
    }

    /// <summary>Abrir leyendo del disco (identificador de solo lectura) funciona igual que desde memoria, editar y guardar incluidos.</summary>
    [Fact]
    public void OpenFile_ReadsFromDisk_EditsAndSaves()
    {
        string path = Path.Combine(Path.GetTempPath(), $"thor-test-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, Paragraphs());
        try
        {
            byte[] saved;
            using (var engine = new PdfEngine())
            {
                var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                long length = RandomAccess.GetLength(handle);
                long raw = handle.DangerousGetHandle().ToInt64();
                handle.SetHandleAsInvalid(); // ahora es del motor (como el que duplica la ventana)
                var info = engine.OpenFile(new OpenFileHandleRequest(raw, length, null));
                Assert.Equal(1, info.PageCount);

                // Mientras está abierto, otro programa no puede modificarlo.
                Assert.ThrowsAny<IOException>(() => File.OpenWrite(path).Dispose());

                var blocks = engine.GetTextBlocks(0);
                engine.ReplaceTextBlock(new ReplaceTextRequest(0, 1, blocks[1].Text, "Texto nuevo desde el disco."));
                saved = engine.SaveWithChanges();
            }
            using var check = new PdfEngine();
            check.Open(new OpenDocumentRequest(saved, null));
            Assert.Contains(check.GetTextBlocks(0), b => b.Text == "Texto nuevo desde el disco.");
            File.OpenWrite(path).Dispose(); // al cerrar, el archivo queda libre
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Generar un documento nuevo (organizar) en memoria nativa: se abre bien y lleva la información agregada al final.</summary>
    [Fact]
    public void BuildDocument_FromDisk_OpensAndKeepsInfo()
    {
        string path = Path.Combine(Path.GetTempPath(), $"thor-test-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, Paragraphs());
        try
        {
            byte[] built;
            using (var engine = new PdfEngine())
            {
                var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                long length = RandomAccess.GetLength(handle);
                long raw = handle.DangerousGetHandle().ToInt64();
                handle.SetHandleAsInvalid();
                engine.OpenFile(new OpenFileHandleRequest(raw, length, null));
                built = engine.BuildDocument(new BuildDocumentRequest([new PagePick(0, 0, 1)]));
            }
            Assert.Contains("/Producer", System.Text.Encoding.Latin1.GetString(built[Math.Max(0, built.Length - 4096)..]), StringComparison.Ordinal);
            using var check = new PdfEngine();
            Assert.Equal(1, check.Open(new OpenDocumentRequest(built, null)).PageCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WrapWithBreaks_MarksNewParagraphsAfterEnter()
    {
        static double M(string s) => s.Length * 5.0;
        var lines = TextBlockBuilder.WrapWithBreaks("uno dos tres\n\ncuatro", 50, 0, M);
        Assert.Equal([("uno dos", false), ("tres", false), ("cuatro", true)], lines);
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
}
