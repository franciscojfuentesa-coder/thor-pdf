using System.IO;
using System.Windows.Threading;
using ThorPdf.App;
using ThorPdf.App.Engine;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Engine.Tests;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>El OCR desde su ventana y con el motor aislado: qué páginas, qué se omite, cancelar y qué se dice antes de agregar.</summary>
[Collection("Preferencias")]
public sealed class OcrWindowTests : ConversionWindow
{
    private const string Header = "BT /F1 9 Tf 72 815 Td (Expediente ficticio numero 00431, copia de ejemplo) Tj ET\n";
    private static byte[]? s_scan;

    private static byte[] Scan() => s_scan ??= Task.Run(async () =>
    {
        await using var engine = await RenderClient.StartAsync(null, CancellationToken.None);
        await engine.OpenAsync(ScanPdf.Document(null, ScanPdf.Text(ScanPdf.Lines)), null, CancellationToken.None);
        return ScanPdf.Scan(await engine.RenderAsync(new RenderPageRequest(0, ScanPdf.Width, ScanPdf.Height, 0), CancellationToken.None));
    }).GetAwaiter().GetResult();

    /// <summary>1 escaneo con encabezado digital · 2 digital · 3 escaneo ya reconocido · 4 en blanco · 5 escaneo.</summary>
    private static byte[] Mixed() => ScanPdf.Document(Scan(), ScanPdf.Picture + Header, ScanPdf.Text(ScanPdf.Lines), ScanPdf.Picture + ScanPdf.Layer("capa anterior"), " ", ScanPdf.Picture);

    private static async Task<string[]> Texts(byte[] pdf, int pages)
    {
        await using var engine = await RenderClient.StartAsync(null, CancellationToken.None);
        await engine.OpenAsync(pdf, null, CancellationToken.None);
        var texts = new string[pages];
        for (int i = 0; i < pages; i++) texts[i] = await engine.ExtractTextAsync(i, CancellationToken.None);
        return texts;
    }

    private static int Times(string text, string word) => text.Split(word).Length - 1;

    private static OcrWindow Open(byte[] pdf, int pages, List<byte[]> saved, string title = "Ficticio.pdf")
    {
        var window = new OcrWindow(title, pages, 2, () => Task.FromResult<byte[]?>(pdf), result =>
        {
            saved.Add(result);
            return Task.CompletedTask;
        }) { ShowActivated = false };
        window.Show();
        return window;
    }

    [Fact]
    public void OnlyWhatNeedsIt_IsRead_AndTheResultIsShownFirst() => With(Document(1), (_, _) =>
    {
        byte[] pdf = Mixed();
        var saved = new List<byte[]>();
        var window = Open(pdf, 5, saved);
        LookTests.Save(window, "139-ocr-opciones");
        WpfThread.Wait(window.RunAsync());
        Assert.Empty(saved); // primero se ve qué se obtuvo
        Assert.True(window.State.CanAdd);
        string told = string.Join('\n', window.State.Result);
        Assert.Contains("en 2 página(s): 1, 5.", told, StringComparison.Ordinal);
        Assert.Contains("ya tienen texto: 2.", told, StringComparison.Ordinal);
        Assert.Contains("ya tenían un OCR: 3.", told, StringComparison.Ordinal);
        Assert.Contains("sin letras que reconocer: 4.", told, StringComparison.Ordinal);
        Assert.Matches(@"Tamaño del PDF: .+ → .+ \(\+.+, \+.+ %\)", told);
        LookTests.Save(window, "139-ocr-resultado");
        WpfThread.Wait(window.AddAsync());
        Assert.False(window.IsVisible);
        byte[] result = Assert.Single(saved);
        Assert.True(result.Length < pdf.Length + 60_000, $"{pdf.Length} → {result.Length}"); // las imágenes no se guardan otra vez
        var texts = WpfThread.Wait(Texts(result, 5));
        Assert.Equal((1, 1), (Times(texts[0], "arrendataria"), Times(texts[0], "Expediente")));
        Assert.Equal(1, Times(texts[1], "arrendataria"));
        Assert.Contains("capa anterior", texts[2], StringComparison.Ordinal);
        Assert.Equal(1, Times(texts[4], "arrendataria"));
    });

