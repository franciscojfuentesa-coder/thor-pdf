using System.Text;
using System.Text.RegularExpressions;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)] // PDFium: una biblioteca por proceso, pruebas en serie

namespace ThorPdf.Engine.Tests;

/// <summary>Cifrado, redacción irreversible y limpieza profunda con el motor real.</summary>
public class EngineSecurityTests
{
    private const string OpenPassword = "Abrir-Prueba-2026";
    private const string OwnerPassword = "Permisos-Prueba-2026";

    private static T WithEngine<T>(byte[] pdf, Func<PdfEngine, T> work, string? password = null)
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, password));
        return work(engine);
    }

    private static string AllText(byte[] pdf, string? password = null)
    {
        using var engine = new PdfEngine();
        int pages = engine.Open(new OpenDocumentRequest(pdf, password)).PageCount;
        var sb = new StringBuilder();
        for (int i = 0; i < pages; i++) sb.AppendLine(engine.ExtractText(new ExtractTextRequest(i)).Text);
        return sb.ToString();
    }

    // ------------------------------------------------------------ Cifrado

    [Fact]
    public void Protect_UsesAes256_RequiresPassword_AndAppliesPermissions()
    {
        byte[] output = WithEngine(MiniPdf.SecretDocument(), e => e.Protect(
            new ProtectRequest(OpenPassword, OwnerPassword, AllowPrint: true, AllowCopy: false, AllowModify: false, AllowAnnotate: false,
                AllowAssemble: false, AllowFillForms: false)));

        string raw = Encoding.Latin1.GetString(output);
        Assert.Matches(new Regex(@"/V\s*5\b"), raw);       // cifrado estándar v5
        Assert.Matches(new Regex(@"/R\s*6\b"), raw);       // revisión 6 (PDF 2.0)
        Assert.Contains("/AESV3", raw, StringComparison.Ordinal); // AES-256
        Assert.DoesNotContain(MiniPdf.Secret, raw, StringComparison.Ordinal);

        using (var e = new PdfEngine())
        {
            var ex = Assert.Throws<EngineException>(() => e.Open(new OpenDocumentRequest(output, null)));
            Assert.Equal(WorkerErrorCode.PasswordRequired, ex.Code);
        }
        using (var e = new PdfEngine())
        {
            Assert.Throws<EngineException>(() => e.Open(new OpenDocumentRequest(output, "otra-contraseña")));
        }
        using (var e = new PdfEngine())
        {
            var info = e.Open(new OpenDocumentRequest(output, OpenPassword));
            Assert.True(info.IsEncrypted);
            Assert.False(info.CanAssemble);
            Assert.False(info.CanAnnotate);
            Assert.Contains(MiniPdf.Secret, e.ExtractText(new ExtractTextRequest(0)).Text, StringComparison.Ordinal);
        }
        // Interoperabilidad: un lector independiente (qpdf) lo descifra con la contraseña de permisos.
        Assert.Contains(MiniPdf.Secret, Encoding.Latin1.GetString(QpdfDump.Uncompressed(output, OwnerPassword)), StringComparison.Ordinal);
    }

    /// <summary>De esto depende que se pueda convertir: solo lo impide un PDF protegido sin ese permiso, y no a quien tiene la contraseña de permisos.</summary>
    [Fact]
    public void CanCopy_FollowsTheAuthor_AndThePermissionsPassword()
    {
        bool CanCopy(byte[] pdf, string? password)
        {
            using var e = new PdfEngine();
            return e.Open(new OpenDocumentRequest(pdf, password)).CanCopy;
        }
        byte[] Protect(string open, bool copy) => WithEngine(MiniPdf.SecretDocument(), e => e.Protect(
            new ProtectRequest(open, OwnerPassword, AllowPrint: true, AllowCopy: copy, AllowModify: true, AllowAnnotate: true, AllowAssemble: true, AllowFillForms: true)));

        Assert.True(CanCopy(MiniPdf.SecretDocument(), null));
        byte[] forbidden = Protect(OpenPassword, copy: false);
        Assert.False(CanCopy(forbidden, OpenPassword));
        Assert.True(CanCopy(forbidden, OwnerPassword));
        Assert.False(CanCopy(Protect("", copy: false), null)); // se abre sin contraseña, pero con restricciones
        Assert.True(CanCopy(Protect(OpenPassword, copy: true), OpenPassword));
    }

    /// <summary>De esto depende que se pueda imprimir.</summary>
    [Fact]
    public void CanPrint_FollowsTheAuthor_AndThePermissionsPassword()
    {
        (bool, bool) CanPrint(byte[] pdf, string? password)
        {
            using var e = new PdfEngine();
            var info = e.Open(new OpenDocumentRequest(pdf, password));
            return (info.CanPrint, info.CanPrintSharp);
        }
        byte[] Protect(bool print) => WithEngine(MiniPdf.SecretDocument(), e => e.Protect(
            new ProtectRequest(OpenPassword, OwnerPassword, AllowPrint: print, AllowCopy: true, AllowModify: true, AllowAnnotate: true, AllowAssemble: true, AllowFillForms: true)));

        Assert.Equal((true, true), CanPrint(MiniPdf.SecretDocument(), null));
        Assert.Equal((true, true), CanPrint(Protect(true), OpenPassword));
        byte[] forbidden = Protect(false);
        Assert.Equal((false, false), CanPrint(forbidden, OpenPassword));
        Assert.Equal((true, true), CanPrint(forbidden, OwnerPassword));
    }

    // ------------------------------------------------------------ Redacción

    private static readonly RedactArea FirstLine = new(0, 0.05f, 0.12f, 0.95f, 0.18f); // «Nombre: ANA-SECRETA-7731»

    [Fact]
    public void Redact_RemovesTextMetadataAndXmp_WithoutTraceInDecompressedFile()
    {
        var result = WithEngine(MiniPdf.SecretDocument(), e => e.Redact(new RedactRequest([FirstLine])));

        QpdfDump.AssertAbsent(result.Pdf, MiniPdf.Secret);          // ni en texto, ni en info, ni en XMP, ni en flujos
        Assert.DoesNotContain(MiniPdf.Secret, AllText(result.Pdf), StringComparison.Ordinal);
        Assert.False(QpdfDump.Contains(result.Pdf, "xmpmeta"));
        Assert.Contains(result.Notes, n => n.StartsWith("Verificación", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Notes, n => n.StartsWith("ATENCIÓN", StringComparison.Ordinal));
    }

    [Fact]
    public void Redact_WarnsWhenTheSecretRemainsElsewhere()
    {
        var result = WithEngine(MiniPdf.SecretDocument(secretOnPage2: true), e => e.Redact(new RedactRequest([FirstLine])));
        Assert.Contains(result.Notes, n => n.StartsWith("ATENCIÓN", StringComparison.Ordinal) && n.Contains("página 2", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------ Limpieza profunda

    [Fact]
    public void Inspect_FindsEverythingHidden()
    {
        var report = WithEngine(MiniPdf.SecretDocument(), e => e.InspectHidden());
        Assert.True(report.HasXmp);
        Assert.Equal(1, report.Attachments);
        Assert.True(report.Scripts >= 1);
        Assert.True(report.PrivateData >= 2);
        Assert.Contains(report.InfoFields, f => f.Contains(MiniPdf.Secret, StringComparison.Ordinal));

        var layers = WithEngine(MiniPdf.LayerDocument(), e => e.InspectHidden());
        Assert.Equal(1, layers.Layers);
        Assert.Equal(1, layers.HiddenLayers);
        Assert.Equal([0], layers.LayerPages);

        var form = WithEngine(MiniPdf.FormDocument(), e => e.InspectHidden());
        Assert.True(form.HasForm);
        Assert.Equal(1, form.FilledFields);
    }

    [Fact]
    public void Sanitize_RemovesHiddenData_AndLeavesNoTrace()
    {
        var result = WithEngine(MiniPdf.SecretDocument(), e => e.Sanitize(new SanitizeRequest(RemoveComments: true, KeepOutline: false)));

        QpdfDump.AssertAbsent(result.Pdf, MiniPdf.AttachmentSecret);
        QpdfDump.AssertAbsent(result.Pdf, MiniPdf.PrivateSecret);
        QpdfDump.AssertAbsent(result.Pdf, "Informe " + MiniPdf.Secret); // título de la información del documento
        foreach (string key in new[] { "/JavaScript", "/OpenAction", "/EmbeddedFile", "/PieceInfo", "/Metadata", "xmpmeta" })
        {
            Assert.False(QpdfDump.Contains(result.Pdf, key), $"Quedó {key}.");
        }
        Assert.Contains(result.Notes, n => n.StartsWith("Verificación del resultado", StringComparison.Ordinal));
        Assert.Contains(result.Notes, n => n.Contains("contenido visible", StringComparison.Ordinal)); // no afirma limpieza total
    }

    [Fact]
    public void Sanitize_ClearValues_RemovesWhatWasTyped()
    {
        var result = WithEngine(MiniPdf.FormDocument(), e => e.Sanitize(new SanitizeRequest(false, true, FormCleanup.ClearValues)));
        QpdfDump.AssertAbsent(result.Pdf, MiniPdf.FieldSecret);
        Assert.True(QpdfDump.Contains(result.Pdf, "/AcroForm")); // el formulario sigue, vacío
    }

    [Fact]
    public void Sanitize_Flatten_RemovesTheForm_KeepingWhatIsVisible()
    {
        var result = WithEngine(MiniPdf.FormDocument(), e => e.Sanitize(new SanitizeRequest(false, true, FormCleanup.Flatten)));
        Assert.False(QpdfDump.Contains(result.Pdf, "/AcroForm"));
        Assert.False(QpdfDump.Contains(result.Pdf, "/Widget"));
    }

    [Fact]
    public void Sanitize_KeepForm_PreservesValues()
    {
        var result = WithEngine(MiniPdf.FormDocument(), e => e.Sanitize(new SanitizeRequest(false, true, FormCleanup.Keep)));
        Assert.True(QpdfDump.Contains(result.Pdf, MiniPdf.FieldSecret));
        Assert.Contains(result.Notes, n => n.Contains("Se conservaron 1 campo", StringComparison.Ordinal));
    }

    [Fact]
    public void Sanitize_HiddenLayers_AreGone()
    {
        var result = WithEngine(MiniPdf.LayerDocument(), e => e.Sanitize(new SanitizeRequest(false, true, FormCleanup.Keep, RasterizeLayerPages: true)));
        QpdfDump.AssertAbsent(result.Pdf, MiniPdf.LayerSecret);
        Assert.False(QpdfDump.Contains(result.Pdf, "/OCProperties"));
    }
}

public class RedactionSearchTests
{
    [Fact]
    public void SearchFragments_LineLabelValueAndNumbers()
    {
        Assert.Equal(["rut: 11.111.111-1 de ana", "11.111.111-1 de ana", "11.111.111-1"], PdfEngine.SearchFragments("rut: 11.111.111-1 de ana"));
        Assert.Equal(["nombre: ana rojas", "ana rojas"], PdfEngine.SearchFragments("nombre: ana rojas"));
        Assert.Empty(PdfEngine.SearchFragments("a b"));
    }
}
