using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using ThorPdf.Engine.Tests;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// Lo que THOR dice de un documento: qué se perdería al crear otro, el informe de limpieza, los tiempos de apertura sin contar lo que nadie
/// esperó, y la exportación a Word, Excel y PowerPoint sin Office.
/// </summary>
[Collection("Preferencias")]
public sealed class DocumentNoticesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-avisos-doc-{Guid.NewGuid():N}");
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;

    public DocumentNoticesTests()
    {
        Directory.CreateDirectory(_dir);
        Preferences.FilePath = Path.Combine(_dir, "preferencias.json");
        RecentFiles.FilePath = Path.Combine(_dir, "recientes.json");
        Preferences.Reset();
        RecentFiles.Reset();
        Preferences.Language = AppLanguage.Spanish; // no el del Windows donde se prueba
    }

    public void Dispose()
    {
        WpfThread.Run(() =>
        {
            Preferences.FilePath = _previousPreferences;
            RecentFiles.FilePath = _previousRecent;
            Preferences.Reset();
            RecentFiles.Reset();
            ThorTheme.Refresh(Application.Current);
            L.Use(null);
            LiveText.Instance.Refresh();
        });
        Directory.Delete(_dir, recursive: true);
    }

    private void WithWindow(Action<MainWindow, ObservableCollection<DocumentViewModel>> test) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { ShowActivated = false };
        var documents = (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        try
        {
            w.Show();
            WpfThread.Pump();
            test(w, documents);
        }
        finally
        {
            foreach (var doc in documents.ToList()) WpfThread.Wait(doc.DisposeAsync().AsTask());
            documents.Clear();
            w.Close();
            WpfThread.Pump();
        }
    }, minutes: 4);

    private static readonly List<string> Lines = [];

    /// <summary>Deja una medición en el registro de la compilación.</summary>
    internal static void Report(string line)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is not { Length: > 0 } workspace) return;
        string dir = Directory.CreateDirectory(Path.Combine(workspace, "artifacts", "mediciones")).FullName;
        lock (Lines)
        {
            Lines.Add("DOCUMENTO " + line);
            File.WriteAllLines(Path.Combine(dir, "documentos.txt"), Lines);
        }
    }

    private DocumentViewModel Open(MainWindow w, ObservableCollection<DocumentViewModel> documents, string name, byte[] pdf)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, pdf);
        WpfThread.Wait(w.OpenFileAsync(path));
        var doc = documents.Single(d => d.FilePath == path);
        Assert.True(doc.IsLoaded, doc.Error);
        return doc;
    }

    /// <summary>Dos páginas: la 1 enlaza a la 2, y la 2 tiene una capa oculta. Lleva un adjunto.</summary>
    private static byte[] Rich() => MiniPdf.Build(
    [
        MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R /AF [7 0 R] /StructTreeRoot 10 0 R /OCProperties << /OCGs [9 0 R] /D << /OFF [9 0 R] >> >> >>"),
        MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>"),
        MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 5 0 R /Annots [6 0 R] >>"),
        MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Properties << /oc 9 0 R >> >> /Contents 5 0 R >>"),
        MiniPdf.Stream("", "q Q"),
        MiniPdf.Obj("<< /Type /Annot /Subtype /Link /Rect [0 0 50 50] /A << /S /GoTo /D [4 0 R /Fit] >> >>"),
        MiniPdf.Obj("<< /Type /Filespec /F (ejemplo.txt) /AFRelationship /Data /EF << /F 8 0 R >> >>"),
        MiniPdf.Stream("/Type /EmbeddedFile", "ficticio"),
        MiniPdf.Obj("<< /Type /OCG /Name (Oculta) >>"),
        MiniPdf.Obj("<< /Type /StructTreeRoot >>"),
    ]);

    [Fact]
    public void ANewDocument_WarnsOnlyOfWhatThosePagesLose() => WithWindow((w, documents) =>
    {
        var asked = new List<string>();
        bool answer = false;
        w.AskPlainResult = text => { asked.Add(text); return answer; };
        bool Accept(DocumentViewModel doc, params int[] pages)
        {
            asked.Clear();
            var task = w.AcceptPlainResultAsync(doc, w, [.. pages.Select(p => new PagePick(0, p, 0))]);
            WpfThread.Wait(task);
            return task.Result;
        }

        var rich = Open(w, documents, "Con adjunto y capas.pdf", Rich());
        int files = Directory.GetFiles(_dir).Length;
        Assert.False(Accept(rich, 0, 1));
        string text = Assert.Single(asked);
        foreach (string expected in new[] { "capas ocultas", "adjuntos (1)", "enlaces internos (1)", "lectores de pantalla", "El original no cambia" }) Assert.Contains(expected, text, StringComparison.Ordinal);
        foreach (string absent in new[] { "contraseña", "firma", "formulario", "marcadores" }) Assert.DoesNotContain(absent, text, StringComparison.Ordinal);
        // Preguntar y responder que no: ni un archivo nuevo ni un cambio pendiente.
        Assert.Equal(files, Directory.GetFiles(_dir).Length);
        Assert.False(rich.HasUnsavedChanges);
        Assert.False(Accept(rich, 0));
        Assert.DoesNotContain("capas", asked.Single(), StringComparison.Ordinal);
        answer = true;
        Assert.True(Accept(rich, 0, 1));

        // Sin nada que perder no hay pregunta.
        var plain = Open(w, documents, "Corriente.pdf", TestDocument.Build(3));
        Assert.True(Accept(plain, 0, 1, 2));
        Assert.Empty(asked);

        Localization.Install();
        Preferences.Language = AppLanguage.English;
        Localization.Install();
        Accept(rich, 0, 1);
        Assert.DoesNotMatch("[áéíóúñ¿]", asked.Single());
        Assert.Contains("Hidden layers", asked.Single(), StringComparison.Ordinal);
    });

    /// <summary>En lote se pregunta una sola vez aunque los archivos tengan distinta cantidad de adjuntos o enlaces.</summary>
    [Fact]
    public void Batch_WarnsOfAttachmentsAndLayers() => WithWindow((_, _) =>
    {
        string rich = Path.Combine(_dir, "Rico.pdf"), outDir = Directory.CreateDirectory(Path.Combine(_dir, "salida")).FullName;
        File.WriteAllBytes(rich, Rich());
        File.WriteAllBytes(Path.Combine(_dir, "Simple.pdf"), TestDocument.Build(2));
        var batch = new BatchWindow([rich, Path.Combine(_dir, "Simple.pdf")]);
        T Get<T>(string field) => (T)typeof(BatchWindow).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(batch)!;
        void Run() => WpfThread.Wait((Task)typeof(BatchWindow).GetMethod("RunAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(batch, null)!);
        Get<TextBox>("_output").Text = outDir;
        var operation = Get<ComboBox>("_operation");
        var asked = new List<string>();
        bool answer = false;
        batch.AskLosses = text => { asked.Add(text); return answer; };
        for (int i = 0; ; i++)
        {
            operation.SelectedIndex = i;
            if (typeof(BatchWindow).GetProperty("SelectedOperation", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(batch)!.ToString() == "Merge") break;
        }
        Run();
        Assert.Empty(Directory.GetFiles(outDir));
        Assert.Contains("capas ocultas", asked.Single(), StringComparison.Ordinal);
        Assert.Contains("adjuntos", asked.Single(), StringComparison.Ordinal);
        answer = true;
        Run();
        Assert.Single(Directory.GetFiles(outDir));
        batch.Close();
    });

    /// <summary>El informe ordena las notas por partes, y lo que hay que mirar va primero.</summary>
    [Fact]
    public void TheReport_GroupsWhatWasDone() => WithWindow((w, documents) =>
    {
        var doc = Open(w, documents, "Con datos ocultos.pdf", MiniPdf.SecretDocument());
        var task = doc.Client!.SanitizeAsync(new SanitizeRequest(RemoveComments: true, KeepOutline: true), CancellationToken.None);
        WpfThread.Wait(task);
        var clean = task.Result;
        Assert.Equal(clean.Notes.Length, clean.Sections.Length);
        Assert.Equal(Verification.Complete, clean.Verification);
        // Fallida de verdad: el motor no sabe quitar el video de una página y lo encuentra al revisar la copia.
        var video = Open(w, documents, "Con video.pdf", MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R /Metadata 7 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Annots [4 0 R] >>"),
            MiniPdf.Obj("<< /Type /Annot /Subtype /RichMedia /Rect [0 0 90 90] /RichMediaContent << /Assets << /Names [(v.mp4) 5 0 R] >> >> >>"),
            MiniPdf.Obj("<< /Type /Filespec /F (v.mp4) /EF << /F 6 0 R >> >>"),
            MiniPdf.Stream("/Type /EmbeddedFile", "ficticio"),
            MiniPdf.Stream("/Type /Metadata /Subtype /XML", "<x/>"),
        ]));
        var second = video.Client!.SanitizeAsync(new SanitizeRequest(RemoveComments: false, KeepOutline: true), CancellationToken.None);
        WpfThread.Wait(second);
        var failed = second.Result;
        Assert.Equal(Verification.Failed, failed.Verification);
        // Parcial: las notas que da el motor cuando el archivo tiene más objetos que el tope (VerificationTests lo comprueba en el motor).
        // Se agrega a propósito una nota favorable, que la ventana no debe mostrar.
        var partial = new ProcessedDocument(clean.Pdf,
        [
            "Los metadatos XMP que se encontraron.",
            "La copia puede conservar metadatos, adjuntos o scripts, porque no se pudo revisar entera. Revísela con otra herramienta antes de compartirla.",
            clean.Notes[Array.IndexOf(clean.Sections, NoteSection.Checked)],
            "El archivo tiene demasiados objetos: no se revisaron todos.",
            "No se revisa el contenido visible de las páginas (texto e imágenes). Para quitar datos que se ven, use Ocultar información.",
        ])
        { Sections = [NoteSection.Removed, NoteSection.Attention, NoteSection.Checked, NoteSection.NotReviewed, NoteSection.NotReviewed], Verification = Verification.Partial };
        foreach (var (language, theme) in new[] { (AppLanguage.Spanish, AppTheme.Light), (AppLanguage.English, AppTheme.Dark) })
        {
            Preferences.Language = language;
            Preferences.Theme = theme;
            Localization.Install();
            ThorTheme.Refresh(Application.Current);
            bool spanish = language == AppLanguage.Spanish;
            foreach (var verification in new[] { Verification.Complete, Verification.Partial, Verification.Failed })
            {
                bool alert = verification != Verification.Complete;
                var shown = verification switch { Verification.Complete => clean, Verification.Failed => failed, _ => partial };
                var window = new ReportWindow(alert ? L.T("Revise la copia") : L.T("Limpieza terminada"), @"C:\Ejemplos\Contrato - limpio.pdf", shown) { Owner = w, ShowActivated = false };
                window.Show();
                WpfThread.Pump();
                string[] texts = [.. All<TextBlock>(window).Select(t => t.Text)];
                string[] headings = [.. Enum.GetValues<NoteSection>().Select(ReportWindow.HeadingOf).Where(texts.Contains)];
                Assert.Equal(alert, headings.Contains(ReportWindow.HeadingOf(NoteSection.Attention)));
                Assert.Contains(ReportWindow.StatusOf(verification), texts);
                Assert.Equal(!alert, headings.Contains(ReportWindow.HeadingOf(NoteSection.Checked)));
                Assert.Equal(!alert, texts.Any(t => t.Contains(spanish ? "no se encontró" : "were found", StringComparison.Ordinal)));
                foreach (var section in new[] { NoteSection.Removed, NoteSection.NotReviewed }) Assert.Contains(ReportWindow.HeadingOf(section), headings);
                Assert.Equal(headings.Select(h => Array.IndexOf(texts, h)).Order(), headings.Select(h => Array.IndexOf(texts, h)));
                if (!spanish) Assert.DoesNotContain(texts, t => Regex.IsMatch(t, "[áéíóúñ¿«]"));
                SaveProblemDialogTests.Picture(window, $"informe-limpieza-{(verification == Verification.Complete ? "completa" : verification == Verification.Partial ? "parcial" : "fallida")}-{(spanish ? "es-claro" : "en-oscuro")}");
                window.Close();
            }
        }
    });

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var deeper in All<T>(child)) yield return deeper;
        }
    }

    /// <summary>Una pestaña que se abrió detrás de otra no suma a su primera página el rato en que nadie la miró.</summary>
    [Fact]
    public void FirstPage_CountsOnlyWhileTheTabIsWatched() => WithWindow((w, documents) =>
    {
        string[] paths = [Path.Combine(_dir, "Atrás.pdf"), Path.Combine(_dir, "Delante.pdf")];
        foreach (string path in paths) File.WriteAllBytes(path, TestDocument.Build(4));
        WpfThread.Wait(Task.WhenAll(paths.Select(w.OpenFileAsync)));
        var (behind, front) = (documents[0], documents[1]);
        WpfThread.PumpUntil(() => front.FirstPageMilliseconds >= 0);
        Assert.Equal(-1, behind.FirstPageMilliseconds);
        Assert.Contains("primera página: todavía no se ha mirado", PerformanceWindow.OpeningParts(behind));
        Assert.DoesNotContain(PerformanceWindow.OpeningParts(front), p => p.Contains("sin mirarse", StringComparison.Ordinal));

        const int Away = 2500;
        Thread.Sleep(Away);
        ((TabControl)w.FindName("Tabs")).SelectedItem = behind;
        WpfThread.PumpUntil(() => behind.FirstPageMilliseconds >= 0);
        Assert.True(behind.UnwatchedMilliseconds >= Away, $"{behind.UnwatchedMilliseconds} ms");
        Assert.True(behind.FirstPageMilliseconds < Away, $"{behind.FirstPageMilliseconds} ms");
        Assert.Contains(PerformanceWindow.OpeningParts(behind), p => Regex.IsMatch(p, @"^antes estuvo \d+[,.]\d s abierto sin mirarse"));
        Report($"Pestaña de fondo: {string.Join(" · ", PerformanceWindow.OpeningParts(behind))}");
        // Volver a mirarla no cambia lo medido.
        var measured = (behind.FirstPageMilliseconds, behind.UnwatchedMilliseconds);
        ((TabControl)w.FindName("Tabs")).SelectedItem = front;
        WpfThread.Pump();
        ((TabControl)w.FindName("Tabs")).SelectedItem = behind;
        WpfThread.Pump();
        Assert.Equal(measured, (behind.FirstPageMilliseconds, behind.UnwatchedMilliseconds));
    });

    /// <summary>Escribir la contraseña no es demora de THOR: antes esos segundos aparecían como «análisis».</summary>
    [Fact]
    public void TypingThePassword_IsNotOpeningTime() => WithWindow((w, documents) =>
    {
        const string password = "Clave de prueba";
        const int Typing = 2500;
        var plain = Open(w, documents, "Abierto.pdf", TestDocument.Build(4));
        var locked = plain.Client!.ProtectAsync(new ProtectRequest(password, "", true, true, true, true, true, true), CancellationToken.None);
        WpfThread.Wait(locked);
        var since = new System.Diagnostics.Stopwatch();
        var typist = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Normal, (_, _) =>
        {
            if (Application.Current.Windows.OfType<PasswordDialog>().FirstOrDefault(d => d.IsLoaded) is not { } dialog) return;
            since.Start();
            if (since.ElapsedMilliseconds < Typing) return;
            ((PasswordBox)typeof(PasswordDialog).GetField("_box", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(dialog)!).Password = password;
            dialog.DialogResult = true;
        }, Dispatcher.CurrentDispatcher);
        try
        {
            var doc = Open(w, documents, "Protegido.pdf", locked.Result);
            Assert.True(doc.PasswordMilliseconds >= Typing, $"{doc.PasswordMilliseconds} ms");
            Assert.True(doc.EngineReply.Parse < Typing && doc.OpenDetail.Parse < Typing, $"{doc.OpenDetail}");
            Assert.Contains(PerformanceWindow.OpeningParts(doc), p => p.StartsWith("escribir la contraseña tomó", StringComparison.Ordinal));
            Report($"Con contraseña: {string.Join(" · ", PerformanceWindow.OpeningParts(doc))}");
        }
        finally
        {
            typist.Stop();
        }
    });

    /// <summary>Las partes de la apertura suman el total: nada queda sin explicar, y lo lento dice cuánto calculó el motor.</summary>
    [Fact]
    public void OpeningParts_AddUp() => WpfThread.Run(() =>
    {
        L.Use(null);
        var doc = new DocumentViewModel(@"C:\Ejemplos\Lento.pdf", 1000)
        {
            OpenDetail = (120, 90, 3300), OpenDiskMilliseconds = 20, EngineReply = (70, 3000), OpenMilliseconds = 3510, ParseCpuMilliseconds = 180,
        };
        string[] parts = [.. PerformanceWindow.OpeningParts(doc)];
        Assert.Equal("apertura 3510 ms (archivo 20, espera de la ventana 420, motor 70, análisis 3000)", parts[0]); // 20 + 420 + 70 + 3000
        Assert.Contains("el motor usó el procesador 180 ms", parts[1], StringComparison.Ordinal);
        doc.ParseCpuMilliseconds = -1;
        Assert.Single(PerformanceWindow.OpeningParts(doc));
    });

    /// <summary>Una portada que es solo una imagen llega a Word como imagen; una página en blanco no lleva nada.</summary>
    [Fact]
    public void PagesWithoutText_GoToWord_AsPictures() => WithWindow((w, documents) =>
    {
        string path = Path.Combine(_dir, "Portada.pdf");
        string[] pages = ["0.1 0.3 0.8 rg 80 200 400 400 re f", "BT /F1 1 Tf 30 0 0 30 60 700 Tm (Objetivos) Tj ET", ""];
        var pdf = new System.Text.StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        void Obj(string s) { offsets.Add(pdf.Length); pdf.Append($"{offsets.Count} 0 obj\n{s}\nendobj\n"); }
        Obj("<< /Type /Catalog /Pages 2 0 R >>");
        Obj("<< /Type /Pages /Count 3 /Kids [4 0 R 6 0 R 8 0 R] >>");
        Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        foreach (string content in pages)
        {
            Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {offsets.Count + 2} 0 R >>");
            Obj($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
        int xref = pdf.Length;
        pdf.Append($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (int o in offsets) pdf.Append($"{o:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        File.WriteAllText(path, pdf.ToString(), System.Text.Encoding.Latin1);

        WpfThread.Wait(w.OpenFileAsync(path));
        var doc = documents.Single();
        string? note = null, target = Path.Combine(_dir, "Portada.docx");
        w.Converted = n => note = n;
        var task = w.ConvertBuiltInAsync(doc, doc.Client!, BuiltInFormat.Word, target);
        WpfThread.Wait(task);
        Assert.True(task.Result);
        using var zip = ZipFile.OpenRead(target);
        Assert.StartsWith("word/media/image1.", Assert.Single(zip.Entries, e => e.FullName.StartsWith("word/media/", StringComparison.Ordinal)).FullName, StringComparison.Ordinal);
        using var xml = zip.GetEntry("word/document.xml")!.Open();
        Assert.Contains(XDocument.Load(xml).Descendants(), e => e.Name.LocalName == "t" && e.Value == "Objetivos");
        Assert.Contains("1 página(s) sin texto quedaron como imagen", note!, StringComparison.Ordinal);
    });

    /// <summary>El aviso de que no hay Word: cancela con Esc, recuerda «No volver a mostrar» solo si se continúa, y vuelve desde Preferencias.</summary>
    [Fact]
    public void WithoutWord_TheNotice_CanBeSilenced_AndRestored() => WithWindow((w, _) =>
    {
        string previous = Preferences.FilePath;
        Preferences.FilePath = Path.Combine(_dir, "preferencias.json");
        Preferences.Reset();
        try
        {
            bool Ask(bool accept, bool never, string? look = null)
            {
                w.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
                {
                    var dialog = w.OwnedWindows.OfType<NoWordDialog>().Single();
                    if (look is not null) LookTests.Save(dialog, look);
                    var buttons = All<System.Windows.Controls.Button>(dialog).ToList();
                    Assert.Same(buttons[0], System.Windows.Input.FocusManager.GetFocusedElement(dialog));
                    Assert.True(buttons[0].IsDefault && buttons[1].IsCancel);
                    All<System.Windows.Controls.CheckBox>(dialog).Single().IsChecked = never;
                    buttons[accept ? 0 : 1].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                });
                return NoWordDialog.Ask(w, tooOld: false);
            }
            Assert.False(Ask(accept: false, never: true, "sin-word-es"));
            Assert.True(Preferences.NoWordNotice); // canceló: se le vuelve a preguntar
            Assert.True(Ask(accept: true, never: false));
            Assert.True(Preferences.NoWordNotice);
            Assert.True(Ask(accept: true, never: true));
            Assert.False(Preferences.NoWordNotice);
            Assert.True(NoWordDialog.Ask(w, tooOld: false)); // ya no abre nada
            Preferences.Reset();
            Assert.False(Preferences.NoWordNotice); // y sigue así al volver a abrir el programa

            var preferences = new PreferencesWindow { ShowActivated = false };
            preferences.Show();
            WpfThread.Pump();
            All<System.Windows.Controls.CheckBox>(preferences)
                .Single(c => System.Windows.Automation.AutomationProperties.GetAutomationId(c) == "aviso-sin-word").IsChecked = true;
            preferences.Close();
            Assert.True(Preferences.NoWordNotice);
        }
        finally
        {
            Preferences.FilePath = previous;
            Preferences.Reset();
        }
    });

    [Theory]
    [InlineData("Word.Application.16", true)]
    [InlineData("Word.Application.15", true)]
    [InlineData("Word.Application.14", false)]
    [InlineData("Word.Application.11", false)]
    [InlineData("Word.Application", true)] // no se sabe cuál es: se intenta
    [InlineData(null, true)]
    public void OnlyWord2013OrLater_OpensPdf(string? version, bool opens) => Assert.Equal(opens, OfficeConverter.OpensPdf(version));

    /// <summary>
    /// Exportación con el motor aislado y sin Office: se leen los archivos con las bibliotecas de .NET, no con THOR. La validación contra
    /// los esquemas de Microsoft y con LibreOffice está en docs/pruebas.
    /// </summary>
    [Fact]
    public void Exports_ToOffice_WithoutOffice() => WithWindow((w, documents) =>
    {
        Report($"Office en este Windows: Word {OfficeConverter.IsInstalled(OfficeApp.Word)}, Excel {OfficeConverter.IsInstalled(OfficeApp.Excel)}, " +
                          $"PowerPoint {OfficeConverter.IsInstalled(OfficeApp.PowerPoint)}, LibreOffice {OfficeConverter.FindLibreOffice() is not null}");
        string path = Path.Combine(_dir, "Informe de ejemplo.pdf");
        EngineMemoryExperiment.WriteIllustrated(path, 3, withText: true);
        WpfThread.Wait(w.OpenFileAsync(path));
        var doc = documents.Single();
        byte[] original = File.ReadAllBytes(path);
        var notes = new List<string>();
        w.Converted = notes.Add;
        foreach (var (format, name, main, parts) in new[]
        {
            (BuiltInFormat.Word, "Salida.docx", "word/document.xml", 1), (BuiltInFormat.Excel, "Salida.xlsx", "xl/worksheets/sheet", 3), (BuiltInFormat.PowerPoint, "Salida.pptx", "ppt/slides/slide", 3),
        })
        {
            string target = Path.Combine(_dir, name);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var task = w.ConvertBuiltInAsync(doc, doc.Client!, format, target);
            WpfThread.Wait(task);
            Assert.True(task.Result);
            Report($"{name}: {clock.ElapsedMilliseconds} ms, {new FileInfo(target).Length / 1024} KB, 3 páginas");
            using var zip = ZipFile.OpenRead(target);
            Assert.Equal(parts, zip.Entries.Count(e => e.FullName.StartsWith(main, StringComparison.Ordinal)));
            foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".xml", StringComparison.Ordinal) || e.FullName.EndsWith(".rels", StringComparison.Ordinal)))
            {
                using var xml = entry.Open();
                Assert.NotNull(XDocument.Load(xml).Root);
            }
            // Ni macros ni datos de quien lo hizo.
            Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("vba", StringComparison.OrdinalIgnoreCase) || e.FullName.StartsWith("docProps", StringComparison.Ordinal));
        }
        Assert.Equal(3, notes.Count);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.False(doc.HasUnsavedChanges);
    });
}
