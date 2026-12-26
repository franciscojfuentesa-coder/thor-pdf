using System.IO;
using ThorPdf.App.Engine;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// La autoprueba de aislamiento de la ventana de seguridad, en cada compilación: el motor intenta de verdad lo que no debe poder hacer. Antes solo se hacía a mano.
/// </summary>
[Collection("Preferencias")] // no a la vez que otras pruebas con motores
public sealed class IsolationTests
{
    [Fact]
    public async Task TheEngine_CannotReachFilesNetworkProcessesOrTheRegistry()
    {
        string probe = Directory.CreateTempSubdirectory("thor-aislamiento-").FullName;
        // Al empaquetar se repite con el motor que va dentro del ZIP, y no con el que se compiló para las pruebas.
        const string folder = "APP_CONTEXT_BASE_DIRECTORY";
        object? before = AppContext.GetData(folder);
        string? package = Environment.GetEnvironmentVariable("THORPDF_PAQUETE");
        if (package is not null) AppContext.SetData(folder, package + Path.DirectorySeparatorChar);
        try
        {
            if (package is not null) Assert.True(AppContext.BaseDirectory.StartsWith(package, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(package, "ThorPdf.Worker.exe")));
            await using var client = await RenderClient.StartAsync(probe, CancellationToken.None);
            var checks = await client.RunSelfTestAsync(CancellationToken.None);
            string report = string.Join('\n', checks);
            DocumentNoticesTests.Report($"Autoprueba de aislamiento{(package is null ? "" : " con el motor del paquete")}: {checks.Count(c => c.StartsWith("PASA", StringComparison.Ordinal))} de 6. {checks.FirstOrDefault(c => c.StartsWith("INFO", StringComparison.Ordinal))}");
            Assert.True(!checks.Any(c => c.StartsWith("FALLA", StringComparison.Ordinal)), report);
            Assert.True(checks.Count(c => c.StartsWith("PASA", StringComparison.Ordinal)) == 6, report);
            Assert.Empty(client.Hello.FailedMitigations);
        }
        finally
        {
            AppContext.SetData(folder, before);
            Directory.Delete(probe, recursive: true);
        }
    }
}
