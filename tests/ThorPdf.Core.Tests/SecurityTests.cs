using ThorPdf.Core.Ipc;
using ThorPdf.Core.Security;
using Xunit;

namespace ThorPdf.Core.Tests;

public class SecurityTests
{
    [Theory]
    [InlineData("abc")]
    [InlineData("12345678")]
    [InlineData("Password1")]
    [InlineData("contraseña2024")]
    [InlineData("aaaaaaaaaaaa")]
    [InlineData("abcdefghijkl")]
    [InlineData("98765432109")]
    [InlineData("Perro2026")]
    [InlineData("montañaazul")]
    public void Weak(string password) => Assert.Equal(PasswordLevel.Weak, PasswordStrength.Evaluate(password).Level);

    [Theory]
    [InlineData("caballo correcto batería grapa")]
    [InlineData("T9#mQ2!vL7@xR4pz")]
    [InlineData("Valparaiso-Lluvia-77")]
    public void Strong(string password) => Assert.Equal(PasswordLevel.Strong, PasswordStrength.Evaluate(password).Level);

    [Fact]
    public void Acceptable_AndEmpty()
    {
        Assert.Equal(PasswordLevel.Acceptable, PasswordStrength.Evaluate("Rio7tranquilo").Level);
        Assert.Equal(PasswordLevel.Empty, PasswordStrength.Evaluate("").Level);
    }

