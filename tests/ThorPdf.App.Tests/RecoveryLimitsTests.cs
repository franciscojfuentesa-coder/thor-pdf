using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ThorPdf.App;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Engine.Tests;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// Validación de la 1.3.1: formularios rellenados que sobreviven a una caída y se guardan bien, límites de memoria del registro
/// de recuperación (con aviso) y su liberación al guardar y cerrar.
/// </summary>
[Collection("Preferencias")]
public sealed class RecoveryLimitsTests : IDisposable
{
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-limites-{Guid.NewGuid():N}");
    private readonly long _max = ChangeLog.MaxBytes, _total = ChangeLog.MaxTotalBytes;

    public RecoveryLimitsTests()
    {
        Directory.CreateDirectory(_dir);
        Preferences.FilePath = Path.Combine(_dir, "preferencias.json");
        RecentFiles.FilePath = Path.Combine(_dir, "recientes.json");
        Preferences.Reset();
        RecentFiles.Reset();
        Preferences.Language = AppLanguage.Spanish;
        Preferences.Theme = AppTheme.Light;
    }

    public void Dispose()
    {
        ChangeLog.MaxBytes = _max;
        ChangeLog.MaxTotalBytes = _total;
        WpfThread.Run(() =>
        {
            Preferences.FilePath = _previousPreferences;
            RecentFiles.FilePath = _previousRecent;
            Preferences.Reset();
            RecentFiles.Reset();
            L.Use(null);
            LiveText.Instance.Refresh();
        });
        Directory.Delete(_dir, recursive: true);
    }

