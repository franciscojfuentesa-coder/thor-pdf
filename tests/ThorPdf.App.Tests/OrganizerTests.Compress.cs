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
        var running = (Task)Call(w, "CompressAsync")!;
        WpfThread.PumpUntil(() => w.StatusText.Text.StartsWith("Comprimiendo", StringComparison.Ordinal));
        Get<CancellationTokenSource>(w, "_cancelWork").Cancel();
        WpfThread.Wait(running);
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
        string? problem = null;
        w.ReviewCompressed = window =>
        {
            problem = FindText(window, "No se pudo llegar");
            window.Close();
            return true;
        };
        Compress(w); // el mejor intento puede no ser el último: igual se comprueba y se guarda
        Assert.Null(problem);
        Assert.InRange(new FileInfo(target).Length, 1, max);

        File.Delete(target);
        w.AskCompress = _ => new CompressChoice(CompressPlan.Steps[0], 5_000, 1);
        Compress(w);
        Assert.NotNull(problem);
        Assert.Contains($"({new FileInfo(target).Length:N0} bytes)", problem, StringComparison.Ordinal);
    });

    private static string? FindText(DependencyObject at, string start) =>
        at is TextBlock text && text.Text.StartsWith(start, StringComparison.Ordinal) ? text.Text
        : LogicalTreeHelper.GetChildren(at).OfType<DependencyObject>().Select(c => FindText(c, start)).FirstOrDefault(t => t is not null);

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