    [Fact]
    public void Message_NeverContainsThePassword()
    {
        foreach (string p in new[] { "abc", "Password1", "Rio7tranquilo", "T9#mQ2!vL7@xR4pz", "aaaaaaaaaaaa" })
        {
            Assert.DoesNotContain(p, PasswordStrength.Evaluate(p).Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void HiddenReport_RoundTripsExtendedFields()
    {
        var report = new HiddenDataReport(["Autor: X"], 1, 2, 3, 4, true)
        {
            HasXmp = true, PrivateData = 2, FilledFields = 5, Signatures = 1, Layers = 3, HiddenLayers = 1, LayerPages = [0, 4],
            NotAnalyzed = ["nota"],
            Incomplete = true,
        };
        var back = MessageCodec.DecodeHiddenReport(MessageCodec.Encode(report));
        Assert.Equal(report.Signatures, back.Signatures);
        Assert.Equal(report.LayerPages, back.LayerPages);
        Assert.Equal(report.NotAnalyzed, back.NotAnalyzed);
        Assert.True(back.Incomplete);
        Assert.True(back.HasXmp);
    }

    [Fact]
    public void ProcessedDocument_RoundTrips_AndRejectsNonPdf()
    {
        var doc = new ProcessedDocument("%PDF-1.7 x"u8.ToArray(), ["a", "b"]);
        var back = MessageCodec.DecodeProcessedDocument(MessageCodec.Encode(doc));
        Assert.Equal(doc.Pdf, back.Pdf);
        Assert.Equal(doc.Notes, back.Notes);
        Assert.ThrowsAny<Exception>(() => MessageCodec.DecodeProcessedDocument(MessageCodec.Encode(new ProcessedDocument("hola"u8.ToArray(), []))));
    }

    [Fact]
    public void ReportSections_AndLosses_RoundTrip_AndRejectBadData()
    {
        var doc = new ProcessedDocument("%PDF-1.7 x"u8.ToArray(), ["a", "b"]) { Sections = [NoteSection.Removed, NoteSection.Attention] };
        byte[] frame = MessageCodec.Encode(doc);
        Assert.Equal(doc.Sections, MessageCodec.DecodeProcessedDocument(frame).Sections);
        Assert.Empty(MessageCodec.DecodeProcessedDocument(MessageCodec.Encode(doc with { Sections = [] })).Sections);
        // Solo una verificación completa puede decir «se comprobó»: un informe contradictorio no se acepta.
        var said = doc with { Sections = [NoteSection.Removed, NoteSection.Checked] };
        Assert.Equal(Verification.Complete, MessageCodec.DecodeProcessedDocument(MessageCodec.Encode(said with { Verification = Verification.Complete })).Verification);
        foreach (var doubtful in new[] { Verification.Partial, Verification.Failed })
        {
            Assert.Equal(doubtful, MessageCodec.DecodeProcessedDocument(MessageCodec.Encode(doc with { Verification = doubtful })).Verification);
            Assert.Throws<ProtocolException>(() => MessageCodec.DecodeProcessedDocument(MessageCodec.Encode(said with { Verification = doubtful })));
        }
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeProcessedDocument(MessageCodec.Encode(doc with { Verification = (Verification)9 })));
        frame[4] = 77; // parte del informe que no existe
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeProcessedDocument(frame));
        frame[4] = 255; // unas notas con parte y otras sin ella
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeProcessedDocument(frame));

        var losses = new DocumentLosses(2, 14, true, false, true);
        byte[] sent = MessageCodec.Encode(losses);
        Assert.Equal(losses, MessageCodec.DecodeLosses(sent));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeLosses([.. sent, 0]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeLosses(sent[..^1]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeLosses(MessageCodec.Encode(losses with { Links = -1 })));
    }

    [Fact]
    public void SanitizeRequest_RoundTrips_AndRejectsUnknownFormOption()
    {
        var req = new SanitizeRequest(true, false, FormCleanup.ClearValues, true);
        Assert.Equal(req, MessageCodec.DecodeSanitize(MessageCodec.Encode(req)));
        Assert.ThrowsAny<Exception>(() => MessageCodec.DecodeSanitize(MessageCodec.Encode(req with { Form = (FormCleanup)9 })));
    }

    [Fact]
    public void DocumentInfo_CarriesSignedFlag()
    {
        var info = new DocumentInfo(1, [new PageSize(600, 800)], IsSigned: true);
        Assert.True(MessageCodec.DecodeDocumentInfo(MessageCodec.Encode(info)).IsSigned);
    }
}

/// <summary>
/// Guardas de regresión sobre el código fuente: THOR no debe escribir registros ni pasar datos al motor por la línea
/// de comandos. Si una de estas pruebas falla, revise docs/contrasenas.md antes de cambiarla.
/// </summary>
public class SourceGuardTests
{
    private static string? RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ThorPdf.slnx"))) return dir.FullName;
        }
        return null;
    }

    private static IEnumerable<(string File, string Text)> Sources()
    {
        string? root = RepoRoot();
        if (root is null) yield break; // fuera del repositorio (paquete de pruebas suelto): nada que revisar
        foreach (string f in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)) continue;
            yield return (f, File.ReadAllText(f));
        }
    }

    [Fact]
    public void NoLoggingApis()
    {
        string[] forbidden = ["File.AppendAllText", "Console.Write", "Debug.Write", "Trace.Write", "EventLog", "ILogger"];
        var hits = Sources().SelectMany(s => forbidden.Where(f => s.Text.Contains(f, StringComparison.Ordinal)).Select(f => $"{Path.GetFileName(s.File)}: {f}"));
        Assert.Empty(hits);
    }

    [Fact]
    public void NoNetworkingCode_ExceptTheIsolationSelfTest()
    {
        // THOR no se conecta a nada. La única excepción es la autoprueba, que intenta conectarse para comprobar que
        // el aislamiento lo bloquea. Abrir un enlace lo hace el navegador del usuario tras su confirmación.
        string[] forbidden = ["HttpClient", "WebClient", "WebRequest", "TcpClient", "UdpClient", "new Socket(", "Dns.", "System.Net.Http"];
        var hits = Sources()
            .Where(s => !s.File.EndsWith("SandboxSelfTest.cs", StringComparison.Ordinal))
            .SelectMany(s => forbidden.Where(f => s.Text.Contains(f, StringComparison.Ordinal)).Select(f => $"{Path.GetFileName(s.File)}: {f}"));
        Assert.Empty(hits);
    }

    [Fact]
    public void WorkerCommandLine_OnlyCarriesPipeHandlesAndProbe()
    {
        var sandbox = Sources().Where(s => s.File.EndsWith("SandboxedProcess.cs", StringComparison.Ordinal)).Select(s => s.Text).SingleOrDefault();
        if (sandbox is null) return;
        Assert.Contains(" --in ", sandbox, StringComparison.Ordinal);
        Assert.DoesNotContain("assword", sandbox, StringComparison.OrdinalIgnoreCase);
    }
}
