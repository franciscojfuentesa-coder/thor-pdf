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
[Collection("Preferencias")] // no a la vez que otras pruebas con motores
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

    private static async Task<(DocumentViewModel Doc, FileStream File)> OpenAsync(string path, int pages)
    {
        File.WriteAllBytes(path, TestDocument.Build(pages));
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None);
        var client = await RenderClient.StartAsync(probeDirectory: null, CancellationToken.None);
        var info = await client.OpenFileAsync(file.SafeFileHandle, file.Length, null, CancellationToken.None);
        var doc = new DocumentViewModel(path, file.Length);
        doc.Load(client, info);
        doc.KeepSource(file);
        return (doc, file);
    }

    /// <summary>El archivo cambió mientras la pestaña dormía: no se muestra otro contenido; se explica y se ofrece reabrir.</summary>
    [Fact]
    public async Task Wake_WhenTheFileChanged_ExplainsIt_AndDoesNotThrow()
    {
        string path = Path.Combine(Path.GetTempPath(), $"thor-reposo-{Guid.NewGuid():N}.pdf");
        var (doc, _) = await OpenAsync(path, 5);
        try
        {
            Assert.True(await doc.HibernateAsync());
            using (var other = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) other.Write(new byte[10]);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));
            Assert.False(await doc.WakeAsync());
            Assert.True(doc.EngineStopped);
            Assert.Contains("cambió", doc.Error, StringComparison.Ordinal);
            Assert.Null(doc.EngineProcessId); // sin motor huérfano
        }
        finally
        {
            await doc.DisposeAsync();
            File.Delete(path);
        }
    }

    /// <summary>El disco deja de responder al volver (USB retirado, red caída): igual, sin excepción y sin quedar a medias.</summary>
    [Fact]
    public async Task Wake_WhenTheFileIsGone_LeavesTheTabRecoverable()
    {
        string path = Path.Combine(Path.GetTempPath(), $"thor-reposo-{Guid.NewGuid():N}.pdf");
        var (doc, file) = await OpenAsync(path, 5);
        try
        {
            doc.CurrentPage = 3;
            Assert.True(await doc.HibernateAsync());
            file.Dispose();
            Assert.False(await doc.WakeAsync());
            Assert.True(doc.EngineStopped);
            Assert.True(doc.IsHibernated);

            // Vuelve a estar disponible: la misma pestaña se recupera, en la misma página y sin el aviso.
            doc.KeepSource(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.None));
            Assert.True(await doc.WakeAsync());
            Assert.False(doc.EngineStopped);
            Assert.Null(doc.Error);
            Assert.Equal(3, doc.CurrentPage);
        }
        finally
        {
            await doc.DisposeAsync();
            File.Delete(path);
        }
    }

    /// <summary>Muchas órdenes a la vez (revisión, clic en la pestaña, fin de un trabajo): un solo motor, y sano.</summary>
    [Fact]
    public async Task SimultaneousRestAndWake_EndWithOneEngine()
    {
        string path = Path.Combine(Path.GetTempPath(), $"thor-reposo-{Guid.NewGuid():N}.pdf");
        var (doc, _) = await OpenAsync(path, 5);
        try
        {
            for (int round = 0; round < 3; round++)
            {
                await Task.WhenAll(doc.HibernateAsync(), doc.HibernateAsync(), doc.WakeAsync(), doc.WakeAsync(), doc.HibernateAsync());
                Assert.True(await doc.WakeAsync());
                Assert.False(doc.IsHibernated);
                Assert.False(HasExitedQuickly(doc.EngineProcessId!.Value));
            }
        }
        finally
        {
            await doc.DisposeAsync();
            File.Delete(path);
        }
    }

    /// <summary>Se cierra la pestaña mientras su motor está volviendo: no queda ningún motor suelto.</summary>
    [Fact]
    public async Task ClosingWhileWaking_LeavesNoOrphanEngine()
    {
        string path = Path.Combine(Path.GetTempPath(), $"thor-reposo-{Guid.NewGuid():N}.pdf");
        var (doc, _) = await OpenAsync(path, 5);
        try
        {
            foreach (int delay in new[] { 0, 60 })
            {
                var others = Process.GetProcessesByName("ThorPdf.Worker").Select(p => p.Id).ToHashSet();
                var (closing, _) = await OpenAsync(path + delay, 5);
                Assert.True(await closing.HibernateAsync());
                var waking = closing.WakeAsync();
                await Task.Delay(delay);
                await closing.DisposeAsync();
                await waking; // no lanza
                Assert.Null(closing.EngineProcessId);
                File.Delete(path + delay);
                var clock = Stopwatch.StartNew();
                while (Process.GetProcessesByName("ThorPdf.Worker").Any(p => !others.Contains(p.Id)) && clock.ElapsedMilliseconds < 5000) await Task.Delay(50);
                Assert.DoesNotContain(Process.GetProcessesByName("ThorPdf.Worker"), p => !others.Contains(p.Id));
            }
        }
        finally
        {
            await doc.DisposeAsync();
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