    [Fact]
    public void ARange_LeavesTheOtherPagesAlone() => With(Document(1), (_, _) =>
    {
        var saved = new List<byte[]>();
        var window = Open(ScanPdf.Document(Scan(), [.. Enumerable.Repeat(ScanPdf.Picture, 10)]), 10, saved);
        window.Choose("", skip: true);
        Assert.Equal([1], window.ChosenPages()!);
        window.Choose("1,3,8-10,3", skip: true); // repetida: una sola vez
        Assert.Equal([0, 2, 7, 8, 9], window.ChosenPages()!);
        foreach (string wrong in new[] { "11", "0", "2-x", "", "a" })
        {
            window.Choose("1", true);
            window.Choose(wrong.Length == 0 ? " " : wrong, true);
            Assert.Null(window.ChosenPages());
            Assert.NotEmpty(window.State.Error);
        }
        window.Choose("8-9", skip: true);
        WpfThread.Wait(window.RunAsync());
        WpfThread.Wait(window.AddAsync());
        var texts = WpfThread.Wait(Texts(Assert.Single(saved), 10));
        Assert.Equal([7, 8], Enumerable.Range(0, 10).Where(i => texts[i].Contains("arrendataria", StringComparison.Ordinal)));
    });

    /// <summary>Reconocer otra vez reemplaza lo anterior: nunca queda dos veces.</summary>
    [Fact]
    public void ReadingAgain_ReplacesTheOldText() => With(Document(1), (_, _) =>
    {
        var saved = new List<byte[]>();
        var window = Open(Mixed(), 5, saved);
        window.Choose("2-3", skip: false);
        LookTests.Save(window, "139-ocr-de-nuevo");
        WpfThread.Wait(window.RunAsync());
        WpfThread.Wait(window.AddAsync());
        var texts = WpfThread.Wait(Texts(Assert.Single(saved), 5));
        Assert.Equal(1, Times(texts[1], "arrendataria"));
        Assert.Equal(1, Times(texts[2], "arrendataria"));
        Assert.DoesNotContain("capa anterior", texts[2], StringComparison.Ordinal);
    });

    [Fact]
    public void WhenNothingIsNeeded_ItSaysSo_AndOffersNothing() => With(Document(1), (_, _) =>
    {
        var saved = new List<byte[]>();
        var window = Open(ScanPdf.Document(null, ScanPdf.Text(ScanPdf.Lines), ScanPdf.Text(ScanPdf.Lines)), 2, saved);
        WpfThread.Wait(window.RunAsync());
        Assert.False(window.State.CanAdd);
        Assert.Contains(window.State.Result, l => l.Contains("ya tienen texto", StringComparison.Ordinal));
        window.Close();
        Assert.Empty(saved);
    });

    /// <summary>Cancelar a mitad de una página responde enseguida, no entrega nada y no deja ningún motor abierto.</summary>
    [Fact]
    public void Cancelling_IsImmediate_AndLeavesNothing() => With(Document(1), (_, _) =>
    {
        var before = Engines();
        var saved = new List<byte[]>();
        var window = Open(ScanPdf.Document(Scan(), [.. Enumerable.Repeat(ScanPdf.Picture, 30)]), 30, saved);
        var run = window.RunAsync();
        WpfThread.PumpUntil(() => window.State.Done >= 1);
        LookTests.Save(window, "139-ocr-avance");
        Assert.True(window.State.Working);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        window.Close();
        WpfThread.Wait(run);
        Assert.True(clock.ElapsedMilliseconds < 5000, $"Tardó {clock.ElapsedMilliseconds} ms.");
        Assert.Empty(saved);
        WpfThread.PumpUntil(() => Engines().IsSubsetOf(before));

        static HashSet<int> Engines() => [.. System.Diagnostics.Process.GetProcessesByName("ThorPdf.Worker").Select(p => p.Id)];
    });

    [Fact]
    public void TheSummary_SaysTheSizes()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("es-CL");
        try
        {
            var summary = new OcrSummary { Before = 10_000_000, After = 10_250_000 };
            Assert.EndsWith("+2,5 %)", summary.Sizes, StringComparison.Ordinal);
            summary.After = 9_000_000;
            Assert.EndsWith("−10 %)", summary.Sizes, StringComparison.Ordinal);
            Assert.Equal("85 KB → 88 KB (+3 KB, +3 %)", new OcrSummary { Before = 85 * 1024 + 900, After = 88 * 1024 + 480 }.Sizes);
            summary.Add(1, new OcrPageResult(12, OcrOutcome.Read, 55));
            summary.Add(2, new OcrPageResult(0, OcrOutcome.Read));
            summary.Failed.Add(3);
            Assert.Equal((12, 1, 1, 1), (summary.Words, summary.Read.Count, summary.Empty.Count, summary.Doubtful.Count));
            Assert.Equal(5, summary.Lines().Count());
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }
}
