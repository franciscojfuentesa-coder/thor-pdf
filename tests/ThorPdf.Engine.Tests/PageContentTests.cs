using System.IO;
using System.IO.Compression;
using System.Text;
using ThorPdf.Core.Conversion;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>Lo que el motor entrega de una página para convertirla: solo lo que se ve, y donde se ve.</summary>
public class PageContentTests
{
    /// <summary>Una hoja de 595 × 842 con ese contenido. La fuente F1 es Helvetica; la capa OC1 está apagada.</summary>
    private static byte[] Page(string content, string page = "", params byte[][] extra) => MiniPdf.Build(
    [
        MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R /OCProperties << /OCGs [6 0 R] /D << /OFF [6 0 R] /Order [6 0 R] >> >> >>"),
        MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
        MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> /Properties << /OC1 6 0 R >> " +
                    $"/XObject << /X1 7 0 R >> >> {page} >>"),
        MiniPdf.Stream("", content),
        MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
        MiniPdf.Obj("<< /Type /OCG /Name (Oculta) >>"),
        extra.Length > 0 ? extra[0] : MiniPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 10 10]", ""),
        .. extra.Skip(1),
    ]);

    private static string Text(int x, int y, string text, int size = 14) => $"BT /F1 {size} Tf {x} {y} Td ({text}) Tj ET\n";

    private static PageContent Read(byte[] pdf)
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, null));
        // Por el protocolo, como en la aplicación: lo que el motor entrega también tiene que pasar sus límites.
        return MessageCodec.DecodePageContent(MessageCodec.Encode(engine.GetPageContent(new ExtractTextRequest(0))));
    }

    private static string[] Words(PageContent page) => [.. page.Words.Select(w => w.Text)];

    [Fact]
    public void Words_HaveTheirPlace_FontAndColor()
    {
        var page = Read(Page("1 0 0 rg\n" + Text(72, 700, "Rojo aquí", 20)));
        Assert.Equal(["Rojo", "aquí"], Words(page));
        var word = page.Words[0];
        Assert.InRange(word.X0, 72, 75); // la letra empieza un poco después de su origen
        Assert.Equal((142, 20), (MathF.Round(word.Baseline), MathF.Round(word.Size)));
        Assert.Equal(0xFF0000, page.Styles[word.Style].Rgb);
        Assert.Contains("Helvetica", page.Styles[word.Style].Font, StringComparison.Ordinal);
        Assert.Equal(0, page.Covered);
    }

    /// <summary>Lo tapado, recortado, apagado, invisible o del color del papel no se entrega, venga como venga. Lo que está encima, sí.</summary>
    [Theory]
    [InlineData("rectángulo", "{0}0 g 60 690 300 30 re f\n")]
    [InlineData("rectángulo dado vuelta", "{0}q 1 0 0 -1 0 842 cm 0 g 60 122 300 30 re f Q\n")]
    [InlineData("forma irregular", "{0}0 g 60 690 m 360 690 l 380 730 l 200 760 l 50 730 l f\n")]
    [InlineData("curva", "{0}0 g 40 705 m 40 800 400 800 400 705 c 400 600 40 600 40 705 c f\n")]
    [InlineData("recorte", "q 60 100 200 200 re W n\n{0}Q\n")]
    [InlineData("capa apagada", "/OC /OC1 BDC\n{0}EMC\n")]
    [InlineData("invisible", "3 Tr\n{0}0 Tr\n")]
    [InlineData("blanco sobre blanco", "1 g\n{0}0 g\n")]
    [InlineData("del color de su fondo", "0.2 0.4 0.6 rg 60 690 300 30 re f\n{0}")]
    public void WhatIsNotSeen_IsNotDelivered(string how, string content)
    {
        string body = Text(72, 500, "Visible") + string.Format(System.Globalization.CultureInfo.InvariantCulture, content, Text(72, 700, "SECRETO 7731"));
        var page = Read(Page(body));
        var model = PageReader.Read(page, 0);
        var texts = PageModel.Walk(model.Blocks).OfType<ParagraphBlock>().Select(p => p.Text).ToList();
        Assert.True(texts.SequenceEqual(["Visible"]), $"{how}: {string.Join(" | ", texts)}");
        Assert.Equal(2, model.Covered);
        if (how != "invisible") Assert.DoesNotContain(page.Words, w => w.Text.Contains("SECRETO", StringComparison.Ordinal) || w.Text.Contains("7731", StringComparison.Ordinal));
    }

    [Fact]
    public void TextOverAShape_IsKept()
    {
        var page = Read(Page("0.9 g 60 690 300 30 re f 0 g\n" + Text(72, 700, "Encima") + "0.5 g 400 690 50 30 re f\n"));
        Assert.Equal(["Encima"], Words(page));
        Assert.Equal(2, page.Shapes.Count(s => s.Kind == ContentShapeKind.Fill));
    }

    /// <summary>Los navegadores escriben la página con el eje vertical invertido: los trazos llevan su propia transformación.</summary>
    [Fact]
    public void Shapes_FollowTheirTransformation()
    {
        var page = Read(Page("q 0.5 0 0 -0.5 0 842 cm 0 0 1 rg 100 200 300 100 re f Q\n" + Text(72, 100, "a")));
        var fill = Assert.Single(page.Shapes);
        Assert.Equal((50, 100, 200, 150, 0x0000FF), ((int)MathF.Round(fill.X0), (int)MathF.Round(fill.Y0), (int)MathF.Round(fill.X1), (int)MathF.Round(fill.Y1), fill.Rgb));
    }

    [Fact]
    public void ARotatedPage_IsReadAsItIsSeen()
    {
        var page = Read(Page("0 1 -1 0 595 0 cm\n" + Text(72, 500, "Apaisada"), "/Rotate 90"));
        Assert.Equal((842, 595), ((int)page.Width, (int)page.Height));
        var word = Assert.Single(page.Words);
        Assert.Equal(0, word.Angle); // va de lado en la hoja, y la hoja girada la deja derecha
        Assert.InRange(word.X0, 72, 75);
        Assert.InRange(word.Baseline, 94, 96);
    }

    /// <summary>El texto detrás de la foto de una página escaneada no está oculto: es lo que se lee en ella.</summary>
    [Fact]
    public void ScannedPage_KeepsItsRecognizedText()
    {
        byte[] image = MiniPdf.Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8", "\u0080\u00a0\u00c0\u00f0");
        var page = Read(Page("3 Tr " + Text(72, 700, "Texto reconocido") + "q 595 0 0 842 0 0 cm /X1 Do Q\n", "", image));
        Assert.Equal(["Texto", "reconocido"], Words(page));
        Assert.All(page.Words, w => Assert.True(w.Unseen));
        Assert.Equal(PageKind.Recognized, PageReader.KindOf(page));
    }

    /// <summary>Solo los vínculos a páginas web y correos; el resto (archivos, programas) no pasa a otro documento.</summary>
    [Fact]
    public void Links_OnlyToAddresses()
    {
        string Link(string uri, int y) => $"<< /Type /Annot /Subtype /Link /Rect [70 {y} 200 {y + 20}] /A << /S /URI /URI ({uri}) >> >>";
        var pdf = Page(Text(72, 700, "Sitio") + Text(72, 600, "Archivo") + Text(72, 500, "Programa"),
            $"/Annots [{Link("https://ejemplo.invalid/a", 695)} {Link("file:///C:/Windows/notepad.exe", 595)} {Link("javascript:alert(1)", 495)}]");
        var model = PageReader.Read(Read(pdf), 0);
        var runs = PageModel.Walk(model.Blocks).OfType<ParagraphBlock>().SelectMany(p => p.Runs).ToList();
        Assert.Equal(["https://ejemplo.invalid/a"], runs.Where(r => r.Link is not null).Select(r => r.Link));
    }

    // ---------------------------------------------------------------- Dibujar una parte

    private static byte[] Draw(byte[] pdf, RenderPartRequest request)
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, null));
        return engine.RenderPart(request)[MessageCodec.PageBitmapHeaderSize..];
    }

    private static uint At(byte[] pixels, int width, int x, int y) => BitConverter.ToUInt32(pixels, (y * width + x) * 4);

    [Fact]
    public void APart_IsWhatIsSeen_WithoutBackground_AndWithoutTextIfAsked()
    {
        byte[] pdf = Page("0 0 1 rg 100 642 100 100 re f 1 g\n" + Text(110, 690, "HOLA", 30));
        // De 100 a 200 puntos en los dos sentidos, con otro tanto a la derecha donde no hay nada.
        var request = new RenderPartRequest(0, 100 / 595f, 100 / 842f, 300 / 595f, 200 / 842f, 200, 100, WithText: false);
        byte[] without = Draw(pdf, request), with = Draw(pdf, request with { WithText = true });
        Assert.Equal(0xFF0000FFu, At(without, 200, 50, 50));
        Assert.Equal(0u, At(without, 200, 150, 50));
        Assert.All(Enumerable.Range(5, 90), x => Assert.Equal(0xFF0000FFu, At(without, 200, x, 45)));
        Assert.NotEqual(without, with);
    }

    /// <summary>Una foto tapada en parte se dibuja tapada: lo que hay debajo no vuelve al convertirla.</summary>
    [Fact]
    public void APart_DoesNotRecoverWhatIsCovered()
    {
        byte[] image = MiniPdf.Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8", "\u00ff\u0000\u0000");
        byte[] pdf = Page("q 200 0 0 200 100 542 cm /X1 Do Q\n0 g 100 542 100 200 re f\n", "", image);
        byte[] part = Draw(pdf, new RenderPartRequest(0, 100 / 595f, 100 / 842f, 300 / 595f, 300 / 842f, 100, 100, false));
        Assert.Equal(0xFF000000u, At(part, 100, 25, 50)); // tapada
        Assert.Equal(0xFFFF0000u, At(part, 100, 75, 50)); // a la vista
    }

    // ---------------------------------------------------------------- Hasta el archivo

    private sealed class Source(PdfEngine engine, int count) : IPageSource
    {
        public int PageCount => count;
        public Task<PageContent> ReadAsync(int page, CancellationToken ct) => Task.FromResult(engine.GetPageContent(new ExtractTextRequest(page)));
        public Task<PartImage> DrawAsync(RenderPartRequest r, CancellationToken ct) =>
            Task.FromResult(new PartImage(engine.RenderPart(r)[MessageCodec.PageBitmapHeaderSize..], r.PixelWidth, r.PixelHeight));
        public byte[]? Jpeg(PartImage image, int quality) => null;
        public bool HasFont(string family) => true;
    }

    /// <summary>De punta a punta, en las tres modalidades: en ninguna parte del archivo queda el texto que el PDF esconde.</summary>
    [Theory]
    [InlineData(WordMode.Editable)]
    [InlineData(WordMode.Balanced)]
    [InlineData(WordMode.Layout)]
    public async Task ToWord_NeverCarriesHiddenText(WordMode mode)
    {
        byte[] pdf = Page(Text(72, 760, "Informe a la vista") + Text(72, 700, "TAPADO7731") + "0 g 60 690 300 30 re f\n/OC /OC1 BDC\n" + Text(72, 600, "CAPA7731") + "EMC\n1 g\n" + Text(72, 500, "BLANCO7731") +
            "0 g\n" + Text(-500, 400, "FUERA7731"));
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, null));
        var result = await WordConversion.ConvertAsync(new Source(engine, 1), mode);
        using var zip = new ZipArchive(new MemoryStream(result.Docx));
        var all = new StringBuilder();
        foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal) || e.FullName.EndsWith(".rels", StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(entry.Open());
            all.Append(await reader.ReadToEndAsync());
        }
        Assert.Contains("Informe a la vista", all.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("7731", all.ToString(), StringComparison.Ordinal);
        Assert.True(result.Report.HiddenWords >= 3);
        Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith("docProps", StringComparison.Ordinal) || e.FullName.Contains("vba", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Lo que se quitó del PDF no vuelve en ninguna conversión: ni lo corregido (que el guardado incremental deja más atrás en el archivo), ni las páginas eliminadas,
    /// ni lo ocultado de forma permanente, ni lo que solo está en los datos del documento, los comentarios o los adjuntos.
    /// </summary>
    [Theory]
    [InlineData("corregido")]
    [InlineData("página eliminada")]
    [InlineData("ocultado")]
    [InlineData("limpiado")]
    [InlineData("datos del documento")]
    [InlineData("tapado con negro")]
    [InlineData("tapado con blanco")]
    [InlineData("tapado con una foto")]
    [InlineData("en blanco sobre blanco")]
    [InlineData("en una capa apagada")]
    [InlineData("fuera de la hoja")]
    public async Task NoConversion_RecoversWhatWasRemoved(string how)
    {
        byte[] pdf = Removed(how);
        using var engine = new PdfEngine();
        int pages = engine.Open(new OpenDocumentRequest(pdf, null)).PageCount;
        var source = new Source(engine, pages);
        var made = new List<(string Name, byte[] File)>
        {
            ("Texto", Encoding.UTF8.GetBytes((await TextConversion.ConvertAsync(source, n => $"Página {n}")).Text)),
            ("PowerPoint", (await SlideConversion.ConvertAsync(source)).Pptx),
        };
        foreach (var mode in Enum.GetValues<WordMode>()) made.Add(("Word " + mode, (await WordConversion.ConvertAsync(source, mode)).Docx));
        foreach (var mode in new[] { SheetMode.Pages, SheetMode.Picture }) made.Add(("Excel " + mode, (await SheetConversion.ConvertAsync(source, mode, NumberRegion.Chile)).Xlsx));

        foreach (var (name, file) in made)
        {
            string all = name == "Texto" ? Encoding.UTF8.GetString(file) : Everything(file);
            // «Conservar la hoja» es una imagen de lo que se ve: no lleva texto.
            Assert.True(name == "Excel Picture" || all.Contains("visible", StringComparison.Ordinal), $"{name}: falta el texto que sí se ve.");
            Assert.False(all.Contains("7731", StringComparison.Ordinal), $"{name}: volvió algo {how}.");
        }
    }

    private static string Everything(byte[] package)
    {
        using var zip = new ZipArchive(new MemoryStream(package));
        var all = new StringBuilder();
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open(), Encoding.Latin1);
            all.Append(entry.FullName).Append(reader.ReadToEnd());
        }
        return all.ToString();
    }

    /// <summary>Dos páginas: «7731» está en un párrafo de la primera, en el autor, en una nota y en un adjunto. Se quita como lo haría una persona.</summary>
    private static byte[] Removed(string how)
    {
        static byte[] Sheet(int contents, string annots = "") => MiniPdf.Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents {contents} 0 R /Resources << /Font << /F1 7 0 R >> /Properties << /OC1 12 0 R >> >> {annots} >>");
        string line = Text(72, 600, "Dato reservado 7731");
        string secret = how switch
        {
            "datos del documento" => "",
            "tapado con negro" => line + "0 g 60 590 300 30 re f 0 g\n",
            "tapado con blanco" => line + "1 g 60 590 300 30 re f 0 g\n",
            "tapado con una foto" => line + "q 300 0 0 30 60 590 cm BI /W 2 /H 1 /CS /G /BPC 8 /F /AHx ID 40C0> EI Q\n",
            "en blanco sobre blanco" => "1 g\n" + line + "0 g\n",
            "en una capa apagada" => "/OC /OC1 BDC\n" + line + "EMC\n",
            "fuera de la hoja" => Text(-400, 600, "Dato reservado 7731"),
            _ => line,
        };
        byte[] pdf = MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R /Names << /EmbeddedFiles << /Names [(clave7731.txt) 9 0 R] >> >> /OCProperties << /OCGs [12 0 R] /D << /OFF [12 0 R] /Order [12 0 R] >> >> >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R 5 0 R] /Count 2 >>"),
            Sheet(4, "/Annots [8 0 R]"),
            MiniPdf.Stream("", Text(72, 760, "Primera hoja visible") + secret),
            Sheet(6),
            MiniPdf.Stream("", Text(72, 760, "Segunda hoja visible")),
            MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"),
            MiniPdf.Obj("<< /Type /Annot /Subtype /Text /Rect [500 780 520 800] /Contents (Nota 7731) /T (Autor 7731) /F 4 >>"),
            MiniPdf.Obj("<< /Type /Filespec /F (clave7731.txt) /EF << /F 10 0 R >> >>"),
            MiniPdf.Stream("/Type /EmbeddedFile", "7731"),
            MiniPdf.Obj("<< /Title (Título 7731) /Author (Autor 7731) >>"),
            MiniPdf.Obj("<< /Type /OCG /Name (Oculta) >>"),
        ], " /Info 11 0 R");
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, null));
        switch (how)
        {
            case "corregido":
                var blocks = engine.GetTextBlocks(0);
                int at = Array.FindIndex(blocks, b => b.Text.Contains("7731", StringComparison.Ordinal));
                engine.ReplaceTextBlock(new ReplaceTextRequest(0, at, blocks[at].Text, "Dato general"));
                byte[] saved = engine.SaveWithChanges();
                Assert.Contains("Dato reservado 7731", Encoding.Latin1.GetString(saved), StringComparison.Ordinal); // sigue más atrás en el archivo: por eso importa
                return saved;
            case "página eliminada":
                return engine.BuildDocument(new BuildDocumentRequest([new PagePick(0, 1, 0)]));
            case "ocultado":
                return engine.Redact(new RedactRequest([new RedactArea(0, 0.05f, 0.25f, 0.95f, 0.32f)])).Pdf;
            case "limpiado":
                var block = engine.GetTextBlocks(0);
                int one = Array.FindIndex(block, b => b.Text.Contains("7731", StringComparison.Ordinal));
                engine.ReplaceTextBlock(new ReplaceTextRequest(0, one, block[one].Text, "Dato general"));
                byte[] clean = engine.Sanitize(new SanitizeRequest(RemoveComments: true, KeepOutline: false)).Pdf;
                Assert.DoesNotContain("7731", Encoding.Latin1.GetString(clean), StringComparison.Ordinal);
                return clean;
            default:
                return pdf;
        }
    }

    [Fact]
    public async Task ToWord_CanBeCancelled_AndRefusesAScanWithoutText()
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(Page("0 0 1 rg 100 100 200 200 re f\n"), null));
        await Assert.ThrowsAsync<NoTextException>(() => WordConversion.ConvertAsync(new Source(engine, 1), WordMode.Balanced));
        var picture = await WordConversion.ConvertAsync(new Source(engine, 1), WordMode.Layout);
        Assert.Equal([1], picture.Report.PicturePages);
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WordConversion.ConvertAsync(new Source(engine, 1), WordMode.Layout, ct: stop.Token));
    }
}