    private static ObservableCollection<DocumentViewModel> Documents(MainWindow w) =>
        (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;

    private static void WithWindow(Action<MainWindow> test) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { ShowActivated = false, AskBeforeReopening = _ => MessageBoxResult.Yes };
        try
        {
            w.Show();
            WpfThread.Pump();
            test(w);
        }
        finally
        {
            foreach (var doc in Documents(w).ToList()) WpfThread.Wait(doc.DisposeAsync().AsTask());
            Documents(w).Clear();
            w.Close();
            WpfThread.Pump();
        }
    }, minutes: 10);

    private static DocumentViewModel Open(MainWindow w, string path)
    {
        WpfThread.Wait(w.OpenFileAsync(path));
        var doc = Documents(w).Single(d => d.FilePath == path);
        Assert.True(doc.IsLoaded, doc.Error);
        WpfThread.PumpUntil(() => doc.Pages[0].Image is not null);
        return doc;
    }

    private string Illustrated(string name, int pages)
    {
        string path = Path.Combine(_dir, name);
        if (!File.Exists(path)) EngineMemoryExperiment.WriteIllustrated(path, pages, withText: true);
        return path;
    }

    private static T Result<T>(Task<T> task)
    {
        WpfThread.Wait(task);
        return task.Result;
    }

    private static void Kill(DocumentViewModel doc)
    {
        using var engine = Process.GetProcessById(doc.EngineProcessId!.Value);
        engine.Kill();
        engine.WaitForExit();
    }

    private static void Crash(DocumentViewModel doc)
    {
        Kill(doc);
        WpfThread.Wait(doc.LoadCommentsAsync());
        WpfThread.PumpUntil(() => doc.EngineStopped);
    }

    private static void Save(DocumentViewModel doc, string path)
    {
        File.WriteAllBytes(path, Result(doc.SaveWithChangesAsync()));
        doc.MarkSaved(path);
    }

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(root); i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var nested in All<T>(child)) yield return nested;
        }
    }

    private static byte[] Noise(int kilobytes, int seed)
    {
        // Una imagen que no se comprime: pesa lo que se pide.
        int side = (int)Math.Sqrt(kilobytes * 1024 / 3.0);
        byte[] pixels = new byte[side * side * 3];
        new Random(seed).NextBytes(pixels);
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(side, side, 96, 96, PixelFormats.Rgb24, null, pixels, side * 3);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(bitmap) } };
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    // ---------------------------------------------------------------- Formularios

    /// <summary>Formulario con cada tipo de campo que THOR rellena.</summary>
    private string Form(string name)
    {
        string path = Path.Combine(_dir, name);
        const string da = "/DA (/Helv 12 Tf 0 g)", widget = "/Type /Annot /Subtype /Widget /P 3 0 R /F 4";
        string Mark(string on) => $"/MK << /CA (4) >> /AS /Off /AP << /N << /{on} 13 0 R /Off 14 0 R >> >>";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [6 0 R 7 0 R 8 0 R 9 0 R 10 0 R 11 0 R 12 0 R] /DA (/Helv 0 Tf 0 g) /DR << /Font << /Helv 5 0 R >> >> >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R /Annots [6 0 R 7 0 R 8 0 R 9 0 R 10 0 R 11 0 R 15 0 R 16 0 R] >>",
            "<< /Length 58 >>\nstream\n" + "BT /F1 12 Tf 72 790 Td (Formulario de prueba) Tj ET".PadRight(58) + "\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            $"<< {widget} /FT /Tx /T (nombre) /Rect [72 740 400 760] {da} >>",
            $"<< {widget} /FT /Tx /Ff 4096 /T (notas) /Rect [72 660 400 730] {da} >>",
            $"<< {widget} /FT /Tx /MaxLen 5 /T (codigo) /Rect [72 630 200 650] {da} >>",
            $"<< {widget} /FT /Btn /T (acepta) /V /Off /Rect [72 600 90 618] {Mark("Si")} >>",
            $"<< {widget} /FT /Ch /Ff 131072 /T (ciudad) /Opt [(Santiago) (Valparaiso) (Concepcion)] /V (Santiago) /Rect [72 570 250 590] {da} >>",
            $"<< {widget} /FT /Ch /T (color) /Opt [(Rojo) (Verde) (Azul)] /Rect [72 500 250 560] {da} >>",
            "<< /FT /Btn /Ff 49152 /T (tamano) /V /Off /Kids [15 0 R 16 0 R] >>",
            "<< /Type /XObject /Subtype /Form /BBox [0 0 18 18] /Length 22 >>\nstream\n0 g 4 4 10 10 re f    \nendstream",
            "<< /Type /XObject /Subtype /Form /BBox [0 0 18 18] /Length 0 >>\nstream\n\nendstream",
            $"<< {widget} /Parent 12 0 R /Rect [72 470 90 488] {Mark("Chico")} >>",
            $"<< {widget} /Parent 12 0 R /Rect [110 470 128 488] {Mark("Grande")} >>",
        ];
        var pdf = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (int i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append(System.Globalization.CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        int xref = pdf.Length;
        pdf.Append(System.Globalization.CultureInfo.InvariantCulture, $"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets) pdf.Append(System.Globalization.CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        pdf.Append(System.Globalization.CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(pdf.ToString()));
        return path;
    }

    private static FormFieldEntry Field(DocumentViewModel doc, string name) => doc.FormFields.Single(f => f.Info.Name == name);

    /// <summary>Lo que tiene el documento, leído del motor.</summary>
    private static string Values(DocumentViewModel doc)
    {
        WpfThread.Wait(doc.LoadFormFieldsAsync());
        string Text(string name) => Field(doc, name).Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\n", "¶", StringComparison.Ordinal);
        string Option(string name) => Field(doc, name) is { SelectedIndex: >= 0 } f ? f.Options[f.SelectedIndex] : "-";
        return $"{Text("nombre")}|{Text("notas")}|{Text("codigo")}|{Field(doc, "acepta").Checked}|{Option("ciudad")}|{Option("color")}|{Option("tamano")}";
    }

    private static void Fill(DocumentViewModel doc, string name, FormFieldAction action, string text = "", int option = -1)
    {
        var field = Field(doc, name);
        if (action == FormFieldAction.SetText) field.Text = text;
        else if (action == FormFieldAction.SetChecked) field.Checked = option != 0;
        else field.SelectedIndex = option;
        WpfThread.Wait(doc.SetFormFieldAsync(field, action));
    }

    [Fact]
    public void FilledForm_SurvivesACrash_AndIsSaved() => WithWindow(w =>
    {
        var doc = Open(w, Form("Formulario.pdf"));
        Assert.Equal("|||False|Santiago|-|-", Values(doc));
        Fill(doc, "nombre", FormFieldAction.SetText, "María Núñez");
        Fill(doc, "nombre", FormFieldAction.SetText, "María Núñez Órdenes"); // corregido: vale el último
        Fill(doc, "notas", FormFieldAction.SetText, "Primera línea\r\nSegunda línea");
        Fill(doc, "codigo", FormFieldAction.SetText, "AB12");
        Fill(doc, "acepta", FormFieldAction.SetChecked, option: 1);
        Fill(doc, "ciudad", FormFieldAction.SelectOption, option: 2);
        Fill(doc, "color", FormFieldAction.SelectOption, option: 1);
        Fill(doc, "tamano", FormFieldAction.SelectOption, option: 0);
        Fill(doc, "tamano", FormFieldAction.SelectOption, option: 1); // cambia de opción
        const string filled = "María Núñez Órdenes|Primera línea¶Segunda línea|AB12|True|Concepcion|Verde|Grande";
        Assert.Equal(filled, Values(doc));

        Crash(doc);
        Assert.True(Result(w.ReopenDocumentAsync(doc)));
        Assert.Equal(filled, Values(doc));
        Assert.True(doc.HasUnsavedChanges);

        // Guardado y abierto otra vez: en el archivo está lo mismo.
        string saved = Path.Combine(_dir, "Rellenado.pdf");
        Save(doc, saved);
        Assert.False(doc.HasUnsavedChanges);
        var again = Open(w, saved);
        Assert.Equal(filled, Values(again));
        Assert.False(again.HasUnsavedChanges);

        // Sobre lo ya guardado: quitar la marca y vaciar un campo también se recupera.
        Fill(again, "acepta", FormFieldAction.SetChecked, option: 0);
        Fill(again, "codigo", FormFieldAction.SetText, "");
        Crash(again);
        Assert.True(Result(w.ReopenDocumentAsync(again)));
        Assert.Equal(filled.Replace("AB12|True", "|False", StringComparison.Ordinal), Values(again));
    });

    /// <summary>Un campo con largo máximo se queda con el principio del texto: es un cambio, se recupera y se avisa al cerrar.</summary>
    [Fact]
    public void AFieldThatCutsTheText_StillCountsAsAChange() => WithWindow(w =>
    {
        var doc = Open(w, Form("Formulario.pdf"));
        _ = Values(doc);
        var field = Field(doc, "codigo");
        field.Text = "ABCDEFGH";
        var fill = doc.SetFormFieldAsync(field, FormFieldAction.SetText);
        WpfThread.PumpUntil(() => fill.IsCompleted);
        Assert.IsType<EngineErrorException>(fill.Exception!.InnerException);
        Assert.Equal("ABCDE", field.Text);
        Assert.True(doc.HasUnsavedChanges);
        Crash(doc);
        Assert.True(Result(w.ReopenDocumentAsync(doc)));
        Assert.Equal("||ABCDE|False|Santiago|-|-", Values(doc));
    });

    /// <summary>El valor que se estaba dando cuando el motor cayó, y el escrito en un campo del que no se había salido.</summary>
    [Fact]
    public void ValuesGivenDuringTheCrash_AreNotLost() => WithWindow(w =>
    {
        var doc = Open(w, Form("Formulario.pdf"));
        _ = Values(doc);
        Fill(doc, "ciudad", FormFieldAction.SelectOption, option: 1);
        Kill(doc);
        var name = Field(doc, "nombre");
        name.Text = "Escrito durante la caída";
        var lost = doc.SetFormFieldAsync(name, FormFieldAction.SetText);
        WpfThread.PumpUntil(() => lost.IsCompleted && doc.EngineStopped);
        Assert.IsType<EngineFaultedException>(lost.Exception!.InnerException);
        var accept = Field(doc, "acepta");
        accept.Checked = true;
        var second = doc.SetFormFieldAsync(accept, FormFieldAction.SetChecked);
        WpfThread.PumpUntil(() => second.IsCompleted);
        Field(doc, "notas").Text = "Sin salir del campo";
        Assert.True(Result(w.ReopenDocumentAsync(doc)));
        Assert.Equal("Escrito durante la caída|Sin salir del campo||True|Valparaiso|-|-", Values(doc));
        Assert.True(doc.HasUnsavedChanges);
    });

    // ---------------------------------------------------------------- Límites y aviso

    [Fact]
    public void OverTheLimit_TheDocumentSaysSo_UntilItIsSaved() => WithWindow(w =>
    {
        ChangeLog.MaxBytes = 1 << 20;
        var doc = Open(w, Illustrated("Ejemplo.pdf", 2));
        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[0], 0.5, 0.5, "Nota", 0xFFE600));
        WpfThread.Pump();
        Assert.False(doc.ShowsRecoveryLost);
        Assert.Single(doc.Changes.Steps);
        WpfThread.Wait(doc.AddImageAsync(doc.Pages[0], 0.6f, 0.75f, 0.2f, Noise(1500, 1), false));
        WpfThread.PumpUntil(() => doc.ShowsRecoveryLost);
        var text = All<TextBlock>(w).Single(t => t.Name == "RecoveryLostText");
        Assert.True(text.IsVisible);
        Assert.Contains("Guárdelo ahora", text.Text, StringComparison.Ordinal);
        LookTests.Save(w, "validacion-aviso");
        Assert.Equal(0, doc.Changes.Bytes); // y la memoria ya se devolvió

        // Ocultarlo no lo arregla: sigue sin protección, pero no molesta. Guardar sí.
        All<Button>(w).Single(b => Equals(b.Content, "Ocultar aviso")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WpfThread.Pump();
        Assert.False(text.IsVisible);
        Assert.False(doc.CanRecoverChanges);
        Save(doc, Path.Combine(_dir, "Guardado.pdf"));
        Assert.True(doc.CanRecoverChanges);
        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[0], 0.4, 0.4, "Otra", 0xFFE600));
        Assert.Single(doc.Changes.Steps);
        WpfThread.Wait(doc.AddImageAsync(doc.Pages[0], 0.1f, 0.75f, 0.2f, Noise(1500, 2), false));
        WpfThread.PumpUntil(() => text.IsVisible); // un guardado después, vuelve a avisar

        // Si el motor cae así, se dice que se perdieron y el archivo guardado se abre bien.
        Crash(doc);
        Assert.False(text.IsVisible);
        Assert.Contains("se perdieron", doc.Error, StringComparison.Ordinal);
        Assert.True(Result(w.ReopenDocumentAsync(doc)));
        Assert.False(doc.HasUnsavedChanges);
    });

    /// <summary>Entre todos los documentos también hay un límite: cede el que más ocupa, no el último que se tocó.</summary>
    [Fact]
    public void OverTheCommonLimit_TheLargestGivesUp() => WithWindow(w =>
    {
        ChangeLog.MaxTotalBytes = 5 << 20;
        var large = Open(w, Illustrated("Grande.pdf", 1));
        var small = Open(w, Illustrated("Chico.pdf", 1));
        WpfThread.Wait(large.AddImageAsync(large.Pages[0], 0.1f, 0.75f, 0.2f, Noise(3000, 1), false));
        WpfThread.Wait(small.AddImageAsync(small.Pages[0], 0.1f, 0.75f, 0.2f, Noise(1000, 2), false));
        Assert.True(large.CanRecoverChanges && small.CanRecoverChanges);
        WpfThread.Wait(small.AddImageAsync(small.Pages[0], 0.5f, 0.75f, 0.2f, Noise(1500, 3), false));
        WpfThread.PumpUntil(() => large.ShowsRecoveryLost);
        Assert.True(small.CanRecoverChanges);
        Assert.Equal(2, small.Changes.Steps.Length);
        Assert.Equal(small.Changes.Bytes, ChangeLog.TotalBytes);
    });

    /// <summary>La fuente que acompaña a cada edición es la misma copia: cien ediciones no son cien megas.</summary>
    [Fact]
    public void SharedData_IsCountedOnce()
    {
        var log = new ChangeLog();
        byte[] font = new byte[1 << 20];
        for (int i = 0; i < 100; i++) log.Add(new ChangeStep(MessageType.ReplaceTextBlock, () => default, 300, font));
        Assert.False(log.IsIncomplete);
        Assert.InRange(log.Bytes, font.Length, font.Length + 100 * 300);
        log.KeepFirst(10);
        Assert.Equal(font.Length + 10 * 300, log.Bytes);
        log.Clear();
        Assert.Equal(0, log.Bytes);
    }

    // ---------------------------------------------------------------- OCR de documentos grandes

    /// <summary>
    /// El OCR de un documento más grande que el límite conserva la protección: solo se guarda en memoria lo que agregó, y el resto
    /// se vuelve a leer del archivo.
    /// </summary>
    [Fact]
    public void OcrOfALargeDocument_StaysProtected() => WithWindow(w =>
    {
        string path = Path.Combine(_dir, "Escaneo.pdf");
        EngineMemoryExperiment.WriteIllustrated(path, 100, scan: Result(Task.Run(async () =>
        {
            await using var engine = await RenderClient.StartAsync(probeDirectory: null, CancellationToken.None);
            await engine.OpenAsync(ScanPdf.Document(null, ScanPdf.Text([.. ScanPdf.Lines, .. ScanPdf.Lines])), null, CancellationToken.None);
            return ScanPdf.Scan(await engine.RenderAsync(new RenderPageRequest(0, 1600, 2260, 0), CancellationToken.None));
        })));
        long size = new FileInfo(path).Length;
        Assert.True(size > ChangeLog.MaxBytes, $"El documento de prueba pesa {size}.");
        var doc = Open(w, path);
        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[0], 0.5, 0.5, "Antes del OCR", 0xFFE600));
        byte[] current = Result(doc.SaveWithChangesAsync());
        byte[] recognized = Result(Task.Run(async () =>
        {
            await using var engine = await RenderClient.StartAsync(probeDirectory: null, CancellationToken.None);
            await engine.OpenAsync(current, null, CancellationToken.None);
            var result = await engine.OcrPageAsync(new OcrPageRequest(1, "spa+eng", true), CancellationToken.None);
            Assert.True(result.Words > 20);
            return await engine.SaveWithChangesAsync(CancellationToken.None);
        }));
        WpfThread.Wait(doc.ReplaceContentAsync(recognized));
        WpfThread.Pump();
        Assert.False(doc.ShowsRecoveryLost);
        Assert.NotNull(doc.Changes.Delta);
        Assert.True(recognized.Length < size * 1.3, $"El resultado del OCR pesa {recognized.Length >> 20} MB.");
        Assert.InRange(doc.Changes.Bytes, 1, 4 << 20);
        Report($"OCR de un PDF de {size >> 20} MB: el resultado pesa {recognized.Length >> 20} MB y en memoria se conservan {doc.Changes.Bytes / 1024.0:0} KB");

        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[2], 0.5, 0.5, "Después del OCR", 0xFFE600));
        string text = Result(doc.Client!.ExtractTextAsync(1, CancellationToken.None));
        var clock = Stopwatch.StartNew();
        Crash(doc);
        Assert.True(Result(w.ReopenDocumentAsync(doc)));
        Report($"Reabrirlo con sus cambios: {clock.ElapsedMilliseconds} ms");
        Assert.Equal(text, Result(doc.Client!.ExtractTextAsync(1, CancellationToken.None)));
        Assert.Equal(2, Result(doc.Client!.ListAnnotationsAsync(CancellationToken.None)).Items.Length);
        Save(doc, Path.Combine(_dir, "Escaneo con texto.pdf"));
        Assert.Equal(0, doc.Changes.Bytes);
    });

    /// <summary>La diferencia con el archivo arma exactamente el mismo documento, o no se arma ninguno.</summary>
    [Fact]
    public async Task Delta_RestoresExactlyTheSameBytes()
    {
        string path = Path.Combine(_dir, "base.bin");
        byte[] data = new byte[900_000];
        var random = new Random(3);
        random.NextBytes(data);
        Array.Clear(data, 200_000, 60_000); // un tramo repetido
        await File.WriteAllBytesAsync(path, data);
        using (var file = File.OpenRead(path))
        {
            byte[] extra = new byte[7_000];
            random.NextBytes(extra);
            byte[] changed = [.. data];
            changed[500_000] ^= 1;
            foreach (byte[] document in new byte[][]
            {
                [.. data, .. extra], [.. extra, .. data], data[..^1], changed, data,
                [.. data[600_000..], .. extra, .. data[..300_000], .. extra], // en otro orden, como al reescribir un PDF
            })
            {
                var delta = FileDelta.Create(document, file.SafeFileHandle);
                Assert.NotNull(delta);
                Assert.True(delta.Bytes < 40_000, $"Ocupa {delta.Bytes}.");
                Assert.Equal(document, await delta.RestoreAsync(file.SafeFileHandle, CancellationToken.None));
            }
            byte[] other = new byte[900_000];
            random.NextBytes(other);
            Assert.Null(FileDelta.Create(other, file.SafeFileHandle)); // no se parecen: se conserva entero
        }
        // Si el archivo cambió, se dice en vez de abrir otra cosa.
        FileDelta kept;
        using (var file = File.OpenRead(path)) kept = FileDelta.Create([.. data, 1], file.SafeFileHandle)!;
        data[10] ^= 1;
        await File.WriteAllBytesAsync(path, data);
        using var now = File.OpenRead(path);
        await Assert.ThrowsAsync<InvalidDataException>(() => kept.RestoreAsync(now.SafeFileHandle, CancellationToken.None));
    }

    // ---------------------------------------------------------------- Memoria

    private static readonly List<string> Lines = [];

    private static void Report(string line)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is not { Length: > 0 } workspace) return;
        string dir = Path.Combine(workspace, "artifacts", "mediciones");
        Directory.CreateDirectory(dir);
        lock (Lines)
        {
            Lines.Add("RECUPERACION " + line);
            File.WriteAllLines(Path.Combine(dir, "recuperacion.txt"), Lines);
        }
    }

    private static double Settled()
    {
        for (int i = 0; i < 3; i++)
        {
            WpfThread.Pump();
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
        using var self = Process.GetCurrentProcess();
        return self.PrivateMemorySize64 / 1048576.0;
    }

    /// <summary>
    /// Ocho pestañas con 40 MB de imágenes agregadas cada una, sin guardar: cuánto ocupan de verdad, que el límite común se cumpla
    /// y que la memoria vuelva al guardar unas y cerrar otras.
    /// </summary>
    [Fact]
    public void ManyTabsWithUnsavedChanges_StayWithinTheBudget_AndGiveTheMemoryBack() => WithWindow(w =>
    {
        var docs = Enumerable.Range(1, 8).Select(i => Open(w, Illustrated($"Pestaña {i}.pdf", 2))).ToList();
        double start = Settled();
        Report($"8 pestañas sin cambios: ventana {start:0} MB");
        for (int i = 0; i < docs.Count; i++)
        {
            // En un equipo lento, una pestaña que nadie mira pudo quedar en reposo mientras se llenaban las otras: elegirla la despierta, como en la ventana.
            ((TabControl)w.FindName("Tabs")).SelectedItem = docs[i];
            var awake = docs[i].WakeAsync();
            WpfThread.Wait(awake);
            Assert.True(awake.Result, docs[i].Error);
            for (int k = 0; k < 8; k++) WpfThread.Wait(docs[i].AddImageAsync(docs[i].Pages[k % 2], 0.1f, 0.75f, 0.2f, Noise(5 * 1024, i * 10 + k), false));
            double now = Settled();
            Report($"{i + 1} con 40 MB de cambios: ventana {now:0} MB (+{now - start:0}); registro {ChangeLog.TotalBytes / 1048576.0:0} MB; con protección {docs.Count(d => d.CanRecoverChanges)} de 8");
            Assert.True(ChangeLog.TotalBytes <= ChangeLog.MaxTotalBytes);
            Assert.True(now - start < 256 + 70, $"La ventana creció {now - start:0} MB.");
        }
        Assert.All(docs, d => Assert.True(d.HasUnsavedChanges));
        Assert.Equal(6, docs.Count(d => d.CanRecoverChanges)); // 8 × 40 MB no caben en 256: dos cedieron y lo avisan
        WpfThread.Pump();
        Assert.Equal(2, docs.Count(d => d.ShowsRecoveryLost));

        for (int i = 0; i < 3; i++)
        {
            Save(docs[i], Path.Combine(_dir, $"Guardado {i}.pdf"));
            Assert.Equal(0, docs[i].Changes.Bytes);
        }
        double saved = Settled();
        Report($"3 guardadas: ventana {saved:0} MB; registro {ChangeLog.TotalBytes / 1048576.0:0} MB");
        w.AskBeforeClosing = _ => MessageBoxResult.No;
        WpfThread.Wait(w.CloseSeveralAsync(keep: docs[0]));
        double closed = Settled();
        Report($"las demás cerradas sin guardar: ventana {closed:0} MB; registro {ChangeLog.TotalBytes / 1048576.0:0} MB");
        Assert.Equal(0, ChangeLog.TotalBytes);
        Assert.True(closed < start + 40, $"Quedaron {closed - start:0} MB sin devolver.");
    });
}
