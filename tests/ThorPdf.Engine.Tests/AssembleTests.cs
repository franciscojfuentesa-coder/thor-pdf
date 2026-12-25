using System.Text;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pages;
using ThorPdf.Core.Pdf;
using ThorPdf.Worker;
using Xunit;
using static ThorPdf.Engine.Tests.MiniPdf;

namespace ThorPdf.Engine.Tests;

/// <summary>Armar documentos nuevos: páginas en blanco y duplicadas, dos documentos intercalados, recortes y cambios de tamaño.</summary>
public sealed class AssembleTests
{
    /// <summary>
    /// Una página que se ve de 200 × 300: esquina de arriba a la izquierda roja, de arriba a la derecha verde y de abajo a la izquierda azul. Fuera de su borde
    /// visible todo es negro: no debe aparecer nunca.
    /// </summary>
    private static byte[] Corners(int rotate = 0) => Build(
    [
        Obj("<< /Type /Catalog /Pages 2 0 R >>"),
        Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 /MediaBox [0 0 240 340] >>"),
        Obj($"<< /Type /Page /Parent 2 0 R /CropBox [20 20 220 320] /TrimBox [30 30 210 310] /Rotate {rotate} /Contents 4 0 R /Resources << >> /Annots [5 0 R 6 0 R] >>"),
        Stream("", "0 g 0 0 240 340 re f 1 g 20 20 200 300 re f 1 0 0 rg 20 270 50 50 re f 0 1 0 rg 170 270 50 50 re f 0 0 1 rg 20 20 50 50 re f"),
        Obj("<< /Type /Annot /Subtype /Highlight /Rect [100 100 140 120] /QuadPoints [100 120 140 120 100 100 140 100] /C [1 1 0] /F 4 >>"),
        Obj("<< /Type /Annot /Subtype /Ink /Rect [90 150 150 190] /InkList [[100 160 120 180 140 160] [100 170 110 175]] /C [1 0 1] /F 4 >>"),
    ]);

    private static byte[] Make(byte[] pdf, params PagePick[] picks)
    {
        using var e = new PdfEngine();
        e.Open(new OpenDocumentRequest(pdf, null));
        return e.BuildDocument(new BuildDocumentRequest(picks));
    }

    private static PageSize[] Sizes(byte[] pdf)
    {
        using var e = new PdfEngine();
        return e.Open(new OpenDocumentRequest(pdf, null)).Pages;
    }

    /// <summary>El color que se ve en cada punto (partes de la página, desde arriba a la izquierda): r, v, a, blanco «.», negro «#» u otro «?».</summary>
    private static string Look(byte[] pdf, int page, params (double X, double Y)[] at)
    {
        using var e = new PdfEngine();
        var size = e.Open(new OpenDocumentRequest(pdf, null)).Pages[page];
        int w = (int)Math.Round(size.WidthPt), h = (int)Math.Round(size.HeightPt);
        var image = Render(e, new RenderPageRequest(page, w, h, 0));
        return string.Concat(at.Select(p =>
        {
            int i = image.Offset + ((int)(p.Y * h) * w + (int)(p.X * w)) * 4;
            return (image.Pixels[i + 2] > 200, image.Pixels[i + 1] > 200, image.Pixels[i] > 200) switch
            {
                (true, false, false) => 'r', (false, true, false) => 'v', (false, false, true) => 'a',
                (true, true, true) => '.', (false, false, false) => '#', _ => '?',
            };
        }));
    }

    private static AnnotationInfo[] Comments(byte[] pdf)
    {
        using var e = new PdfEngine();
        e.Open(new OpenDocumentRequest(pdf, null));
        return e.ListPageAnnotations(0).Items;
    }

    private static PageBitmap Render(PdfEngine e, RenderPageRequest request) => MessageCodec.DecodePageBitmap(e.RenderToPayload(request), request);

    private static readonly (double, double)[] s_corners = [(0.05, 0.05), (0.95, 0.05), (0.05, 0.95), (0.95, 0.95)];

