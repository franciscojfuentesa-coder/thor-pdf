using System.Diagnostics;
using System.Text;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;
using static ThorPdf.Engine.Tests.MiniPdf;

namespace ThorPdf.Engine.Tests;

/// <summary>
/// Notas, también las de otros lectores (con la estructura que escribe Acrobat: autor, fechas, ventana emergente, texto
/// enriquecido, respuestas y estados), y que ninguna forma de guardar pierda firma, contraseña o formulario sin avisar.
/// </summary>
public class NoteTests
{
    private const string Rich = "<?xml version=\"1.0\"?><body xmlns=\"http://www.w3.org/1999/xhtml\"><p dir=\"ltr\"><span style=\"font-weight:bold\">Texto original</span></p></body>";

    private static string Note(string extra) => $"<< /Type /Annot /Subtype /Text /Rect [100 700 120 720] {extra} >>";

    /// <summary>Página 1: 0 nota, 1 su ventana emergente, 2 respuesta, 3 estado, 4 estado que apunta al anterior, 5 resaltado, 6 nota bloqueada.</summary>
    private static byte[] FromAnotherReader(string noteExtra = "") => Build(
    [
        Obj("<< /Type /Catalog /Pages 2 0 R >>"),
        Obj("<< /Type /Pages /Kids [3 0 R 13 0 R] /Count 2 >>"),
        Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R /Annots [6 0 R 7 0 R 8 0 R 9 0 R 10 0 R 11 0 R 12 0 R] >>"),
        Stream("", "BT /F1 18 Tf 72 600 Td (Texto de prueba para resaltar) Tj ET"),
        Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
        Obj(Note($"/Contents (Texto original) /T (Ana P\\351rez) /NM (id-1) /Subj (Nota) /M (D:20250101120000-03'00') /CreationDate (D:20250101120000-03'00') /C [1 0.8 0] /CA 0.6 /F 28 /Name /Comment /Popup 7 0 R /RC ({Rich}) /OtroLector (dato) {noteExtra}")),
        Obj("<< /Type /Annot /Subtype /Popup /Rect [300 600 480 720] /Parent 6 0 R /F 28 >>"),
        Obj(Note("/Contents (Una respuesta) /T (Luis) /NM (id-2) /IRT 6 0 R /M (D:20250102) /F 28")),
        Obj(Note("/Contents (Aceptado) /T (Luis) /NM (id-3) /IRT 6 0 R /StateModel (Review) /State (Accepted) /M (D:20250103) /F 30")),
        Obj(Note("/Contents (Completado) /T (Luis) /NM (id-4) /IRT 9 0 R /StateModel (Review) /State (Completed) /M (D:20250104) /F 30")),
        Obj("<< /Type /Annot /Subtype /Highlight /Rect [72 595 300 620] /QuadPoints [72 620 300 620 72 595 300 595] /C [0 1 0] /T (Ana) /Contents (Comentario del resaltado) /F 4 >>"),
        Obj(Note("/Contents (Bloqueada) /F 732")),
        Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>"),
    ]);

    private static AnnotationInfo[] List(PdfEngine e) => e.ListPageAnnotations(0).Items;

