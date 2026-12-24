using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>
/// Archivos hechos con otros programas (carpeta Lectores; ver su LEEME): LibreOffice, PyMuPDF y pypdf; la estructura que usa Acrobat
/// en varias formas (comprimida, para la web, cifrada con AES-256 y con RC4) y firmada y certificada de verdad con pyHanko.
/// </summary>
public class OtherReadersTests
{
    private static string Folder => Path.Combine(AppContext.BaseDirectory, "Lectores");

    /// <summary>Lo que guardaba THOR hasta la 1.3.1-rc.1 con estos archivos, que los lectores estrictos dan por dañado: al guardarlo otra vez queda sano.</summary>
    [Fact]
    public void AFileSavedWithAnEarlierVersion_IsHealed()
    {
        byte[] old = File.ReadAllBytes(Path.Combine(Folder, "guardado-con-rc1.pdf"));
        Assert.False(XrefStreams.ChainLooksValid(old));
        using var e = new PdfEngine();
        e.Open(new OpenDocumentRequest(old, null));
        e.AddNote(new AddNoteRequest(0, 0.5f, 0.5f, 0xFFE600, "Otra"));
        byte[] saved = e.SaveWithChanges();
        Assert.True(XrefStreams.ChainLooksValid(saved));
        _ = QpdfDump.Uncompressed(saved, null, strict: true);
        e.Open(new OpenDocumentRequest(saved, null));
        Assert.Contains(e.ListPageAnnotations(0).Items, a => a.Contents == "Cambiada en THOR: ñandú");
    }

    [Theory]
    [InlineData("libreoffice", "Comentario de Writer: áé", 0)]
    [InlineData("pymupdf", "Nota de PyMuPDF: ñandú", 1)]
    [InlineData("pypdf", "Nota de pypdf: áéí", 0)]
    [InlineData("acrobat", "Texto original áé", 2)]
    [InlineData("linealizado", "Texto original áé", 2)]
    [InlineData("cifrado", "Texto original áé", 2)]
    [InlineData("cifrado-rc4", "Texto original áé", 2)]
    [InlineData("firmado", "Texto original áé", 2)]
    [InlineData("certificado-comentarios", "Texto original áé", 2)]
    [InlineData("certificado", "Texto original áé", 2)]
    public void NotesAreReadEditedAndSaved(string name, string text, int replies)
    {
        byte[] pdf = File.ReadAllBytes(Path.Combine(Folder, name + ".pdf"));
        string? password = name.StartsWith("cifrado", StringComparison.Ordinal) ? "abrir" : null;
        bool signed = name.StartsWith("firmado", StringComparison.Ordinal) || name.StartsWith("certificado", StringComparison.Ordinal);
        AnnotationInfo[] before;
        DocumentInfo info;
        byte[] saved;
        using (var e = new PdfEngine())
        {
            info = e.Open(new OpenDocumentRequest(pdf, password));
            Assert.Equal((password is not null, signed), (info.IsEncrypted, info.IsSigned));
            before = e.ListPageAnnotations(0).Items;
            var note = before.First(a => a.Subtype == 1);
            Assert.Equal(text, note.Contents);
            Assert.Equal(replies, before.Count(a => a.ReplyTo == note.Index));
            e.EditAnnotation(new EditAnnotationRequest(0, note.Index, 1, note.Check, "Cambiada en THOR: ñandú", "D:20261223210000-03'00'"));
            e.AddNote(new AddNoteRequest(0, 0.5f, 0.5f, 0xFFE600, "Nota nueva de THOR", "Francisca", "thor-1", "D:20261223210000-03'00'"));
            if (name == "certificado")
            {
                // Su autor solo permite rellenar el formulario: comentar invalidaría la certificación.
                Assert.Equal(WorkerErrorCode.SignatureAtRisk, Assert.Throws<EngineException>(() => e.SaveWithChanges()).Code);
                return;
            }
            saved = e.SaveWithChanges(new SaveDocumentRequest());
        }
        Assert.True(XrefStreams.ChainLooksValid(saved), "La tabla de referencias quedó mal escrita.");
        if (QpdfNative.IsAvailable) _ = QpdfDump.Uncompressed(saved, password, strict: true); // otro programa, sin reparar nada
        if (signed) Assert.True(saved.AsSpan().StartsWith(pdf), "Lo firmado cambió.");
        using (var e = new PdfEngine())
        {
            var now = e.Open(new OpenDocumentRequest(saved, password));
            Assert.Equal((info.PageCount, info.IsEncrypted, info.IsSigned, info.Form, info.CanAnnotate, info.CanAssemble),
                (now.PageCount, now.IsEncrypted, now.IsSigned, now.Form, now.CanAnnotate, now.CanAssemble));
            var after = e.ListPageAnnotations(0).Items;
            Assert.Equal(before.Length + 1, after.Length);
            int first = Array.FindIndex(before, a => a.Subtype == 1);
            Assert.Equal(before[first] with { Contents = "Cambiada en THOR: ñandú", Modified = "D:20261223210000-03'00'", HasFormat = false }, after[first]);
            Assert.Equal(before.Where((_, i) => i != first), after.Where((_, i) => i != first).SkipLast(1));
            Assert.Equal(("Nota nueva de THOR", "Francisca"), (after[^1].Contents, after[^1].Author));
        }
        // TEMPORAL
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is { Length: > 0 } ws) { string d = Path.Combine(ws, "artifacts", "mediciones", "vistas"); Directory.CreateDirectory(d); File.WriteAllBytes(Path.Combine(d, "thor-" + name + ".pdf.png"), saved); }
    }
}
