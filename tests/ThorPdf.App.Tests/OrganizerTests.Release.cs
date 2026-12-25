using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using ThorPdf.App.Printing;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>Las ventanas de organizar, comprimir, comparar e imprimir guardan páginas dibujadas: al cerrarlas no puede quedar nada de ellas en memoria.</summary>
public sealed partial class OrganizerTests
{
    [Fact]
    public void ClosedWindowsAndDocuments_AreReleased() => Session(w =>
    {
        w.ChooseTarget = _ => throw new InvalidOperationException("No debía pedir dónde guardar.");
        w.AskCompress = _ => new CompressChoice(CompressLevels.Balanced);
        const int Rounds = 4;
        var refs = new Dictionary<string, List<WeakReference>>();
        string photos = Illustrated();
        for (int round = 0; round < Rounds; round++)
        {
            string path = Path.Combine(_dir, $"Vuelta {round}.pdf");
            File.Copy(photos, path);
            Use(w, path, refs);
        }
        Open(w, Sample("Ultimo", 2)); // la ventana puede seguir refiriéndose al documento que se ve
        for (int i = 0; i < 4; i++)
        {
            WpfThread.Pump();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        Assert.Equal(5, refs.Count);
        // WPF recuerda el último elemento con foco: puede quedar uno de cada clase, pero no puede ir sumando.
        string left = string.Join(", ", refs.Select(r => $"{r.Key} {r.Value.Count(x => x.IsAlive)} de {r.Value.Count}"));
        Record($"Ventanas y documentos que quedan en memoria: {left}.");
        Assert.True(refs.Values.All(r => r.Count == Rounds && r.Count(x => x.IsAlive) <= 1), left);
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Use(MainWindow w, string path, Dictionary<string, List<WeakReference>> refs)
    {
        void Remember(string kind, object target)
        {
            if (!refs.TryGetValue(kind, out var list)) refs[kind] = list = [];
            list.Add(new WeakReference(target));
        }

        var doc = Open(w, path);
        Remember("documento", doc);

        var organizer = Organize(w, doc);
        Remember("organizar", organizer);
        Choose(organizer, 1, 2);
        Key(organizer, "DuplicateSelected");
        Key(organizer, "Undo");
        organizer.Close();

        w.ReviewCompressed = window =>
        {
            Remember("comparar", window);
            window.Show();
            WpfThread.Wait(window.Shown);
            window.Close();
            return false;
        };
        Compress(w);
        w.ReviewCompressed = null;

        var dialog = new CompressDialog(doc.Title, doc.FileSize, r => doc.Client!.EstimateCompressionAsync(r, CancellationToken.None));
        Remember("comprimir", dialog);
        dialog.Show();
        WpfThread.PumpUntil(() => dialog.Estimated.Length > 0);
        dialog.Close();

        var print = new PrintWindow((choice, n) => new PdfPaginator(doc.Client!, doc.Pages, choice.Pages, new Size(600, 800), null, choice.Comments).PreviewAsync(n, PrintWindow.PreviewDpi), c => c.Pages.Length, 1, 0, false) { ShowActivated = false };
        Remember("imprimir", print);
        print.Show();
        WpfThread.Wait(print.Shown);
        print.Close();

        WpfThread.Wait(w.CloseDocumentAsync(doc));
        WpfThread.Pump();
    }
}
