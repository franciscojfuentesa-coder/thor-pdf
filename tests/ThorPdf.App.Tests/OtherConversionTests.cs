using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ThorPdf.App;
using ThorPdf.App.Engine;
using ThorPdf.Core;
using ThorPdf.Core.Conversion;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using ThorPdf.Engine.Tests;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>Las demás conversiones desde la ventana: Excel, PowerPoint, texto, páginas a imágenes, imágenes a PDF y Office a PDF.</summary>
[Collection("Preferencias")]
public sealed class OtherConversionTests : ConversionWindow
{
    /// <summary>Una tabla con líneas, un párrafo y, en la segunda hoja, solo texto.</summary>
    private static byte[] Tables()
    {
        var page = new StringBuilder("BT /F1 11 Tf 72 760 Td (Parrafo ficticio fuera de la tabla.) Tj ET 0.8 w ");
        string[][] rows = [["Concepto", "Monto", "Fecha"], ["Arriendo", "$1.250.000", "25/12/2026"], ["Luz", "$35.900", "26/12/2026"], ["Codigo", "001234", "=1+1"]];
        for (int r = 0; r <= rows.Length; r++) page.Append($"72 {720 - 24 * r} m 432 {720 - 24 * r} l S ");
        for (int c = 0; c <= 3; c++) page.Append($"{72 + 120 * c} 720 m {72 + 120 * c} {720 - 24 * rows.Length} l S ");
        for (int r = 0; r < rows.Length; r++)
        {
            for (int c = 0; c < 3; c++) page.Append($"BT /F1 11 Tf {78 + 120 * c} {704 - 24 * r} Td ({rows[r][c]}) Tj ET ");
        }
        return MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"), MiniPdf.Obj("<< /Type /Pages /Count 2 /Kids [4 0 R 6 0 R] >>"), MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents 5 0 R >>"), MiniPdf.Stream("", page.ToString()),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 842 595] /Resources << /Font << /F1 3 0 R >> >> /Contents 7 0 R >>"),
            MiniPdf.Stream("", "BT /F1 11 Tf 72 400 Td (Segunda hoja, acostada y sin tablas.) Tj ET"),
        ]);
    }

    private string[] Files() => [.. Directory.GetFiles(_dir).Select(Path.GetFileName).Where(n => !n!.EndsWith(".json", StringComparison.Ordinal)).Order()!];

    private static string Part(string file, string name)
    {
        using var zip = ZipFile.OpenRead(file);
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    // ---------------------------------------------------------------- Excel, PowerPoint y texto

    [Fact]
    public void TheSheetMode_IsAsked_AndRemembered() => With(Document(1), (w, _) =>
    {
        Assert.Equal(SheetMode.Pages, Preferences.SheetMode);
        Answer<SheetModeDialog>(w, d =>
        {
            var options = All<RadioButton>(d).ToList();
            Assert.Equal(4, options.Count);
            Assert.Equal("modalidad-Pages", AutomationProperties.GetAutomationId(options.Single(o => o.IsChecked == true)));
            LookTests.Save(d, "139-modalidad-excel");
            options[2].IsChecked = true;
            Click(d, "Continuar…");
        });
        Assert.Equal(SheetMode.Joined, SheetModeDialog.Ask(w));
        Preferences.Reset();
        Assert.Equal(SheetMode.Joined, Preferences.SheetMode);
        File.WriteAllText(Preferences.FilePath, """{ "SheetMode": 77 }""");
        Preferences.Reset();
        Assert.Equal(SheetMode.Pages, Preferences.SheetMode);
    });

    [Theory]
    [InlineData(SheetMode.Pages, 2)]
    [InlineData(SheetMode.Tables, 1)]
    [InlineData(SheetMode.Joined, 1)]
    [InlineData(SheetMode.Picture, 2)]
    public void Excel_InEveryMode(SheetMode mode, int sheets) => With(Tables(), (w, doc) =>
    {
        Preferences.SheetMode = mode;
        string? note = null, target = Path.Combine(_dir, "Salida.xlsx");
        w.Converted = n => note = n;
        Assert.True(WpfThread.Wait(w.ConvertBuiltInAsync(doc, doc.Client!, BuiltInFormat.Excel, target)));
        using (var zip = ZipFile.OpenRead(target)) Assert.Equal(sheets, zip.Entries.Count(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal)));
        string first = Part(target, "xl/worksheets/sheet1.xml");
        Assert.DoesNotContain("<f", first.Replace("<fo", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal(mode != SheetMode.Picture, first.Contains("<v>1250000</v>", StringComparison.Ordinal));
        Assert.Equal(mode != SheetMode.Picture, first.Contains("001234", StringComparison.Ordinal));
        Assert.Equal(mode == SheetMode.Pages, first.Contains("fuera de la tabla", StringComparison.Ordinal));
        Assert.Contains($"2 página(s) convertida(s) en {sheets} hoja(s)", note!, StringComparison.Ordinal);
        Assert.Equal(mode is SheetMode.Tables or SheetMode.Joined, note!.Contains("Páginas sin tablas, no incluidas: 2.", StringComparison.Ordinal));
        Assert.Equal(mode == SheetMode.Picture, note!.Contains("solo imágenes", StringComparison.Ordinal));
        Assert.Equal(["Ficticio.pdf", "Salida.xlsx"], Files());
    });

    [Fact]
    public void Excel_WithoutTables_SaysSo_AndWritesNothing() => With(Document(1), (w, doc) =>
    {
        Preferences.SheetMode = SheetMode.Tables;
        string? note = null;
        w.Converted = n => note = n;
        Assert.False(WpfThread.Wait(w.ConvertBuiltInAsync(doc, doc.Client!, BuiltInFormat.Excel, Path.Combine(_dir, "Salida.xlsx"))));
        Assert.Contains("Una hoja por página", note!, StringComparison.Ordinal);
        Assert.Equal(["Ficticio.pdf"], Files());
    });

    [Fact]
    public void PowerPoint_AndText_FromTheWindow() => With(Document(3), (w, doc) =>
    {
        string? note = null, slides = Path.Combine(_dir, "Salida.pptx"), text = Path.Combine(_dir, "Salida.txt");
        w.Converted = n => note = n;
        Assert.True(WpfThread.Wait(w.ConvertBuiltInAsync(doc, doc.Client!, BuiltInFormat.PowerPoint, slides)));
        using (var zip = ZipFile.OpenRead(slides))
        {
            Assert.Equal(3, zip.Entries.Count(e => e.FullName.StartsWith("ppt/slides/slide", StringComparison.Ordinal)));
            Assert.Equal(3, zip.Entries.Count(e => e.FullName.StartsWith("ppt/media/", StringComparison.Ordinal)));
        }
        Assert.Contains("Titulo ficticio 1", Part(slides, "ppt/notesSlides/notesSlide1.xml"), StringComparison.Ordinal);
        Assert.DoesNotContain("TAPADO", Part(slides, "ppt/notesSlides/notesSlide1.xml"), StringComparison.Ordinal);
        Assert.Contains("3 diapositiva(s)", note!, StringComparison.Ordinal);

        Assert.True(WpfThread.Wait(w.ConvertBuiltInAsync(doc, doc.Client!, BuiltInFormat.Text, text)));
        string written = File.ReadAllText(text);
        Assert.Contains($"===== Página 3 ====={Environment.NewLine}{Environment.NewLine}Titulo ficticio 3", written, StringComparison.Ordinal);
        Assert.DoesNotContain("TAPADO", written, StringComparison.Ordinal);
        Assert.Contains("Páginas: 2.", note!, StringComparison.Ordinal);
    });

    // ---------------------------------------------------------------- Páginas a imágenes

    [Fact]
    public void TheImageDialog_SaysTheSize_AndChecksWhatIsTyped() => With(Document(1), (_, _) =>
    {
        (double, double)[] sheets = [.. Enumerable.Repeat((595.0, 842.0), 11), (2384.0, 3370.0)];
        var d = new ExportImagesDialog(sheets, 2) { ShowActivated = false };
        d.Show();
        d.Choose("1,3,8-10", jpeg: true, dpi: 200, quality: 85);
        WpfThread.Pump();
        Assert.Contains("5 imagen(es)", d.Said.Size, StringComparison.Ordinal);
        Assert.Contains("1652 × 2338", d.Said.Size, StringComparison.Ordinal);
        LookTests.Save(d, "139-exportar-imagenes");
        d.Close();

        ImageExportChoice? Accept(string pages, bool jpeg, int dpi, int quality, string error)
        {
            var dialog = new ExportImagesDialog(sheets, 2);
            dialog.Choose(pages, jpeg, dpi, quality);
            dialog.Accept();
            if (error.Length > 0) Assert.Contains(error, dialog.Said.Error, StringComparison.Ordinal);
            return dialog.Result;
        }
        var chosen = Accept("1,3,8-10", true, 200, 85, "")!;
        Assert.Equal([0, 2, 7, 8, 9], chosen.Pages);
        Assert.Equal((ImageExportFormat.Jpeg, 200, 85), (chosen.Format, chosen.Dpi, chosen.Quality));
        Assert.Null(Accept("40", true, 150, 85, ""));
        Assert.Null(Accept("1", true, 5000, 85, "entre 36 y 1200"));
        var big = new ExportImagesDialog(sheets, 12);
        big.Choose("12", false, 600, 90);
        Assert.Contains("menos resolución", big.Said.Size, StringComparison.Ordinal);
    });

    /// <summary>«No copiar» impide cada conversión, también la que no pasa por los botones; quitada la protección, se puede.</summary>
    [Fact]
    public void APdfThatForbidsCopying_IsNotConverted()
    {
        byte[] Protected(bool copy)
        {
            byte[] pdf = [];
            With(Tables(), (_, doc) => pdf = WpfThread.Wait(doc.Client!.ProtectAsync(new ProtectRequest("", "permisos", true, copy, true, true, true, true), CancellationToken.None)));
            return pdf;
        }
        string[] all = ["Word", "Excel", "PowerPoint", "Texto", "Imágenes"];
        List<Button> Tools(MainWindow w)
        {
            System.Windows.Input.CommandManager.InvalidateRequerySuggested(); // las herramientas se revisan solas; aquí, enseguida
            WpfThread.Pump();
            return [.. ((StackPanel)w.FindName("ToolBars")).Children.OfType<ToolRow>().SelectMany(r => r.Buttons).Where(b => Tool.GetNeeds(b) == ToolNeed.Convert)];
        }
        With(Protected(copy: false), (w, doc) =>
        {
            Assert.True(doc.IsEncrypted);
            Assert.False(doc.CanCopy);
            var told = new List<string>();
            w.Converted = told.Add;
            foreach (var format in Enum.GetValues<BuiltInFormat>()) Assert.False(WpfThread.Wait(w.ConvertBuiltInAsync(doc, doc.Client!, format, Path.Combine(_dir, "Salida.bin"))));
            w.ExportImagesCore(doc, doc.Client!, new ImageExportChoice([0], ImageExportFormat.Png, 100), [Path.Combine(_dir, "a.png")], _dir);
            Assert.Equal(5, told.Count);
            Assert.All(told, t => Assert.Contains("no permite copiar", t, StringComparison.Ordinal));
            Assert.Equal(["Ficticio.pdf"], Files());
            Assert.Equal(all.Order(), Tools(w).Select(ToolRow.Label).Order());
            Assert.All(Tools(w), b => Assert.False(b.IsEnabled));
            Assert.All(Tools(w), b => Assert.Contains("Quitar contraseña", Tool.GetWhy(b), StringComparison.Ordinal));
            // Se sigue leyendo igual.
            WpfThread.PumpUntil(() => doc.Pages[0].Image is not null);
        });
        With(Protected(copy: true), (w, doc) =>
        {
            w.Converted = _ => { };
            Assert.True(doc is { IsEncrypted: true, CanCopy: true });
            Assert.All(Tools(w), b => Assert.True(b.IsEnabled));
            Assert.True(WpfThread.Wait(w.ConvertBuiltInAsync(doc, doc.Client!, BuiltInFormat.Text, Path.Combine(_dir, "Salida.txt"))));
        });
    }

    [Fact]
    public void Pages_BecomeImages_OfTheRightSize() => With(Tables(), (w, doc) =>
    {
        w.Converted = _ => { };
        string png = Path.Combine(_dir, "a.png"), wide = Path.Combine(_dir, "b.png"), good = Path.Combine(_dir, "c.jpg"), poor = Path.Combine(_dir, "d.jpg");
        w.ExportImagesCore(doc, doc.Client!, new ImageExportChoice([0, 1], ImageExportFormat.Png, 100), [png, wide], _dir);
        w.ExportImagesCore(doc, doc.Client!, new ImageExportChoice([0], ImageExportFormat.Jpeg, 100, 95), [good], _dir);
        w.ExportImagesCore(doc, doc.Client!, new ImageExportChoice([0], ImageExportFormat.Jpeg, 100, 40), [poor], _dir);
        Assert.Equal(["a.png", "b.png", "c.jpg", "d.jpg", "Ficticio.pdf"], Files());
        BitmapFrame Open(string path)
        {
            using var s = File.OpenRead(path);
            return BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }
        Assert.Equal((826, 1169), (Open(png).PixelWidth, Open(png).PixelHeight));
        Assert.Equal((1169, 826), (Open(wide).PixelWidth, Open(wide).PixelHeight));
        Assert.Equal(100, Open(png).DpiX, 0.5);
        Assert.True(new FileInfo(poor).Length < new FileInfo(good).Length);
    });

    [Fact]
    public void Exporting_CanBeCancelled_AndEveryImageLeftIsComplete() => With(Document(60), (w, doc) =>
    {
        w.Converted = _ => { };
        Answer<ProgressDialog>(w, d =>
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(5) };
            timer.Tick += (_, _) =>
            {
                if (d.IsVisible && All<ProgressBar>(d).Single().Value < 0.05) return;
                timer.Stop();
                if (d.IsVisible) Click(d, "Cancelar");
            };
            timer.Start();
        });
        var names = Enumerable.Range(1, 60).Select(i => Path.Combine(_dir, $"p{i:000}.png")).ToList();
        w.ExportImagesCore(doc, doc.Client!, new ImageExportChoice([.. Enumerable.Range(0, 60)], ImageExportFormat.Png, 150), names, _dir);
        var made = Directory.GetFiles(_dir, "*.png");
        Assert.InRange(made.Length, 1, 59);
        foreach (string path in made)
        {
            using var s = File.OpenRead(path);
            Assert.Equal(1239, BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).PixelWidth);
        }
        Assert.Equal(made.Length + 1, Files().Length); // ni un temporal
    });

    // ---------------------------------------------------------------- Imágenes a PDF

    private string Photo(string name, int width, int height)
    {
        var pixels = new byte[width * height * 3];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i % 3 == 0 ? 60 : i * 200 / pixels.Length);
        string path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, JpegEncoder.Encode(pixels, width, height, 3, 85));
        return path;
    }

    [Fact]
    public void TheImagesWindow_ShowsHowThePageWillLook() => With(Document(1), (_, _) =>
    {
        string damaged = Path.Combine(_dir, "danada.png");
        File.WriteAllText(damaged, "esto no es una imagen");
        var window = new ImagesToPdfWindow([Photo("acostada.jpg", 400, 300), Photo("parada.jpg", 300, 400), damaged], _ => { }) { ShowActivated = false };
        window.Show();
        window.Choose(size: 1, side: 0, marginMm: "15", image: 0, turns: 0);
        WpfThread.Wait(window.PreviewAsync());
        Assert.NotNull(window.Shown.Picture);
        Assert.Contains("279 × 216 mm", window.Shown.Text, StringComparison.Ordinal);
        LookTests.Save(window, "139-imagenes-a-pdf");
        window.Choose(1, 0, "15", 0, turns: 1); // girada, la hoja automática también se para
        WpfThread.Wait(window.PreviewAsync());
        Assert.Contains("216 × 279 mm", window.Shown.Text, StringComparison.Ordinal);
        window.Choose(1, 2, "15", 1, 0);
        WpfThread.Wait(window.PreviewAsync());
        Assert.Contains("279 × 216 mm", window.Shown.Text, StringComparison.Ordinal);
        window.Choose(1, 0, "90", 1, 0);
        WpfThread.Wait(window.PreviewAsync());
        Assert.Contains("entre 0 y 50", window.Shown.Text, StringComparison.Ordinal);
        window.Choose(1, 0, "0", 2, 0);
        WpfThread.Wait(window.PreviewAsync());
        Assert.Null(window.Shown.Picture);
        Assert.NotEmpty(window.Shown.Text);
        window.Close();
    });

    /// <summary>JPEG y PNG, con giro: cada hoja mide lo pedido, y el JPEG va adentro tal cual, sin volver a comprimirse.</summary>
    [Fact]
    public void Images_AreTurned_AndKeepTheirQuality() => With(Document(1), (_, _) => WpfThread.Wait(Task.Run(async () =>
    {
        byte[] photo = File.ReadAllBytes(Photo("foto.jpg", 400, 300));
        using var ms = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new MemoryStream(photo)));
        encoder.Save(ms);
        await using var client = await RenderClient.StartAsync(null, CancellationToken.None);
        byte[] pdf = await client.ImagesToPdfAsync(new ImagesToPdfRequest([photo, photo, ms.ToArray(), ms.ToArray()], ImagePageSize.Letter, 0) { Turns = [0, 1, 0, 3] }, CancellationToken.None);
        Assert.True(pdf.AsSpan().IndexOf(photo) >= 0);
        var info = await client.OpenAsync(pdf, null, CancellationToken.None);
        Assert.Equal([(792, 612), (612, 792), (792, 612), (612, 792)], info.Pages.Select(p => ((int)p.WidthPt, (int)p.HeightPt)));
        // Al girarla a la derecha, lo que estaba arriba a la izquierda queda arriba a la derecha.
        (int, int) Bright(PageBitmap b) => Enumerable.Range(0, 4).Select(q => (X: q % 2, Y: q / 2)).MaxBy(q => Sample(b, q.X, q.Y));
        int Sample(PageBitmap b, int x, int y) => b.Pixels[b.Offset + ((b.Height / 4 + y * b.Height / 2) * b.Width + b.Width / 4 + x * b.Width / 2) * 4 + 1];
        var straight = await client.RenderAsync(new RenderPageRequest(0, 396, 306, 0), CancellationToken.None);
        var turned = await client.RenderAsync(new RenderPageRequest(1, 306, 396, 0), CancellationToken.None);
        var left = await client.RenderAsync(new RenderPageRequest(3, 306, 396, 0), CancellationToken.None);
        Assert.Equal(1, Bright(straight).Item2);  // la foto se aclara hacia abajo
        Assert.Equal(0, Bright(turned).Item1);    // girada a la derecha, lo de abajo queda a la izquierda
        Assert.Equal(1, Bright(left).Item1);
    })));

    // ---------------------------------------------------------------- Office a PDF

    [Fact]
    public void TheOfficeProgram_IsChosenAlone()
    {
        Assert.Equal(OfficeEngine.Microsoft, OfficeConverter.Choose(true, true));
        Assert.Equal(OfficeEngine.LibreOffice, OfficeConverter.Choose(false, true));
        Assert.Equal(OfficeEngine.None, OfficeConverter.Choose(false, false));
        // Solo se cierra un programa del que no hay duda: el único que apareció al convertir.
        Assert.Equal(7, OfficeConverter.Started(new HashSet<int> { 1, 2 }, new HashSet<int> { 1, 2, 7 }));
        Assert.Null(OfficeConverter.Started(new HashSet<int> { 1 }, new HashSet<int> { 1, 7, 8 }));
        Assert.Null(OfficeConverter.Started(new HashSet<int> { 1 }, new HashSet<int> { 1 }));
    }

    /// <summary>Un LibreOffice de mentira: hace lo que diga el guion con los mismos argumentos que recibiría el de verdad.</summary>
    private string Fake(string script)
    {
        string path = Path.Combine(_dir, "soffice.cmd");
        File.WriteAllText(path, "@echo off\r\n:next\r\nif \"%~1\"==\"--outdir\" goto found\r\nshift\r\ngoto next\r\n:found\r\n" + script + "\r\n");
        return path;
    }

    private static HashSet<string> WorkFolders() => [.. Directory.GetDirectories(Path.GetTempPath(), "thorpdf-lo-*")];

    [Fact]
    public async Task LibreOffice_Converts_AndLeavesNoTraces()
    {
        var before = WorkFolders();
        string source = Path.Combine(_dir, "Carta ficticia.odt"), pdf = Path.Combine(_dir, "hecho.pdf"), target = Path.Combine(_dir, "Carta.pdf");
        File.WriteAllText(source, "x");
        File.WriteAllBytes(pdf, Document(1));
        await OfficeConverter.LibreOfficeToPdfAsync(Fake($"copy \"{pdf}\" \"%~2\\Carta ficticia.pdf\" >nul"), source, target);
        Assert.Equal(File.ReadAllBytes(pdf), File.ReadAllBytes(target));
        Assert.Equal(before, WorkFolders());
        File.Delete(target);
        await Assert.ThrowsAsync<IOException>(() => OfficeConverter.LibreOfficeToPdfAsync(Fake("exit /b 1"), source, target)); // no hizo nada
        Assert.False(File.Exists(target));
        Assert.Equal(before, WorkFolders());
    }

    /// <summary>Cancelar termina también el proceso que LibreOffice lanzó, no toca el destino y borra lo temporal.</summary>
    [Fact]
    public async Task LibreOffice_CanBeCancelled_WithoutOrphans()
    {
        var before = WorkFolders();
        string source = Path.Combine(_dir, "Carta.odt"), target = Path.Combine(_dir, "Carta.pdf"), mark = Path.Combine(_dir, "empezo");
        File.WriteAllText(source, "x");
        File.WriteAllText(target, "el anterior");
        static HashSet<int> Pings() => [.. Process.GetProcessesByName("PING").Select(p => p.Id)];
        var others = Pings();
        using var stop = new CancellationTokenSource();
        var task = OfficeConverter.LibreOfficeToPdfAsync(Fake($"echo x > \"{mark}\"\r\nping -n 120 127.0.0.1 >nul"), source, target, stop.Token);
        for (int i = 0; i < 200 && Pings().IsSubsetOf(others); i++) await Task.Delay(50);
        Assert.False(Pings().IsSubsetOf(others));
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        for (int i = 0; i < 40 && !Pings().IsSubsetOf(others); i++) await Task.Delay(50);
        Assert.True(Pings().IsSubsetOf(others));
        Assert.Equal("el anterior", File.ReadAllText(target));
        Assert.Equal(before, WorkFolders());
    }
}