    private static PdfEngine Open(byte[] pdf, string? password = null)
    {
        var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, password));
        return engine;
    }

    private static T With<T>(byte[] pdf, Func<PdfEngine, T> use, string? password = null)
    {
        using var engine = Open(pdf, password);
        return use(engine);
    }

    private static string Raw(byte[] pdf) => Encoding.Latin1.GetString(pdf);

    [Fact]
    public void ANoteFromAnotherReader_IsReadWithItsAuthorStateAndReplies() => With(FromAnotherReader(), e =>
    {
        var all = List(e);
        Assert.Equal([0, 2, 3, 4, 5, 6], all.Select(a => a.Index)); // la ventana emergente no es un comentario
        var note = all[0];
        Assert.Equal(("Texto original", "Ana Pérez", "D:20250101120000-03'00'", 28, true, -1), (note.Contents, note.Author, note.Created, note.Flags, note.HasFormat, note.ReplyTo));
        Assert.Equal((0, "", 0, "Accepted", 3, "Completed", "Review"), (all[1].ReplyTo, all[1].State, all[2].ReplyTo, all[2].State, all[3].ReplyTo, all[3].State, all[3].StateModel));
        Assert.True(all[3].IsHidden);
        Assert.True(all[5].IsLocked && all[5].IsTextLocked);
        return 0;
    });

    [Fact]
    public void EditingANote_KeepsEverythingElse_AndUndoRestoresIt()
    {
        byte[] pdf = FromAnotherReader();
        const string Text = "Texto nuevo: ñandú — 😀\nsegunda línea <b>&";
        var (before, saved) = With(pdf, e =>
        {
            var original = List(e);
            var note = original[0];
            e.EditAnnotation(new EditAnnotationRequest(0, 0, 1, note.Check, Text, "D:20261223210000-03'00'"));
            var edited = List(e);
            Assert.Equal(note with { Contents = Text, Modified = "D:20261223210000-03'00'", HasFormat = false }, edited[0]);
            Assert.Equal(original[1..], edited[1..]);
            Assert.Equal(0, e.UndoAnnotation());
            Assert.Equal(original, List(e));
            e.EditAnnotation(new EditAnnotationRequest(0, 0, 1, note.Check, Text, "D:20261223210000-03'00'"));
            return (original, e.SaveWithChanges());
        });
        Assert.True(saved.AsSpan().StartsWith(pdf)); // el original intacto al principio
        With(saved, e =>
        {
            Assert.Equal(before[0] with { Contents = Text, Modified = "D:20261223210000-03'00'", HasFormat = false }, List(e)[0]);
            Assert.Equal(before[1..], List(e)[1..]);
            return 0;
        });
        // Leído por otro programa: siguen las claves que THOR no conoce y el texto enriquecido dice lo mismo que el simple.
        string clean = Raw(QpdfDump.Uncompressed(saved));
        Assert.Contains("/OtroLector (dato)", clean, StringComparison.Ordinal);
        Assert.Contains("/CA ", clean, StringComparison.Ordinal);
        Assert.DoesNotContain("font-weight:bold", clean, StringComparison.Ordinal);
    }

    [Fact]
    public void DeletingANote_TakesItsReplies_UndoBringsThemBack_AndNothingStaysInTheFile()
    {
        byte[] pdf = FromAnotherReader();
        byte[] saved = With(pdf, e =>
        {
            var original = List(e);
            byte[] picture = Picture(e);
            e.DeleteAnnotation(new DeleteAnnotationRequest(0, 0, 1, original[0].Check));
            Assert.Equal([5, 6], List(e).Select(a => a.Index)); // sin renumerar mientras se pueda deshacer
            Assert.False(picture.AsSpan().SequenceEqual(Picture(e)), "La nota eliminada se sigue viendo.");
            var ex = Assert.Throws<EngineException>(() => e.EditAnnotation(new EditAnnotationRequest(0, 0, 1, 0, "x")));
            Assert.Equal(WorkerErrorCode.InvalidRequest, ex.Code);
            Assert.Equal(0, e.UndoAnnotation());
            Assert.Equal(original, List(e));
            Assert.True(picture.AsSpan().SequenceEqual(Picture(e)));

            // Cambiar, mover y eliminar, y volver paso a paso.
            e.EditAnnotation(new EditAnnotationRequest(0, 0, 1, original[0].Check, "Otro"));
            e.MoveAnnotation(new MoveAnnotationRequest(0, 0, 1, 0.5f, 0.5f, 0.55f, 0.55f));
            e.AddMarkup(new AddMarkupRequest(0, MarkupKind.EraseHighlight, 0, 0.13f, 0.28f, 0.45f, 0.28f));
            e.DeleteAnnotation(new DeleteAnnotationRequest(0, 0, 1));
            Assert.DoesNotContain(List(e), a => a.Index is < 6);
            for (int i = 0; i < 4; i++) e.UndoAnnotation();
            Assert.Equal(original, List(e));
            Assert.Throws<EngineException>(() => e.UndoAnnotation());

            e.DeleteAnnotation(new DeleteAnnotationRequest(0, 0, 1, original[0].Check));
            Assert.Equal(5, e.PurgeAnnotations());
            Assert.Equal([0, 1], List(e).Select(a => a.Index)); // ahora sí
            Assert.Throws<EngineException>(() => e.UndoAnnotation());
            return e.SaveWithChanges();
        });
        Assert.Equal(["Comentario del resaltado", "Bloqueada"], With(saved, e => List(e).Select(a => a.Contents).ToArray()));

        // Aunque nadie lo haya pedido antes, guardar nunca deja dentro algo eliminado. Reescrito entero no queda ni el texto.
        byte[] plain = With(pdf, e =>
        {
            e.DeleteAnnotation(new DeleteAnnotationRequest(0, 0, 1));
            return e.Protect(new ProtectRequest("clave", "", true, true, true, true, true, true));
        });
        string clean = Raw(QpdfDump.Uncompressed(plain, "clave"));
        Assert.DoesNotContain("Texto original", clean, StringComparison.Ordinal);
        Assert.DoesNotContain("Una respuesta", clean, StringComparison.Ordinal);
        Assert.Contains("Comentario del resaltado", clean, StringComparison.Ordinal);
    }

    private static byte[] Picture(PdfEngine e) =>
        e.RenderToPayload(new RenderPageRequest(0, 595, 842, 0)).AsSpan(0, MessageCodec.PageBitmapHeaderSize + 595 * 842 * 4).ToArray();

    /// <summary>PDFium deja de decir el color de un comentario en cuanto lo dibuja, y dibuja amarillas todas las notas.</summary>
    [Fact]
    public void ColorsSurviveDrawingThePage()
    {
        byte[] saved = With(FromAnotherReader(), e =>
        {
            e.AddNote(new AddNoteRequest(0, 0.5f, 0.5f, 0x3399FF, "Azul"));
            var before = List(e).Select(a => a.Rgb).ToArray();
            Assert.Equal((0xFFCC00, 0x00FF00, 0x3399FF), (before[0], before[4], before[^1]));
            byte[] picture = Picture(e);
            Assert.True(picture.AsSpan().SequenceEqual(Picture(e)), "La página se ve distinta la segunda vez.");
            Assert.Equal(before, List(e).Select(a => a.Rgb));
            // El ícono es azul (los puntos van en B, G, R), y al resaltar encima de lo verde lo que queda sigue verde.
            int at = MessageCodec.PageBitmapHeaderSize + ((421 + 2) * 595 + 297 + 3) * 4;
            Assert.True(picture[at] > 200 && picture[at + 2] < 90, $"B {picture[at]} G {picture[at + 1]} R {picture[at + 2]}");
            e.AddMarkup(new AddMarkupRequest(0, MarkupKind.EraseHighlight, 0, 0.13f, 0.28f, 0.25f, 0.28f));
            Assert.Equal(0x00FF00, List(e)[^1].Rgb);
            return e.SaveWithChanges();
        });
        Assert.Equal([0xFFCC00, 0x3399FF, 0x00FF00], With(saved, e => { Picture(e); return List(e).Where(a => a.Contents is "Texto original" or "Azul" || a.Subtype == 9).Select(a => a.Rgb).ToArray(); }));
    }

    [Fact]
    public void ALockedNote_CanBeReadButNotChanged() => With(FromAnotherReader(), e =>
    {
        foreach (Action change in new Action[]
        {
            () => e.EditAnnotation(new EditAnnotationRequest(0, 6, 1, 0, "x")),
            () => e.DeleteAnnotation(new DeleteAnnotationRequest(0, 6, 1)),
            () => e.MoveAnnotation(new MoveAnnotationRequest(0, 6, 1, 0.1f, 0.1f, 0.2f, 0.2f)),
        }) Assert.Contains("bloqueó", Assert.Throws<EngineException>(change).Message, StringComparison.Ordinal);
        // Si la lista cambió y en ese lugar hay otro comentario, no se toca.
        var ex = Assert.Throws<EngineException>(() => e.EditAnnotation(new EditAnnotationRequest(0, 0, 1, AnnotationInfo.TextCheck("otro texto"), "x")));
        Assert.Contains("cambió", ex.Message, StringComparison.Ordinal);
        return 0;
    });

    [Fact]
    public void LongNotes_AreNeverCut()
    {
        string text = string.Concat(Enumerable.Range(0, 9_000).Select(i => $"línea {i}\n"));
        Assert.True(text.Length > 90_000);
        byte[] saved = With(FromAnotherReader(), e =>
        {
            e.AddNote(new AddNoteRequest(1, 0.5f, 0.5f, 0xFFE600, text, "Francisca", "id-9", "D:20261223210000-03'00'"));
            return e.SaveWithChanges();
        });
        With(saved, e =>
        {
            var sent = MessageCodec.DecodeAnnotationList(MessageCodec.Encode(e.ListPageAnnotations(1))).Items.Single();
            Assert.Equal((text, "Francisca", "D:20261223210000-03'00'", false), (sent.Contents, sent.Author, sent.Created, sent.Incomplete));
            return 0;
        });
        // Más larga que lo que THOR edita: se ve el principio, se dice, y no se deja cambiar.
        string huge = new('a', Limits.MaxNoteChars + 50);
        With(FromAnotherReader($"/Contents ({huge})"), e =>
        {
            var note = List(e)[0];
            Assert.True(note.Incomplete);
            Assert.Throws<EngineException>(() => e.EditAnnotation(new EditAnnotationRequest(0, 0, 1, note.Check, "x")));
            return 0;
        });
    }

    [Theory]
    [InlineData("<body><p><span style=\"font-size:12.0pt;color:#000000;font-family:Helvetica\">Hola</span></p></body>", false)]
    [InlineData("<body><p><b>Hola</b></p></body>", true)]
    [InlineData("<body style=\"color:#FF0000\"><p>Hola</p></body>", true)]
    [InlineData("<body><p><span style=\"text-decoration:underline\">Hola</span></p></body>", true)]
    [InlineData("<body><p style=\"text-decoration:none;font-weight:normal\">Hola</p></body>", false)]
    public void OnlyVisibleFormattingIsWarnedAbout(string rich, bool expected) => Assert.Equal(expected, PdfEngine.HasFormat(rich));

    // ------------------------------------------------------------ Guardar sin perder nada

    /// <summary>Firmado de verdad en su estructura (rango firmado), con un formulario y, si se pide, certificado o con catálogo de generación 1.</summary>
    private static byte[] Signed(int certifies = 0, bool oddCatalog = false)
    {
        string reference = certifies == 0 ? "" : $"/Reference [<< /Type /SigRef /TransformMethod /DocMDP /TransformParams << /Type /TransformParams /P {certifies} /V /1.2 >> >>]";
        byte[] pdf = Build(
        [
            Obj("<< /Type /Catalog /Pages 2 0 R /AcroForm << /SigFlags 3 /Fields [5 0 R 7 0 R] >>" + (certifies == 0 ? "" : " /Perms << /DocMDP 6 0 R >>") + " >>"),
            Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Annots [5 0 R 7 0 R] >>"),
            Stream("", "0 0 100 100 re f"),
            Obj("<< /Type /Annot /Subtype /Widget /FT /Sig /T (firma) /V 6 0 R /Rect [0 0 0 0] /F 132 /P 3 0 R >>"),
            Obj($"<< /Type /Sig /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached /ByteRange [0 10 20 10] /Contents <00> {reference} >>"),
            Obj("<< /Type /Annot /Subtype /Widget /FT /Tx /T (nombre) /V (Ana) /Rect [72 700 300 720] /F 4 /P 3 0 R >>"),
        ]);
        if (!oddCatalog) return pdf;
        string text = Raw(pdf);
        int entry = text.IndexOf(" 00000 n", StringComparison.Ordinal);
        text = string.Concat(text.AsSpan(0, entry), " 00001 n", text.AsSpan(entry + 8)).Replace("1 0 obj\n<< /Type /Catalog", "1 1 obj\n<< /Type /Catalog", StringComparison.Ordinal)
            .Replace("/Root 1 0 R", "/Root 1 1 R", StringComparison.Ordinal);
        return Encoding.Latin1.GetBytes(text);
    }

    private static void AddOne(PdfEngine e) => e.AddNote(new AddNoteRequest(0, 0.5f, 0.5f, 0xFFE600, "Nota nueva"));

    [Fact]
    public void ASignature_IsNeverBrokenWithoutAsking()
    {
        // Lo normal: los cambios van detrás de lo firmado.
        byte[] pdf = Signed();
        Assert.True(With(pdf, e => { AddOne(e); return e.SaveWithChanges(); }).AsSpan().StartsWith(pdf));

        // Si no se puede agregar detrás, se avisa; y solo con permiso se reescribe.
        byte[] odd = Signed(oddCatalog: true);
        With(odd, e =>
        {
            AddOne(e);
            var ex = Assert.Throws<EngineException>(() => e.SaveNativeWithChanges(new SaveDocumentRequest()));
            Assert.Equal(WorkerErrorCode.SignatureAtRisk, ex.Code);
            Assert.Contains("dejará de ser válida", ex.Message, StringComparison.Ordinal);
            byte[] rewritten = e.SaveWithChanges(new SaveDocumentRequest(AllowSignatureLoss: true));
            Assert.False(rewritten.AsSpan().StartsWith(odd));
            return 0;
        });
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void ACertifiedDocument_WarnsWhenItsAuthorForbidsTheChange(int certifies, bool warns) => With(Signed(certifies), e =>
    {
        AddOne(e);
        if (warns) Assert.Equal(WorkerErrorCode.SignatureAtRisk, Assert.Throws<EngineException>(() => e.SaveWithChanges()).Code);
        Assert.True(e.SaveWithChanges(new SaveDocumentRequest(AllowSignatureLoss: true)).AsSpan().StartsWith(Signed(certifies)));
        return 0;
    });

    [Fact]
    public void AnEmptySignatureField_DoesNotCountAsSigned() =>
        Assert.False(With(Build([Obj("<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [4 0 R] >> >>"), Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Annots [4 0 R] >>"), Obj("<< /Type /Annot /Subtype /Widget /FT /Sig /T (firma) /Rect [0 0 90 30] >>")]),
            e => { AddOne(e); e.SaveWithChanges(); return e.Open(new OpenDocumentRequest(e.SaveWithChanges(), null)).IsSigned; }));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void APasswordProtectedForm_KeepsPasswordPermissionsFormAndAttachment(int quarterTurns)
    {
        byte[] form = FormDocument();
        byte[] pdf = With(form, e => e.Protect(new ProtectRequest("abrir", "permisos", AllowPrint: true, AllowCopy: false, AllowModify: true, AllowAnnotate: true,
            AllowAssemble: true, AllowFillForms: true)));
        byte[] saved = With(pdf, e =>
        {
            AddOne(e);
            byte[] result = e.SaveWithChanges(new SaveDocumentRequest(QuarterTurns: quarterTurns));
            // El giro va solo en lo guardado.
            Assert.Equal((595f, 842f), (e.PageSizeNow().WidthPt, e.PageSizeNow().HeightPt));
            return result;
        }, "abrir");
        Assert.Throws<EngineException>(() => With(saved, _ => 0));
        using var again = new PdfEngine();
        var info = again.Open(new OpenDocumentRequest(saved, "abrir"));
        Assert.True(info.IsEncrypted);
        Assert.Equal(FormKind.AcroForm, info.Form);
        Assert.Equal(FieldSecret, again.ListFormFields().Items.Single().Value);
        Assert.Contains(List(again), a => a.Contents == "Nota nueva");
        Assert.Equal(quarterTurns == 0 ? 595f : 842f, info.Pages[0].WidthPt);
        Assert.Contains("/P ", Raw(saved), StringComparison.Ordinal);
        Assert.DoesNotContain(FieldSecret, Raw(saved), StringComparison.Ordinal);
    }

    [Fact]
    public void ManyNotes_StayFast()
    {
        const int Pages = 2_000, PerPage = 5;
        var objects = new List<byte[]> { Obj("<< /Type /Catalog /Pages 2 0 R >>"), Obj($"<< /Type /Pages /Count {Pages} /Kids [{string.Join(' ', Enumerable.Range(0, Pages).Select(i => $"{3 + i * (PerPage + 1)} 0 R"))}] >>") };
        for (int p = 0; p < Pages; p++)
        {
            int n = 3 + p * (PerPage + 1);
            objects.Add(Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Annots [{string.Join(' ', Enumerable.Range(1, PerPage).Select(i => $"{n + i} 0 R"))}] >>"));
            for (int i = 0; i < PerPage; i++) objects.Add(Obj(Note($"/Contents (Nota {i} de la pagina {p}) /T (Ana) /M (D:20250101) {(i == 1 ? $"/IRT {n + 1} 0 R" : "")}")));
        }
        byte[] pdf = Build(objects);
        With(pdf, e =>
        {
            var clock = Stopwatch.StartNew();
            Assert.Equal(Pages * PerPage, e.ListAnnotations().Items.Length);
            long all = clock.ElapsedMilliseconds;
            clock.Restart();
            for (int i = 0; i < 50; i++) e.ListPageAnnotations(i * 7);
            double page = clock.Elapsed.TotalMilliseconds / 50;
            clock.Restart();
            for (int i = 0; i < 50; i++) e.EditAnnotation(new EditAnnotationRequest(i, 0, 1, 0, "Cambiada", "D:20261223"));
            double edit = clock.Elapsed.TotalMilliseconds / 50;
            clock.Restart();
            byte[] saved = e.SaveWithChanges();
            Record($"Notas: {Pages * PerPage:N0} en {Pages:N0} páginas. Listar todo {all} ms; una página {page:N2} ms; cambiar una {edit:N2} ms; guardar {clock.ElapsedMilliseconds} ms ({pdf.Length / 1024} → {saved.Length / 1024} KB).");
            return 0;
        });
    }

    private static void Record(string line)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is not { Length: > 0 } workspace) return;
        string dir = Path.Combine(workspace, "artifacts", "mediciones");
        Directory.CreateDirectory(dir);
        File.AppendAllText(Path.Combine(dir, "notas.txt"), line + Environment.NewLine);
    }
}

file static class EngineExtensions
{
    public static PageSize PageSizeNow(this PdfEngine engine)
    {
        // Dos giros seguidos que se anulan devuelven el tamaño actual sin cambiar nada.
        engine.RotatePage(new RotatePageRequest(0, 1));
        return engine.RotatePage(new RotatePageRequest(0, 3));
    }
}
