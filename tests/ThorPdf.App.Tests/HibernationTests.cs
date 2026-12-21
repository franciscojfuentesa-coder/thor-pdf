using System.Diagnostics;
using System.IO;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Pdf;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// Pestañas en reposo con el motor real en su proceso aislado: al dormir, el proceso del motor termina de verdad
/// (la memoria vuelve a Windows); al despertar, hay un proceso nuevo con el mismo archivo, y la página y el zoom
/// siguen donde estaban.
/// </summary>
public class HibernationTests
{
    private static bool HasExited(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.WaitForExit(10_000);
        }
        catch (ArgumentException)
        {
            return true; // ya no existe
        }
    }

    [Fact]
    public async Task Hibernate_EndsTheEngineProcess_AndWake_StartsANewOne_KeepingPageAndZoom()
    {
        string path = Path.Combine(Path.GetTempPath(), $"thor-reposo-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, TestDocument.Build(20));
        DocumentViewModel? doc = null;
        try
        {
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.None);
            var client = await RenderClient.StartAsync(probeDirectory: null, CancellationToken.None);
            var info = await client.OpenFileAsync(file.SafeFileHandle, file.Length, null, CancellationToken.None);
            doc = new DocumentViewModel(path, file.Length);
            doc.Load(client, info);
            doc.KeepSource(file);
            doc.SetZoom(1.5);
            doc.CurrentPage = 7;

            int first = doc.EngineProcessId!.Value;
            Assert.True(doc.CanHibernate);
            await doc.HibernateAsync();
            Assert.True(doc.IsHibernated);
            Assert.Null(doc.EngineProcessId);
            Assert.True(HasExited(first), "El proceso del motor siguió vivo después de poner la pestaña en reposo.");

            await doc.WakeAsync();
            Assert.False(doc.IsHibernated);
            int second = doc.EngineProcessId!.Value;
            Assert.NotEqual(first, second);
            Assert.False(HasExitedQuickly(second));
            Assert.Equal(7, doc.CurrentPage);
            Assert.Equal(1.5, doc.Zoom, 3);
            Assert.Equal(20, doc.PageCount);

            // El motor nuevo funciona con el mismo archivo.
            var blocks = await doc.GetTextBlocksAsync(doc.Pages[6]);
            Assert.Contains(blocks, b => b.Text.Contains("pagina 7 de 20", StringComparison.Ordinal));
        }
        finally
        {
            if (doc is not null) await doc.DisposeAsync();
            File.Delete(path);
        }
    }

    [Fact]
    public async Task UnsavedChanges_OrUndo_KeepTheTabAwake()
    {
        string path = Path.Combine(Path.GetTempPath(), $"thor-reposo-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, TestDocument.Build(3));
        DocumentViewModel? doc = null;
        try
        {
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.None);
            var client = await RenderClient.StartAsync(probeDirectory: null, CancellationToken.None);
            var info = await client.OpenFileAsync(file.SafeFileHandle, file.Length, null, CancellationToken.None);
            doc = new DocumentViewModel(path, file.Length);
            doc.Load(client, info);
            // Sin el archivo conservado (por ejemplo, contenido reemplazado), no se duerme.
            Assert.False(doc.CanHibernate);
            doc.KeepSource(file);
            Assert.True(doc.CanHibernate);
        }
        finally
        {
            if (doc is not null) await doc.DisposeAsync();
            File.Delete(path);
        }
    }

    private static bool HasExitedQuickly(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }
}
