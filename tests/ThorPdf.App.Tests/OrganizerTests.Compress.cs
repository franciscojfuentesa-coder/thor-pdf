using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>Comprimir en la ventana real: valores a mano, tamaño máximo, estimación, comparación, cancelar, y guardar sin volver a comprimir.</summary>
public sealed partial class OrganizerTests
{
    private string Illustrated()
    {
        string path = Path.Combine(_dir, "Fotos.pdf");
        EngineMemoryExperiment.WriteIllustrated(path, 4, withText: true);
        return path;
    }

    private static void Compress(MainWindow w) => WpfThread.Wait((Task)Call(w, "CompressAsync")!);

    [Fact]
    public void Compressing_ShowsBothPages_AndSavesACopy() => Session(w =>
    {
        string path = Illustrated(), target = Path.Combine(_dir, "liviano.pdf");
        byte[] original = File.ReadAllBytes(path);
        var doc = Open(w, path);
        w.ChooseTarget = _ => target;
        w.AskCompress = _ => new CompressChoice(CompressLevels.Balanced);
        w.ReviewCompressed = window =>
        {
            window.Show();
            WpfThread.Wait(window.Shown);
            var (before, after) = window.Sheets;
            Assert.Equal((before.Width, before.Height), (after.Width, after.Height)); // a la misma escala
            byte[] a = Pixels(before), b = Pixels(after);
            Assert.NotEqual(a, b); // no es dos veces la misma
            Assert.InRange(a.Zip(b, (x, y) => Math.Abs(x - y)).Average(), 0, 12);
            LookTests.Save((FrameworkElement)window.Content, "comparar-compresion");

            window.ScaleChoice.SelectedIndex = 2; // 200 %
            WpfThread.Wait(window.Shown);
            WpfThread.Pump();
            window.Sides.Before.ScrollToVerticalOffset(300);
            window.Sides.Before.ScrollToHorizontalOffset(120);
            WpfThread.Pump();
            Assert.Equal((120.0, 300.0), (window.Sides.After.HorizontalOffset, window.Sides.After.VerticalOffset)); // se mueven juntas
            LookTests.Save((FrameworkElement)window.Content, "comparar-compresion-200");
            window.Close();
            return true;
        };
        Compress(w);
        Assert.InRange(new FileInfo(target).Length, 1, original.Length * 6 / 10);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Contains("Catalogo de ejemplo 4", Text(Open(w, target), 3), StringComparison.Ordinal);

        static byte[] Pixels(Image image)
        {
            var bitmap = (BitmapSource)image.Source;
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            return pixels;
        }
    });

    [Fact]
    public void DiscardingOrCancelling_WritesNothing() => Session(w =>
    {
        string path = Illustrated();
        byte[] original = File.ReadAllBytes(path);
        Open(w, path);
        string[] before = Directory.GetFiles(_dir);
        w.ChooseTarget = _ => throw new InvalidOperationException("No debía pedir dónde guardar.");
        w.AskCompress = _ => new CompressChoice(CompressLevels.Balanced);
        w.ReviewCompressed = _ => false;
        Compress(w);
        Assert.Contains("descartada", w.StatusText.Text, StringComparison.Ordinal);

        // Esc mientras busca el tamaño.
        w.AskCompress = _ => new CompressChoice(CompressPlan.Steps[0], 200_000, 5);
        w.ReviewCompressed = _ => throw new InvalidOperationException("Se había cancelado.");
        // Con el primer avance que se vea: mirar cada tanto podía llegar tarde.
        bool cancelled = false;
        w.WorkBar.Bar.ValueChanged += (_, e) =>
        {
            if (cancelled || e.NewValue <= 0) return;
            cancelled = true;
            w.WorkBar.Cancel();
        };
        var running = (Task)Call(w, "CompressAsync")!;
        WpfThread.Wait(running);
        Assert.True(cancelled, "Terminó sin mostrar ningún avance.");
        Assert.Contains("cancelada", w.StatusText.Text, StringComparison.Ordinal);
        Assert.Equal(before, Directory.GetFiles(_dir));
        Assert.Equal(original, File.ReadAllBytes(path));
    });

