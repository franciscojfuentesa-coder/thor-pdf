using System.Diagnostics;
using System.IO;
using ThorPdf.App.Engine;
using ThorPdf.Core.Ipc;
using Xunit;
namespace ThorPdf.App.Tests;
[Collection("Preferencias")]
public sealed class ZzGrande
{
    [Fact]
    public async Task Guardar()
    {
        var lines = new List<string>();
        foreach (int pages in new[] { 100, 345 })
        {
            string path = Path.Combine(Path.GetTempPath(), $"grande{pages}.pdf");
            EngineMemoryExperiment.WriteIllustrated(path, pages, withText: true);
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.None);
            await using var c = await RenderClient.StartAsync(null, CancellationToken.None);
            await c.OpenFileAsync(file.SafeFileHandle, file.Length, null, CancellationToken.None);
            var block = (await c.GetTextBlocksAsync(5, CancellationToken.None))[0];
            await c.ReplaceTextBlockAsync(new ReplaceTextRequest(5, block.Id, block.Text, "Titulo"), CancellationToken.None);
            var clock = Stopwatch.StartNew();
            string result;
            try { result = $"{(await c.SaveWithChangesAsync(CancellationToken.None)).Length >> 20} MB"; }
            catch (Exception ex) { result = "ERROR " + ex.GetType().Name + ": " + ex.Message; }
            string peak = "-"; try { using var p = Process.GetProcessById(c.ProcessId); peak = $"{p.PeakPagedMemorySize64 >> 20} MB"; } catch (ArgumentException) { }
            lines.Add($"GRANDE {file.Length >> 20} MB, un parrafo editado: guardado {result} en {clock.ElapsedMilliseconds} ms, pico del motor {peak}");
            file.Dispose(); File.Delete(path);
        }
        string o = Path.Combine(Environment.GetEnvironmentVariable("GITHUB_WORKSPACE")!, "artifacts", "mediciones"); Directory.CreateDirectory(o);
        File.WriteAllLines(Path.Combine(o, "comparacion.txt"), lines);
    }
}