    [Fact]
    public void BlankPages_GoWhereAsked_WithTheirSize()
    {
        byte[] built = Make(TestDocument.Build(2), PagePick.Blank(612, 936), new(0, 0, 0), PagePick.Blank(300, 200) with { QuarterTurns = 1 }, new(0, 1, 0));
        Assert.Equal([new PageSize(612, 936), new PageSize(595, 842), new PageSize(200, 300), new PageSize(595, 842)], Sizes(built));
        Assert.Equal("....", Look(built, 0, s_corners));
        Assert.Equal("....", Look(built, 2, s_corners));
        QpdfDump.Uncompressed(built, strict: true);
    }

    [Fact]
    public void ADuplicatedPage_SharesNothingThatCanBeChanged()
    {
        // Con una nota y un resaltado en la página 1, y la página 2 sin nada: los dos caminos de copia.
        byte[] source;
        using (var e = new PdfEngine())
        {
            e.Open(new OpenDocumentRequest(TestDocument.Build(2), null));
            e.AddNote(new AddNoteRequest(0, 0.5f, 0.5f, 0xFFE600, "Original"));
            source = e.SaveWithChanges();
        }
        byte[] built = Make(source, new(0, 0, 0), new(0, 0, 0), new(0, 1, 0), new(0, 1, 0));

        byte[] changed;
        using (var e = new PdfEngine())
        {
            e.Open(new OpenDocumentRequest(built, null));
            var first = Assert.Single(e.ListPageAnnotations(0).Items);
            Assert.Equal("Original", Assert.Single(e.ListPageAnnotations(1).Items).Contents);
            e.EditAnnotation(new EditAnnotationRequest(0, first.Index, first.Subtype, first.Check, "Cambiada"));
            var block = e.GetTextBlocks(2)[0];
            e.ReplaceTextBlock(new ReplaceTextRequest(2, block.Id, block.Text, "Titulo cambiado"));
            changed = e.SaveWithChanges();
        }
        using var again = new PdfEngine();
        again.Open(new OpenDocumentRequest(changed, null));
        Assert.Equal(["Cambiada", "Original"], [.. Enumerable.Range(0, 2).Select(p => again.ListPageAnnotations(p).Items.Single().Contents)]);
        Assert.Contains("Titulo cambiado", again.ExtractText(new ExtractTextRequest(2)).Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Titulo cambiado", again.ExtractText(new ExtractTextRequest(3)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoDocuments_Interleaved_KeepTheOrder_AndCopyTheirResourcesOnce()
    {
        byte[] fronts = TestDocument.Build(6), backs = SharedPhoto(5);
        byte[] built;
        using (var e = new PdfEngine())
        {
            e.Open(new OpenDocumentRequest(fronts, null));
            var second = e.LoadSource(new OpenDocumentRequest(backs, null));
            built = e.BuildDocument(new BuildDocumentRequest(Interleave.Plan(6, second.SourceId, 5, reversed: true)));
        }

        using var check = new PdfEngine();
        var info = check.Open(new OpenDocumentRequest(built, null));
        Assert.Equal(11, info.PageCount);
        string[] texts = [.. Enumerable.Range(0, 11).Select(p => check.ExtractText(new ExtractTextRequest(p)).Text)];
        for (int i = 0; i < 6; i++) Assert.Contains($"pagina {i + 1} de 6", texts[Math.Min(i * 2, 10)], StringComparison.Ordinal);
        for (int i = 0; i < 5; i++) Assert.Contains($"Reverso {5 - i}", texts[i * 2 + 1], StringComparison.Ordinal);
        // La foto que comparten los cinco reversos sigue estando una sola vez.
        Assert.InRange(built.Length, 60_000, fronts.Length + backs.Length + 20_000);
    }

    /// <summary>Páginas que comparten una imagen de 60 KB que no se puede comprimir.</summary>
    private static byte[] SharedPhoto(int pages)
    {
        var noise = new byte[60_000];
        new Random(7).NextBytes(noise);
        var objects = new List<byte[]>
        {
            Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            Obj($"<< /Type /Pages /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(i => $"{5 + i * 2} 0 R"))}] /Count {pages} >>"),
            Stream("/Type /XObject /Subtype /Image /Width 200 /Height 100 /BitsPerComponent 8 /ColorSpace /DeviceRGB", noise),
            Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
        };
        for (int i = 0; i < pages; i++)
        {
            objects.Add(Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 400] /Resources << /XObject << /Im 3 0 R >> /Font << /F 4 0 R >> >> /Contents {6 + i * 2} 0 R >>"));
            objects.Add(Stream("", $"q 200 0 0 100 50 50 cm /Im Do Q BT /F 14 Tf 50 300 Td (Reverso {i + 1}) Tj ET"));
        }
        return Build(objects);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Cropping_CutsTheSidesAsTheyAreSeen_AlsoOnTurnedPages(int turns)
    {
        byte[] page = Corners(turns * 90);
        bool sideways = turns % 2 == 1;
        // Sin la mitad de la izquierda: quedan las dos esquinas de la derecha.
        byte[] built = Make(page, new PagePick(0, 0, 0, new PageShape(0.5f, 0, 0, 0)));
        Assert.Equal(sideways ? new PageSize(150, 200) : new PageSize(100, 300), Sizes(built)[0]);
        string whole = Look(page, 0, s_corners), cut = Look(built, 0, s_corners);
        Assert.Equal((whole[1], whole[3]), (cut[1], cut[3]));
        Assert.Equal("..", $"{cut[0]}{cut[2]}");

        // Sin el quinto de arriba.
        byte[] lower = Make(page, new PagePick(0, 0, 0, new PageShape(0, 0.2f, 0, 0)));
        Assert.Equal(sideways ? new PageSize(300, 160) : new PageSize(200, 240), Sizes(lower)[0]);
        cut = Look(lower, 0, s_corners);
        Assert.Equal((whole[2], whole[3]), (cut[2], cut[3]));
    }

    /// <summary>Recortar es solo lo visible: por eso THOR no lo presenta como una forma de borrar datos.</summary>
    [Fact]
    public void Cropping_KeepsTheContentInside()
    {
        byte[] built = Make(TestDocument.Build(1), new PagePick(0, 0, 0, new PageShape(0, 0.3f, 0, 0)));
        Assert.Contains("Informe de prueba", Encoding.Latin1.GetString(QpdfDump.Uncompressed(built)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AnotherPaper_WithoutScaling_CentersThePage_AndShowsNothingHidden(int turns)
    {
        byte[] page = Corners(turns * 90);
        bool sideways = turns % 2 == 1;
        var (w, h) = sideways ? (500f, 400f) : (400f, 500f); // 100 puntos más por lado
        byte[] built = Make(page, new PagePick(0, 0, 0, new PageShape(0, 0, 0, 0, w, h)));
        Assert.Equal(new PageSize(w, h), Sizes(built)[0]);
        // Lo que en el original quedaba fuera del borde (negro) sigue sin verse.
        Assert.Equal("....", Look(built, 0, s_corners));
        Assert.Equal("....", Look(built, 0, (100 / w - 0.02, 0.5), (1 - 100 / w + 0.02, 0.5), (0.5, 100 / h - 0.02), (0.5, 1 - 100 / h + 0.02)));
        Assert.Equal(Look(page, 0, s_corners), Look(built, 0, (110 / w, 110 / h), (1 - 110 / w, 110 / h), (110 / w, 1 - 110 / h), (1 - 110 / w, 1 - 110 / h)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AnotherPaper_Scaling_FillsIt_WithTheAnnotations(int turns)
    {
        byte[] page = Corners(turns * 90);
        var (w, h) = turns % 2 == 1 ? (600f, 400f) : (400f, 600f); // justo el doble
        byte[] built = Make(page, new PagePick(0, 0, 0, new PageShape(0, 0, 0, 0, w, h, Scale: true)));
        Assert.Equal(new PageSize(w, h), Sizes(built)[0]);
        Assert.Equal(Look(page, 0, s_corners), Look(built, 0, s_corners));

        var before = Comments(page);
        var after = Comments(built);
        Assert.Equal(before.Length, after.Length);
        foreach (var (a, b) in before.Zip(after))
        {
            Assert.Equal(a.Bounds.X, b.Bounds.X, 0.005f);
            Assert.Equal(a.Bounds.Y, b.Bounds.Y, 0.005f);
            Assert.Equal(a.Bounds.Width, b.Bounds.Width, 0.005f);
        }
        // Los puntos de los resaltados y de los trazos también: (100, 120) está a 80 y 100 del borde, así que pasa a 160 y 200.
        string plain = Encoding.Latin1.GetString(QpdfDump.Uncompressed(built, strict: true));
        Assert.Matches(@"/QuadPoints \[\s*160(\.0+)?\s+200", plain);
        Assert.Matches(@"/InkList \[\s*\[\s*160(\.0+)?\s+280", plain);
        Assert.Matches(@"/TrimBox \[\s*0\s+0\s+\d+\s+\d+", plain);
    }

    [Fact]
    public void ADifferentProportion_KeepsTheContentWhole_AndCentered()
    {
        byte[] built = Make(Corners(), new PagePick(0, 0, 0, new PageShape(0, 0, 0, 0, 600, 600, Scale: true)));
        // 200 × 300 en 600 × 600: escala 2 y 100 puntos libres a cada lado.
        Assert.Equal("r v a ...".Replace(" ", "", StringComparison.Ordinal), Look(built, 0, (0.2, 0.05), (0.8, 0.05), (0.2, 0.95), (0.8, 0.95), (0.05, 0.5), (0.95, 0.5)));
    }

    [Fact]
    public void ShapeAndTurn_GoTogether()
    {
        // Primero el recorte (la mitad de la izquierda) y después el giro a la derecha.
        byte[] built = Make(Corners(), new PagePick(0, 0, 1, new PageShape(0, 0, 0.5f, 0)));
        Assert.Equal(new PageSize(300, 100), Sizes(built)[0]);
        Assert.Equal("ar..", Look(built, 0, (0.05, 0.3), (0.95, 0.3), (0.05, 0.9), (0.95, 0.9)));
    }

    [Fact]
    public void AnEmptyPage_CanChangeItsSize()
    {
        byte[] empty = Build([Obj("<< /Type /Catalog /Pages 2 0 R >>"), Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"), Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] >>")]);
        Assert.Equal(new PageSize(612, 792), Sizes(Make(empty, new PagePick(0, 0, 0, new PageShape(0, 0, 0, 0, 612, 792, Scale: true))))[0]);
    }

    /// <summary>
    /// Se inserta un PDF, se intenta con uno que su autor no deja reorganizar y se inserta un tercero. Antes el segundo soltaba a todos y el tercero
    /// tomaba el número del primero: el documento nuevo llevaba páginas de otro archivo, sin aviso.
    /// </summary>
    [Fact]
    public void ARejectedDocument_DoesNotChangeWhichPagesAreUsed()
    {
        byte[] locked;
        using (var e = new PdfEngine())
        {
            e.Open(new OpenDocumentRequest(TestDocument.Build(1), null));
            locked = e.Protect(new ProtectRequest("", "autor", true, true, false, false, false, false));
        }
        byte[] first = Make(SharedPhoto(3), new(0, 0, 0), new(0, 1, 0)), third = Make(SharedPhoto(3), new PagePick(0, 2, 0));
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(TestDocument.Build(1), null));
        Assert.Equal(1, engine.LoadSource(new OpenDocumentRequest(first, null)).SourceId);
        Assert.Equal(WorkerErrorCode.AssemblyNotAllowed, Assert.Throws<EngineException>(() => engine.LoadSource(new OpenDocumentRequest(locked, null))).Code);
        Assert.Equal(2, engine.LoadSource(new OpenDocumentRequest(third, null)).SourceId);

        var request = new BuildDocumentRequest([new(1, 1, 0), new(2, 0, 0)], KeepSources: true);
        byte[] built = engine.BuildDocument(request);
        Assert.NotEmpty(engine.BuildDocument(request)); // siguen ahí para reintentar
        engine.ReleaseSources();
        Assert.Throws<EngineException>(() => engine.BuildDocument(request));
        engine.Open(new OpenDocumentRequest(built, null));
        Assert.Contains("Reverso 2", engine.ExtractText(new ExtractTextRequest(0)).Text, StringComparison.Ordinal);
        Assert.Contains("Reverso 3", engine.ExtractText(new ExtractTextRequest(1)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void BlankPages_AreNotLookedForInTheDocuments()
    {
        using var e = new PdfEngine();
        e.Open(new OpenDocumentRequest(TestDocument.Build(1), null));
        Assert.Equal(new DocumentLosses(), e.InspectLosses(new BuildDocumentRequest([PagePick.Blank(100, 100), new(0, 0, 0)])));
    }
}