    [Fact]
    public void ATargetSize_IsReached_OrItSaysExactlyHowFarItGot() => Session(w =>
    {
        string path = Illustrated(), target = Path.Combine(_dir, "liviano.pdf");
        long size = new FileInfo(path).Length, max = size / 4;
        Open(w, path);
        w.ChooseTarget = _ => target;
        w.AskCompress = _ => new CompressChoice(CompressPlan.Steps[0], max, 5);
        w.ReviewCompressed = window =>
        {
            window.Close();
            return true;
        };
        w.AskTargetMissed = _ => throw new InvalidOperationException("Sí cabía.");
        Compress(w);
        Assert.InRange(new FileInfo(target).Length, 1, max);

        // No se puede: hay que decidir antes de guardar, con las cifras a la vista.
        File.Delete(target);
        w.AskCompress = _ => new CompressChoice(CompressPlan.Steps[0], 5_000, 1);
        IReadOnlyList<string> lines = [];
        w.AskTargetMissed = d =>
        {
            Assert.False(File.Exists(target));
            Assert.True(d.CanSave);
            lines = d.Lines;
            return TargetMissed.Save;
        };
        Compress(w);
        Assert.Contains($"({5_000:N0} bytes)", lines[0], StringComparison.Ordinal);
        Assert.Contains($"({size:N0} bytes)", lines[1], StringComparison.Ordinal);
        Assert.Contains($"({new FileInfo(target).Length:N0} bytes)", lines[2], StringComparison.Ordinal);
        Assert.EndsWith(" %", lines[3], StringComparison.Ordinal);
    });

    [Fact]
    public void MissingTheTarget_NeverSavesByItself_AndCanGoBackToTheSettings() => Session(w =>
    {
        string path = Illustrated();
        Open(w, path);
        string[] before = Directory.GetFiles(_dir);
        w.ChooseTarget = _ => throw new InvalidOperationException("No debía pedir dónde guardar.");
        w.ReviewCompressed = _ => throw new InvalidOperationException("No se había aceptado.");
        var answers = new Queue<TargetMissed>([TargetMissed.Adjust, TargetMissed.Cancel]);
        int asked = 0;
        w.AskCompress = _ =>
        {
            asked++;
            return new CompressChoice(CompressPlan.Steps[0], 5_000, 1);
        };
        w.AskTargetMissed = _ => answers.Dequeue();
        Compress(w);
        Assert.Equal((2, 0), (asked, answers.Count)); // «Ajustar» vuelve a preguntar; «Cancelar», no
        Assert.Contains("No se guardó nada", w.StatusText.Text, StringComparison.Ordinal);
        Assert.Equal(before, Directory.GetFiles(_dir));
    });

