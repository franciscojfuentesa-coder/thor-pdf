using System.Diagnostics;
using System.Text;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using ThorPdf.Worker;
using Xunit;
using static ThorPdf.Engine.Tests.MiniPdf;

namespace ThorPdf.Engine.Tests;

/// <summary>
/// Respuestas y estados escritos por THOR: quedan en el PDF como los de cualquier lector, con todas las estructuras de archivo, y
/// se deshacen, se eliminan y se dibujan bien.
/// </summary>
public class ReplyTests
{
    private const string When = "D:20261223230000-03'00'", Later = "D:20261223231500-03'00'", Last = "D:20261224090000-03'00'";

    private static AnnotationMark By(string author, string when = When) => new(author, when, "id-" + author + when[2..16]);

    private static AnnotationInfo[] List(PdfEngine e, int page = 0) => e.ListPageAnnotations(page).Items;

    private static void Reply(PdfEngine e, int index, string text, AnnotationMark? mark = null, string state = "", int page = 0)
    {
        var target = List(e, page).Single(a => a.Index == index);
        e.AddReply(new AddReplyRequest(page, index, target.Subtype, target.Check, text, state, mark));
    }

    public static TheoryData<string> Files => new(Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Lectores"), "*.pdf").Select(f => Path.GetFileNameWithoutExtension(f)!).Order(StringComparer.Ordinal));

    [Theory]
    [MemberData(nameof(Files))]
    public void ConversationsAreStoredLikeAnyOtherReaderDoes(string name)
    {
        byte[] pdf = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Lectores", name + ".pdf"));
        string? password = name.StartsWith("cifrado", StringComparison.Ordinal) ? "abrir" : null;
        byte[] saved, rewritten;
        AnnotationInfo[] pending;
        int note, first;
        using (var e = new PdfEngine())
        {
            var info = e.Open(new OpenDocumentRequest(pdf, password));
            _ = Picture(e, CommentView.Threads); // como en el programa: primero se ve la página
            var before = List(e);
            note = before.First(a => a.Subtype == 1).Index;
            Reply(e, note, "Respuesta con (paréntesis) \\ y «7 0 obj <<» 😀", By("Francisca"));
            first = List(e)[^1].Index;
            Reply(e, first, "Respuesta a la respuesta", By("Luis", Later));
            Reply(e, note, "Completado por Francisca", By("Francisca"), "Completed");
            Reply(e, note, "Reabierto por Francisca", By("Francisca", Later), "None");
            Reply(e, note, "Esta se deshace", By("Francisca"));
            e.UndoAnnotation();
            Reply(e, note, "Rechazado por Marta", By("Marta", Last), "Rejected");
            pending = List(e);
            Assert.Equal(before, pending[..before.Length].Select(a => a with { })); // el comentario original no cambia
            Assert.Equal(before.Length + 5, pending.Length);
            if (name == "certificado")
            {
                Assert.Equal(WorkerErrorCode.SignatureAtRisk, Assert.Throws<EngineException>(() => e.SaveWithChanges()).Code);
                return;
            }
            saved = e.SaveWithChanges(new SaveDocumentRequest());
            if (info.IsSigned) Assert.True(saved.AsSpan().StartsWith(pdf), "Lo firmado cambió.");
            Assert.Equal(pending, List(e)); // guardar no cambia lo que está abierto
            rewritten = password is null ? e.Protect(new ProtectRequest("clave", "", true, true, true, true, true, true)) : e.BuildDocument(new BuildDocumentRequest([new PagePick(0, 0, 0)]));
        }
        foreach (var (result, key) in new[] { (saved, password), (rewritten, password is null ? "clave" : null) })
        {
            using var e = new PdfEngine();
            e.Open(new OpenDocumentRequest(result, key));
            var items = List(e);
            Assert.Equal(pending, items);
            var tree = CommentTree.Build(items).Single(t => t.Root.Info.Index == note);
            Assert.Equal("Rejected", tree.Root.Status!.State);
            Assert.True(tree.Root.IsResolved);
            Assert.Equal(["Completed", "None", "Rejected"], tree.Root.History.Select(h => h.State).TakeLast(3));
            Assert.Equal(["Respuesta con (paréntesis) \\ y «7 0 obj <<» 😀", "Respuesta a la respuesta"], tree.Replies.Select(r => r.Info.Contents).TakeLast(2));
            Assert.Equal(first, items.Single(a => a.Contents == "Respuesta a la respuesta").ReplyTo);
            // Cada cambio de estado de una persona responde al anterior suyo; el primero, al comentario.
            var states = items.Where(a => a.Contents.EndsWith("Francisca", StringComparison.Ordinal) && a.State.Length > 0).ToArray();
            Assert.Equal((note, states[0].Index), (states[0].ReplyTo, states[1].ReplyTo));
            Assert.Equal(note, items.Single(a => a.Contents == "Rechazado por Marta").ReplyTo);
            Assert.True(XrefStreams.ChainLooksValid(result));
            string clean = Encoding.Latin1.GetString(QpdfDump.Uncompressed(result, key, strict: true));
            Assert.DoesNotContain("Esta se deshace", clean, StringComparison.Ordinal);
            Assert.DoesNotContain(ReplyLinks.IdKey[..^1], Encoding.Latin1.GetString(result), StringComparison.Ordinal);
        }
    }

    private static byte[] Plain(int pages = 2) => Build(
    [
        Obj("<< /Type /Catalog /Pages 2 0 R >>"),
        Obj($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(i => $"{3 + i} 0 R"))}] >>"),
        .. Enumerable.Range(0, pages).Select(_ => Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> >> /Contents 100 0 R >>"
            .Replace("100", (3 + pages).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal))),
        Stream("", "BT /F1 18 Tf 72 600 Td (Texto de prueba para resaltar) Tj ET"),
    ]);

    private static PdfEngine Open(byte[] pdf)
    {
        var e = new PdfEngine();
        e.Open(new OpenDocumentRequest(pdf, null));
        return e;
    }

    private static void Note(PdfEngine e, float x = 0.5f, string text = "Nota", int page = 0) =>
        e.AddNote(new AddNoteRequest(page, x, 0.5f, 0x3399FF, text, "Ana", "n" + x, When));

    [Fact]
    public void ANewNote_CanBeAnsweredResolvedAndDeletedBeforeSaving()
    {
        byte[] saved;
        using (var e = Open(Plain()))
        {
            Note(e);
            Reply(e, 0, "Respuesta", By("Luis"));
            Reply(e, 0, "Completado", By("Luis"), "Completed");
            var before = List(e);
            Assert.Equal([-1, 0, 0], before.Select(a => a.ReplyTo));
            e.DeleteAnnotation(new DeleteAnnotationRequest(0, 0, 1, before[0].Check));
            Assert.Empty(List(e));
            e.UndoAnnotation();
            Assert.Equal(before, List(e));
            Note(e, 0.2f, "Otra");
            e.DeleteAnnotation(new DeleteAnnotationRequest(0, 1, 1, before[1].Check)); // solo la respuesta
            e.PurgeAnnotations(); // cambia la numeración: los enlaces siguen a sus comentarios
            Assert.Equal([-1, 0, -1], List(e).Select(a => a.ReplyTo));
            Reply(e, 2, "Para la otra", By("Eva"));
            Reply(e, 0, "Reabierto", By("Luis", Later), "None");
            saved = e.SaveWithChanges();
        }
        using var again = Open(saved);
        var trees = CommentTree.Build(List(again));
        Assert.Equal(["Nota", "Otra"], trees.Select(t => t.Root.Info.Contents));
        Assert.Equal(("None", false), (trees[0].Root.Status!.State, trees[0].Root.IsResolved));
        Assert.Empty(trees[0].Replies);
        Assert.Equal("Para la otra", trees[1].Replies.Single().Info.Contents);
        Assert.DoesNotContain("Respuesta", Encoding.Latin1.GetString(QpdfDump.Uncompressed(saved)), StringComparison.Ordinal);
    }

    [Fact]
    public void PagesCopiedTwice_KeepEachConversationOnItsPage()
    {
        byte[] built;
        using (var e = Open(Plain()))
        {
            Note(e);
            Reply(e, 0, "Uno", By("Luis"));
            Reply(e, 0, "Dos", By("Luis", Later));
            Reply(e, 0, "Completado", By("Luis"), "Completed");
            built = e.BuildDocument(new BuildDocumentRequest([new PagePick(0, 0, 0), new PagePick(0, 1, 0), new PagePick(0, 0, 0)]));
        }
        using var again = Open(built);
        foreach (int page in new[] { 0, 2 })
        {
            var tree = Assert.Single(CommentTree.Build(List(again, page)));
            Assert.Equal(["Uno", "Dos"], tree.Replies.Select(r => r.Info.Contents));
            Assert.True(tree.Root.IsResolved);
        }
    }

    [Fact]
    public void AReadOnlyComment_CannotBeAnswered()
    {
        using var e = Open(Build([Obj("<< /Type /Catalog /Pages 2 0 R >>"), Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Annots [4 0 R 5 0 R] >>"),
            Obj("<< /Type /Annot /Subtype /Text /Rect [10 10 30 30] /Contents (Solo lectura) /F 92 >>"), Obj("<< /Type /Annot /Subtype /Text /Rect [50 10 70 30] /Contents (Bloqueada) /F 156 >>")]));
        Assert.Throws<EngineException>(() => Reply(e, 0, "x"));
        Reply(e, 1, "Responder no cambia el comentario bloqueado", By("Luis"));
        Assert.Equal(1, List(e)[^1].ReplyTo);
    }

    [Fact]
    public void EveryKindOfAnnotation_CarriesTheAuthor_AndErasingPartKeepsTheOriginalOne()
    {
        using var e = Open(Plain());
        var mark = By("Francisca");
        e.AddMarkup(new AddMarkupRequest(0, MarkupKind.Highlight, 0x00FF00, 0.13f, 0.28f, 0.5f, 0.28f, By("Ana", "D:20250101100000Z")));
        e.AddInk(new AddInkRequest(0, 0, 2, [[new(0.1f, 0.1f), new(0.2f, 0.2f)]], mark));
        e.AddShape(new AddShapeRequest(0, ShapeKind.Rectangle, 0, 2, 0.1f, 0.4f, 0.3f, 0.5f, mark));
        e.AddShape(new AddShapeRequest(0, ShapeKind.Arrow, 0, 2, 0.1f, 0.6f, 0.3f, 0.7f, mark));
        e.AddStamp(new AddStampRequest(0, StampKind.Approved, 0, 0.7f, 0.7f, false, mark));
        e.AddFreeText(new AddFreeTextRequest(0, 0.6f, 0.1f, 0.3f, 12, 0, "Texto", mark));
        e.AddSignature(new AddSignatureRequest(0, 0, 1, 0.6f, 0.8f, 0.9f, 0.9f, [[new(0, 0), new(1, 1)]], mark));
        Assert.Equal(["Ana", .. Enumerable.Repeat("Francisca", 6)], List(e).Select(a => a.Author));
        Assert.All(List(e)[1..], a => Assert.Equal((When, When), (a.Created, a.Modified)));
        e.AddMarkup(new AddMarkupRequest(0, MarkupKind.EraseHighlight, 0, 0.13f, 0.28f, 0.22f, 0.28f, mark));
        var rest = List(e)[^1];
        Assert.Equal((9, "Ana", "D:20250101100000Z"), (rest.Subtype, rest.Author, rest.Created));
    }

    // ------------------------------------------------------------ En pantalla

    private static byte[] Picture(PdfEngine e, CommentView view, int rotation = 0)
    {
        bool swap = rotation % 2 == 1;
        return e.RenderToPayload(new RenderPageRequest(0, swap ? 842 : 595, swap ? 595 : 842, rotation, ReadingMode.Original, view)).AsSpan(MessageCodec.PageBitmapHeaderSize, 595 * 842 * 4).ToArray();
    }

    private static int Green(byte[] picture)
    {
        int count = 0;
        for (int i = 0; i < picture.Length; i += 4)
        {
            if (Math.Abs(picture[i] - 0x4E) < 12 && Math.Abs(picture[i + 1] - 0x8E) < 12 && Math.Abs(picture[i + 2] - 0x1E) < 12) count++;
        }
        return count;
    }

    [Fact]
    public void ResolvedComments_ShowAGreenMarkOnlyOnScreen_AndCanBeHidden()
    {
        using var e = Open(Plain());
        byte[] empty = Picture(e, CommentView.Threads);
        Note(e);
        byte[] alone = Picture(e, CommentView.Threads);
        Reply(e, 0, "Respuesta", By("Luis"));
        Assert.True(alone.AsSpan().SequenceEqual(Picture(e, CommentView.Threads)), "La respuesta se dibujó encima de su comentario.");
        Assert.True(alone.AsSpan().SequenceEqual(Picture(e, CommentView.AsInFile)), "La respuesta se imprimiría.");
        Reply(e, 0, "Completado", By("Luis"), "Completed");
        var before = List(e);
        foreach (int rotation in new[] { 0, 1, 2, 3 }) Assert.InRange(Green(Picture(e, CommentView.Threads, rotation)), 30, 200);
        Assert.True(alone.AsSpan().SequenceEqual(Picture(e, CommentView.AsInFile)), "La marca verde se imprimiría.");
        Assert.True(empty.AsSpan().SequenceEqual(Picture(e, CommentView.HideResolved)), "El resuelto se sigue viendo.");
        Assert.Equal(before, List(e)); // dibujar no cambia nada
        Reply(e, 0, "Reabierto", By("Luis", Later), "None");
        Assert.True(alone.AsSpan().SequenceEqual(Picture(e, CommentView.HideResolved)), "Reabierto, tiene que verse.");
        foreach (string state in new[] { "Rejected", "Cancelled" })
        {
            Reply(e, 0, "Cerrado sin hacerlo", By("Luis", Last), state);
            byte[] gray = Picture(e, CommentView.Threads);
            Assert.Equal(0, Green(gray)); // el verde dice «hecho»
            Assert.False(alone.AsSpan().SequenceEqual(gray), "Falta la marca gris.");
            Assert.True(empty.AsSpan().SequenceEqual(Picture(e, CommentView.HideResolved)));
        }
        Reply(e, 0, "Aceptado", By("Luis", "D:20261225090000-03'00'"), "Accepted");
        Assert.True(alone.AsSpan().SequenceEqual(Picture(e, CommentView.HideResolved)), "Aceptado sigue pendiente.");
    }

    [Fact]
    public void ThousandsOfConversations_AreQuick()
    {
        const int Pages = 2_000;
        var objects = new List<byte[]> { Obj("<< /Type /Catalog /Pages 2 0 R >>"), Obj($"<< /Type /Pages /Count {Pages} /Kids [{string.Join(' ', Enumerable.Range(0, Pages).Select(i => $"{3 + i * 5} 0 R"))}] >>") };
        for (int p = 0; p < Pages; p++)
        {
            int n = 3 + p * 5;
            string Text(int k, string extra) => $"<< /Type /Annot /Subtype /Text /Rect [{100 + k * 30} 700 {120 + k * 30} 720] /C [1 0.8 0] /T (Ana) /M (D:2025010112000{k}Z) {extra} >>";
            objects.Add(Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Annots [{n + 1} 0 R {n + 2} 0 R {n + 3} 0 R {n + 4} 0 R] >>"));
            objects.Add(Obj(Text(0, $"/Contents (Comentario {p})")));
            objects.Add(Obj(Text(0, $"/Contents (Respuesta) /IRT {n + 1} 0 R")));
            objects.Add(Obj(Text(0, $"/Contents (Completado) /State (Completed) /StateModel (Review) /F 30 /IRT {n + 1} 0 R")));
            objects.Add(Obj(Text(2, "/Contents (Otro)")));
        }
        byte[] pdf = Build(objects);
        using var e = Open(pdf);
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < 100; i++) _ = Picture(e, CommentView.AsInFile);
        double plain = clock.Elapsed.TotalMilliseconds / 100;
        clock.Restart();
        for (int i = 0; i < 100; i++) _ = Picture(e, CommentView.Threads);
        double threads = clock.Elapsed.TotalMilliseconds / 100;
        clock.Restart();
        for (int p = 0; p < Pages; p++) Reply(e, 0, "Respuesta nueva " + p, By("Luis"), page: p);
        double reply = clock.Elapsed.TotalMilliseconds / Pages;
        clock.Restart();
        byte[] saved = e.SaveWithChanges();
        long save = clock.ElapsedMilliseconds;
        e.Open(new OpenDocumentRequest(saved, null));
        Assert.Equal(Pages * 5, e.ListAnnotations().Items.Length);
        Assert.All(new[] { 0, 777, Pages - 1 }, p => Assert.Equal(0, List(e, p)[^1].ReplyTo));
        Record($"Conversaciones: dibujar una página {plain:N1} ms; con conversaciones {threads:N1} ms. Responder {reply:N2} ms. Guardar {Pages:N0} respuestas nuevas {save} ms ({pdf.Length / 1024} → {saved.Length / 1024} KB).");
    }

    private static void Record(string line)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is not { Length: > 0 } workspace) return;
        string dir = Path.Combine(workspace, "artifacts", "mediciones");
        Directory.CreateDirectory(dir);
        File.AppendAllText(Path.Combine(dir, "conversaciones.txt"), line + Environment.NewLine);
    }
}
