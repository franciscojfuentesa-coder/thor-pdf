using System.Diagnostics;
using System.Text;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using ThorPdf.Worker;
using Xunit;
using static ThorPdf.Engine.Tests.MiniPdf;

namespace ThorPdf.Engine.Tests;

/// <summary>Cambiar el color de una nota, resolver varios comentarios de una vez y ocultarlos en pantalla.</summary>
public class CommentBatchTests
{
    private const string When = "D:20261224210000-03'00'", Later = "D:20261225090000-03'00'";

    private static byte[] Blank(int pages, Func<int, string>? annots = null, int rotate = 0)
    {
        var objects = new List<byte[]>
        {
            Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            Obj($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(i => $"{3 + i} 0 R"))}] >>"),
        };
        for (int i = 0; i < pages; i++) objects.Add(Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Rotate {rotate} {annots?.Invoke(i)} >>"));
        return Build(objects);
    }

    private static PdfEngine Open(byte[] pdf)
    {
        var e = new PdfEngine();
        e.Open(new OpenDocumentRequest(pdf, null));
        return e;
    }

    private static AnnotationInfo[] List(PdfEngine e, int page = 0) => e.ListPageAnnotations(page).Items;

    private static void Note(PdfEngine e, int page, string text, float x = 0.5f) => e.AddNote(new AddNoteRequest(page, x, 0.5f, 0xFFD400, text, "Ana", text, When));

    private static CommentRef Ref(AnnotationInfo a) => new(a.PageIndex, a.Index, a.Subtype, a.Check);

    private static byte[] Picture(PdfEngine e, CommentView view, int page = 0) =>
        e.RenderToPayload(new RenderPageRequest(page, 595, 842, 0, ReadingMode.Original, view)).AsSpan(MessageCodec.PageBitmapHeaderSize, 595 * 842 * 4).ToArray();

    private static bool Shows(byte[] picture, uint rgb)
    {
        for (int i = 0; i < picture.Length; i += 4)
        {
            if (picture[i] == (byte)rgb && picture[i + 1] == (byte)(rgb >> 8) && picture[i + 2] == (byte)(rgb >> 16)) return true;
        }
        return false;
    }

    [Fact]
    public void Color_ChangesOnlyTheColor_AndSurvivesUndoSaveAndReopen()
    {
        byte[] saved;
        AnnotationInfo[] changed;
        using (var e = Open(Blank(1)))
        {
            Note(e, 0, "Revisar «ñandú»");
            var note = List(e)[0];
            e.AddReply(new AddReplyRequest(0, 0, 1, note.Check, "Respuesta", "", new AnnotationMark("Luis", When, "r")));
            e.AddReply(new AddReplyRequest(0, 0, 1, note.Check, "Completado", "Completed", new AnnotationMark("Luis", When, "s")));
            var before = List(e);
            byte[] picture = Picture(e, CommentView.Threads);
            Assert.True(Shows(picture, 0xFFD400));

            e.RecolorAnnotation(new RecolorAnnotationRequest(0, 0, 1, note.Check, 0x2E9BF0, Later));
            changed = List(e);
            Assert.Equal(before[0] with { Rgb = 0x2E9BF0, Modified = Later }, changed[0]); // autor, texto, fechas y lugar, iguales
            Assert.Equal(before[1..], changed[1..]);
            Assert.True(Shows(Picture(e, CommentView.Threads), 0x2E9BF0));
            Assert.False(Shows(Picture(e, CommentView.Threads), 0xFFD400));

            Assert.Equal(0, e.UndoAnnotation());
            Assert.Equal(before, List(e));
            Assert.True(picture.AsSpan().SequenceEqual(Picture(e, CommentView.Threads)));
            e.RecolorAnnotation(new RecolorAnnotationRequest(0, 0, 1, note.Check, 0x2E9BF0, Later));
            Assert.Equal(changed, List(e)); // rehacer es repetir el pedido
            saved = e.SaveWithChanges();
        }
        using var again = Open(saved);
        Assert.Equal(changed, List(again));
        Assert.True(Shows(Picture(again, CommentView.AsInFile), 0x2E9BF0));
        Assert.Contains("/C [", Encoding.Latin1.GetString(QpdfDump.Uncompressed(saved)).Replace("/C[", "/C [", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void Color_IsNotChanged_WhenItCouldNotBeUndone()
    {
        const string Foreign = "/AP << /N 5 0 R >>";
        byte[] pdf = Build([Obj("<< /Type /Catalog /Pages 2 0 R >>"), Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Annots [4 0 R 6 0 R 7 0 R 8 0 R 9 0 R] >>"),
            Obj($"<< /Type /Annot /Subtype /Text /Rect [10 700 30 720] /Contents (Otro programa) /C [1 0 0] {Foreign} >>"),
            Stream("/Type /XObject /Subtype /Form /BBox [0 0 20 20] /Resources << /ExtGState << /R0 << /ca 0.5 >> >> >>", "/R0 gs 1 0 0 rg 0 0 20 20 re f"),
            Obj("<< /Type /Annot /Subtype /Text /Rect [50 700 70 720] /Contents (Solo lectura) /C [1 0 0] /F 92 >>"),
            Obj("<< /Type /Annot /Subtype /Text /Rect [90 700 110 720] /Contents (Contenido bloqueado) /C [1 0 0] /F 540 >>"),
            Obj("<< /Type /Annot /Subtype /Square /Rect [130 700 150 720] /Contents (Rect) /C [1 0 0] >>"),
            Obj("<< /Type /Annot /Subtype /Text /Rect [170 700 190 720] /Contents (Sin dibujo) /T (Eva) >>")]);
        using var e = Open(pdf);
        _ = Picture(e, CommentView.Threads);
        var before = List(e);
        for (int i = 0; i < 4; i++)
        {
            var a = before[i];
            Assert.Equal(WorkerErrorCode.InvalidRequest, Assert.Throws<EngineException>(() => e.RecolorAnnotation(new RecolorAnnotationRequest(0, i, a.Subtype, a.Check, 0x00AA00))).Code);
        }
        Assert.Throws<EngineException>(() => e.RecolorAnnotation(new RecolorAnnotationRequest(0, 4, 1, before[4].Check + 1, 0x00AA00)));
        Assert.Equal(before, List(e));
        Assert.Throws<EngineException>(() => e.UndoAnnotation());
        e.RecolorAnnotation(new RecolorAnnotationRequest(0, 4, 1, before[4].Check, 0x00AA00));
        Assert.Equal((0x00AA00, "Eva", "Sin dibujo"), (List(e)[4].Rgb, List(e)[4].Author, List(e)[4].Contents));
    }

    [Fact]
    public void SeveralStates_AreOneOperation()
    {
        byte[] saved;
        using (var e = Open(Blank(3)))
        {
            foreach (int page in new[] { 0, 1, 2 }) for (int k = 0; k < 3; k++) Note(e, page, $"Nota {page}-{k}", 0.1f + k * 0.2f);
            var all = e.ListAnnotations().Items;
            e.AddReply(new AddReplyRequest(1, 1, 1, all[4].Check, "Aceptado", "Accepted", new AnnotationMark("Ana", When, "x")));
            var before = e.ListAnnotations().Items;
            var mark = new AnnotationMark("Ana", Later, "lote");
            var chosen = new[] { all[0], all[2], all[4], all[8] };
            e.SetStates(new SetStatesRequest([.. chosen.Select(Ref)], "Completado por Ana", "Completed", mark));
            var trees = Enumerable.Range(0, 3).SelectMany(p => CommentTree.Build(List(e, p))).ToList();
            Assert.Equal(chosen.Select(c => c.Contents), trees.Where(t => t.Root.IsResolved).Select(t => t.Root.Info.Contents));
            Assert.Equal(["Accepted", "Completed"], trees[4].Root.History.Select(h => h.State)); // responde a su estado anterior
            Assert.Equal(0, e.UndoAnnotation()); // todos de una vez
            Assert.Equal(before, e.ListAnnotations().Items);
            e.SetStates(new SetStatesRequest([.. chosen.Select(Ref)], "Completado por Ana", "Completed", mark));
            saved = e.SaveWithChanges();
        }
        using var again = Open(saved);
        Assert.Equal(4, Enumerable.Range(0, 3).SelectMany(p => CommentTree.Build(List(again, p))).Count(t => t.Root.IsResolved));
    }

    [Fact]
    public void SeveralStates_AllOrNothing()
    {
        // En la página 2, un comentario de solo lectura.
        using var e = Open(Blank(2, i => i == 1 ? "/Annots [<< /Type /Annot /Subtype /Text /Rect [10 10 30 30] /Contents (Fija) /F 92 >>]" : ""));
        Note(e, 0, "Libre");
        var before = e.ListAnnotations().Items;
        var both = before.Select(Ref).ToArray();
        Assert.Equal(WorkerErrorCode.InvalidRequest, Assert.Throws<EngineException>(() => e.SetStates(new SetStatesRequest(both, "Completado", "Completed"))).Code);
        Assert.Equal(before, e.ListAnnotations().Items);
        both[1] = both[0] with { Index = 7 };
        Assert.Throws<EngineException>(() => e.SetStates(new SetStatesRequest(both, "Completado", "Completed")));
        both[1] = both[0] with { Check = 1 };
        Assert.Throws<EngineException>(() => e.SetStates(new SetStatesRequest([both[1]], "Completado", "Completed")));
        Assert.Equal(before, e.ListAnnotations().Items);
        e.UndoAnnotation(); // lo último que se hizo sigue siendo la nota
        Assert.Single(e.ListAnnotations().Items);
    }

    /// <summary>
    /// El dibujo de una nota parte del origen: hecho en coordenadas de la página, MuPDF (y SumatraPDF, que lo usa) no lo mostraba en las
    /// páginas giradas. En pantalla el ícono queda donde se puso, también después de moverlo.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void TheIcon_IsDrawnFromTheOrigin_OnRotatedPages(int rotate)
    {
        byte[] saved;
        using (var e = Open(Blank(1, rotate: rotate)))
        {
            Note(e, 0, "Girada", 0.25f);
            var note = List(e)[0];
            e.MoveAnnotation(new MoveAnnotationRequest(0, 0, 1, 0.6f, 0.3f, 0.6f + note.Bounds.Width, 0.3f + note.Bounds.Height));
            saved = e.SaveWithChanges();
        }
        if (Environment.GetEnvironmentVariable("THOR_MUESTRAS") is { Length: > 0 } folder) File.WriteAllBytes(Path.Combine(folder, $"nota-girada-{rotate}.pdf"), saved);
        string text = Encoding.Latin1.GetString(saved);
        Assert.Matches(@"/BBox\s*\[\s*0 0 20 20\s*\]", text);
        using var again = Open(saved);
        var info = List(again)[0];
        Assert.Equal(0xFFD400, info.Rgb);
        var (w, h) = rotate % 180 == 0 ? (595, 842) : (842, 595);
        byte[] image = again.RenderToPayload(new RenderPageRequest(0, w, h, 0));
        const int start = MessageCodec.PageBitmapHeaderSize;
        int left = w, top = h, right = 0, bottom = 0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int at = start + (y * w + x) * 4;
                if (image[at] > 60 || image[at + 2] < 200) continue; // amarillo: poco azul, mucho rojo
                (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
            }
        }
        Assert.True(right > left, "El ícono no se ve.");
        Assert.InRange(right - left, 12, 21);
        Assert.InRange(left, w * 0.6 - 24, w * 0.6 + 24);
        Assert.InRange(top, h * 0.3 - 24, h * 0.3 + 24);
    }

    [Fact]
    public void AThousandComments_AreResolvedQuickly()
    {
        using var e = Open(Blank(20, i => "/Annots [" + string.Join(' ', Enumerable.Range(0, 50).Select(k => $"<< /Type /Annot /Subtype /Text /Rect [{10 + k * 10} 10 {30 + k * 10} 30] /Contents (N{i}-{k}) >>")) + "]"));
        var all = e.ListAnnotations().Items;
        Assert.Equal(1000, all.Length);
        var clock = Stopwatch.StartNew();
        e.SetStates(new SetStatesRequest([.. all.Select(Ref)], "Completado", "Completed"));
        double set = clock.Elapsed.TotalSeconds;
        Assert.Equal(1000, e.ListAnnotations().Items.Count(a => a.State == "Completed"));
        clock.Restart();
        e.UndoAnnotation();
        Assert.True(set < 15 && clock.Elapsed.TotalSeconds < 15, $"Resolver mil: {set:0.0} s; deshacer: {clock.Elapsed.TotalSeconds:0.0} s");
        Assert.Equal(all, e.ListAnnotations().Items);
    }

    [Fact]
    public void HiddenComments_AreOnlyHiddenOnScreen_AndFieldsStay()
    {
        byte[] form = Build([Obj("<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [4 0 R] /DA (/Helv 12 Tf 0 g) >> >>"), Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Annots [4 0 R] >>"),
            Obj("<< /Type /Annot /Subtype /Widget /FT /Tx /T (nombre) /V (Ana) /Rect [100 600 300 630] /MK << /BC [0 0 1] >> /AP << /N 5 0 R >> /F 4 >>"),
            Stream("/Type /XObject /Subtype /Form /BBox [0 0 200 30]", "0 0 1 rg 0 0 200 30 re f")]);
        byte[] clean, saved;
        AnnotationInfo[] before;
        using (var e = Open(form))
        {
            clean = Picture(e, CommentView.Threads);
            Note(e, 0, "Nota");
            e.AddShape(new AddShapeRequest(0, ShapeKind.Rectangle, 0xFF0000, 3, 0.1f, 0.5f, 0.6f, 0.7f));
            before = List(e);
            byte[] shown = Picture(e, CommentView.Threads);
            Assert.False(clean.AsSpan().SequenceEqual(shown));
            Assert.True(clean.AsSpan().SequenceEqual(Picture(e, CommentView.Hidden)), "Algún comentario se sigue viendo, o el campo dejó de verse.");
            Assert.Equal(before, List(e)); // no se eliminó ni cambió nada
            Assert.True(shown.AsSpan().SequenceEqual(Picture(e, CommentView.Threads)));
            saved = e.SaveWithChanges();
        }
        using var again = Open(saved);
        Assert.Equal(before, List(again));
        Assert.False(clean.AsSpan().SequenceEqual(Picture(again, CommentView.AsInFile)));
    }
}