    /// <summary>La ventana real: cada botón hace lo suyo, Enter no acepta solo, y sin nada útil que guardar no se ofrece.</summary>
    [Fact]
    public void TheMissedTargetDialog_AsksPlainly() => Session(w =>
    {
        foreach (var (useful, pick, expected) in new[] { (true, 0, TargetMissed.Save), (true, 1, TargetMissed.Adjust), (true, 2, TargetMissed.Cancel), (false, 1, TargetMissed.Adjust) })
        {
            var dialog = new TargetMissedDialog(1_048_576, 11_102_282, 9_036_939, useful) { Owner = w };
            dialog.Loaded += (_, _) => dialog.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, () =>
            {
                var (save, adjust, cancel) = dialog.Choices;
                Assert.Equal(useful, dialog.CanSave);
                Assert.All(new[] { save, adjust, cancel }, b => Assert.False(b.IsDefault));
                Assert.True(cancel.IsCancel);
                if (useful && pick == 0) LookTests.Save(dialog, "139-tamano-no-alcanzado");
                typeof(System.Windows.Controls.Primitives.ButtonBase).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(new[] { save, adjust, cancel }[pick], null);
            });
            Assert.Equal(expected, dialog.Ask());
            Assert.Equal(["Tamaño solicitado: " + Size(1_048_576), "Tamaño original: " + Size(11_102_282), "Mejor resultado obtenido: " + Size(9_036_939), $"Reducción conseguida: {18.6:0.0} %"], dialog.Lines);

            static string Size(long bytes) => $"{MainWindow.FormatSize(bytes)} ({bytes:N0} bytes)";
        }
    });

    [Fact]
    public void ADocumentWithoutPhotos_SaysThereIsNothingToSave() => Session(w =>
    {
        Open(w, Sample("Texto", 3));
        w.AskCompress = _ => new CompressChoice(CompressLevels.All[2].Request);
        w.ReviewCompressed = _ => throw new InvalidOperationException("No había nada que comparar.");
        string? said = null;
        w.NothingToSave = text => said = text;
        Compress(w);
        Assert.Contains("No se guardó nada", said, StringComparison.Ordinal);
    });

    [Fact]
    public void TheDialog_ChecksItsValues_AndEstimates() => Session(w =>
    {
        var doc = Open(w, Illustrated());
        var dialog = new CompressDialog(doc.Title, doc.FileSize, r => doc.Client!.EstimateCompressionAsync(r, CancellationToken.None));
        dialog.Show();
        var (dpi, quality, megabytes, ok) = (Get<TextBox>(dialog, "_dpi"), Get<TextBox>(dialog, "_quality"), Get<TextBox>(dialog, "_megabytes"), Get<Button>(dialog, "_ok"));
        Assert.Equal(CompressLevels.Balanced, dialog.Read(out _)!.Request);
        WpfThread.PumpUntil(() => dialog.Estimated.StartsWith("Estimación: alrededor de", StringComparison.Ordinal));

        Get<RadioButton>(dialog, "_custom").IsChecked = true;
        foreach (var (d, q, good) in new[] { ("50", "20", true), ("600", "95", true), ("49", "75", false), ("601", "75", false), ("150", "19", false), ("150", "96", false), ("", "75", false), ("ciento", "75", false), ("150", "7,5", false), ("150", "-75", false) })
        {
            (dpi.Text, quality.Text) = (d, q);
            Assert.Equal((good, good), (dialog.Read(out _) is not null, ok.IsEnabled));
            Assert.Equal(good, dialog.Problem.Length == 0);
        }

        // Lo que estima se parece a lo que resulta.
        (dpi.Text, quality.Text) = ("72", "40");
        WpfThread.PumpUntil(() => dialog.Estimated.StartsWith("Estimación: alrededor de", StringComparison.Ordinal));
        var request = dialog.Read(out _)!.Request;
        var estimate = WpfThread.Wait(doc.Client!.EstimateCompressionAsync(request, CancellationToken.None));
        var result = WpfThread.Wait(doc.Client!.CompressAsync(request, CancellationToken.None));
        Assert.InRange(doc.FileSize - estimate.Saved, result.Pdf.Length * 0.8, result.Pdf.Length * 1.25);

        Get<RadioButton>(dialog, "_target").IsChecked = true;
        megabytes.Text = "0,5";
        Assert.Equal((512 * 1024L, 3), (dialog.Read(out _)!.MaxBytes, dialog.Read(out _)!.Lowest));
        Assert.Equal("", dialog.Estimated);
        megabytes.Text = "1999"; // ya pesa menos
        Assert.False(ok.IsEnabled);
        Assert.Contains("ya pesa menos", dialog.Problem, StringComparison.Ordinal);
        dialog.Close();
    });

    /// <summary>Guardar no comprime: las fotos salen con los mismos bytes que tenían, aunque se guarde muchas veces.</summary>
    [Fact]
    public void Saving_NeverCompressesPhotosAgain() => Session(w =>
    {
        string path = Illustrated();
        byte[] original = File.ReadAllBytes(path);
        var doc = Open(w, path);
        for (int i = 0; i < 2; i++)
        {
            WpfThread.Wait(doc.AddNoteAsync(doc.Pages[0], 0.2, 0.1 + i * 0.1, $"Nota {i}", 0xFFE600));
            Assert.Equal(path, WpfThread.Wait((Task<string?>)Call(w, "SaveToAsync", doc, path, 0, false)!));
        }
        byte[] saved = File.ReadAllBytes(path);
        Assert.True(saved.AsSpan().StartsWith(original)); // lo de antes, intacto: también las fotos
        Assert.InRange(saved.Length - original.Length, 1, 60_000);
    });
}
