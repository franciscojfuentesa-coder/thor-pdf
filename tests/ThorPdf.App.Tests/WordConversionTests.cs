using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Conversion;
using ThorPdf.Engine.Tests;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>Convertir a Word con THOR PDF desde la ventana: la modalidad, el avance con su botón de cancelar, el informe y con qué se convierte.</summary>
[Collection("Preferencias")]
public sealed class WordConversionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-word-{Guid.NewGuid():N}");
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;

    public WordConversionTests()
    {
        Directory.CreateDirectory(_dir);
        Preferences.FilePath = Path.Combine(_dir, "preferencias.json");
        RecentFiles.FilePath = Path.Combine(_dir, "recientes.json");
        Preferences.Reset();
        RecentFiles.Reset();
        Preferences.Language = AppLanguage.Spanish;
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

    private void With(byte[] pdf, Action<MainWindow, DocumentViewModel> test) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        string path = Path.Combine(_dir, "Ficticio.pdf");
        File.WriteAllBytes(path, pdf);
        var w = new MainWindow { ShowActivated = false };
        var documents = (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        try
        {
            w.Show();
            WpfThread.Wait(w.OpenFileAsync(path));
            test(w, documents.Single());
            Assert.Equal(pdf, File.ReadAllBytes(path)); // el original no se toca nunca
            Assert.False(documents.Single().HasUnsavedChanges);
        }
        finally
        {
            foreach (var doc in documents.ToList()) WpfThread.Wait(doc.DisposeAsync().AsTask());
            documents.Clear();
            w.Close();
            WpfThread.Pump();
        }
    }, minutes: 4);

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var deeper in All<T>(child)) yield return deeper;
        }
    }

    private static void Click(Window dialog, string text) => All<Button>(dialog).Single(b => Equals(b.Content, text)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    /// <summary>Espera a que aparezca esa ventana, esté donde esté el trabajo, y la responde una vez.</summary>
    private static void Answer<T>(MainWindow w, Action<T> answer) where T : Window
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(5) };
        timer.Tick += (_, _) =>
        {
            if (w.OwnedWindows.OfType<T>().FirstOrDefault(d => d.IsLoaded) is not { } dialog) return;
            timer.Stop();
            answer(dialog);
        };
        timer.Start();
    }

    /// <summary>Hojas con un título, un párrafo, texto tapado y, en la segunda, ninguna palabra.</summary>
    private static byte[] Document(int pages)
    {
        var objects = new List<byte[]>
        {
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(i => $"{4 + 2 * i} 0 R"))}] >>"),
            MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
        };
        for (int i = 0; i < pages; i++)
        {
            objects.Add(MiniPdf.Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {5 + 2 * i} 0 R >>"));
            objects.Add(MiniPdf.Stream("", i == 1 ? "0.2 0.4 0.7 rg 72 300 451 400 re f"
                : $"BT /F1 20 Tf 72 740 Td (Titulo ficticio {i + 1}) Tj ET BT /F1 11 Tf 72 700 Td (Un parrafo de ejemplo con texto inventado.) Tj ET " +
                  "BT /F1 11 Tf 72 650 Td (TAPADO7731) Tj ET 0 g 70 645 90 16 re f"));
        }
        return MiniPdf.Build(objects);
    }

    private static string Text(string docx)
    {
        using var zip = ZipFile.OpenRead(docx);
        using var xml = zip.GetEntry("word/document.xml")!.Open();
        return string.Concat(XDocument.Load(xml).Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));
    }

    [Fact]
    public void TheMode_IsAsked_AndRemembered() => With(Document(1), (w, _) =>
    {
        Assert.Equal(WordMode.Balanced, Preferences.WordMode);
        Answer<WordModeDialog>(w, d =>
        {
            var options = All<RadioButton>(d).ToList();
            Assert.Equal(3, options.Count);
            Assert.Equal("modalidad-Balanced", AutomationProperties.GetAutomationId(options.Single(o => o.IsChecked == true)));
            Assert.All(options, o => Assert.True(AutomationProperties.GetName(o).Length > 20)); // un lector de pantalla dice también qué cuesta cada una
            LookTests.Save(d, "139-modalidad-word");
            options[2].IsChecked = true;
            Click(d, "Cancelar");
        });
        Assert.Null(WordModeDialog.Ask(w));
        Assert.Equal(WordMode.Balanced, Preferences.WordMode); // se arrepintió: no se recuerda

        Answer<WordModeDialog>(w, d =>
        {
            All<RadioButton>(d).Last().IsChecked = true;
            Click(d, "Continuar…");
        });
        Assert.Equal(WordMode.Layout, WordModeDialog.Ask(w));
        Preferences.Reset();
        Assert.Equal(WordMode.Layout, Preferences.WordMode); // sigue así al volver a abrir el programa
    });

    /// <summary>Las tres modalidades con el motor aislado: el texto pasa, el tapado no, y la página sin texto queda como imagen y se dice.</summary>
    [Theory]
    [InlineData(WordMode.Editable)]
    [InlineData(WordMode.Balanced)]
    [InlineData(WordMode.Layout)]
    public void EveryMode_Converts_AndTells(WordMode mode) => With(Document(3), (w, doc) =>
    {
        Preferences.WordMode = mode;
        string? note = null, target = Path.Combine(_dir, "Salida.docx");
        w.Converted = n => note = n;
        Assert.True(WpfThread.Wait(w.ConvertBuiltInAsync(doc, doc.Client!, BuiltInFormat.Word, target)));
        string text = Text(target);
        Assert.Contains("Titulo ficticio 1", text, StringComparison.Ordinal);
        Assert.Contains("Titulo ficticio 3", text, StringComparison.Ordinal);
        Assert.DoesNotContain("TAPADO", text, StringComparison.Ordinal);
        Assert.Contains("3 página(s) convertida(s)", note!, StringComparison.Ordinal);
        Assert.Contains("Páginas: 2.", note!, StringComparison.Ordinal);
        Assert.Contains("texto tapado o invisible", note!, StringComparison.Ordinal);
        Assert.Equal(mode == WordMode.Layout, note!.Contains("cuadros puestos en su lugar", StringComparison.Ordinal));
        Assert.Equal(["Ficticio.pdf", "Salida.docx"], Directory.GetFiles(_dir).Select(Path.GetFileName).Where(n => !n!.EndsWith(".json", StringComparison.Ordinal)).Order());
    });

    [Fact]
    public void TheReport_SaysWhereItIs_AndWhatToReview() => With(Document(1), (w, _) =>
    {
        var report = new ConversionReport { Pages = 46, Pictures = 98, Tables = 4, Links = 12, HiddenWords = 2 };
        report.PicturePages.AddRange([1, 5, 12, 17, 26, 45]);
        report.RecognizedPages.AddRange([7, 8, 9]);
        report.Fonts["Gotham"] = "Arial";
        var notes = ConversionNotes.ForWord(report, WordMode.Balanced);
        Assert.Equal(4, notes.Done.Length);
        Assert.Contains(notes.Review, l => l.Contains("1, 5, 12, 17, 26, 45", StringComparison.Ordinal));
        Assert.Contains(notes.Review, l => l.Contains("7-9", StringComparison.Ordinal));
        Assert.Contains(notes.Review, l => l.Contains("Gotham → Arial", StringComparison.Ordinal));
        foreach (string button in new[] { "Abrir la carpeta", "Cerrar" })
        {
            Answer<ConversionReportDialog>(w, d =>
            {
                Assert.Equal(@"C:\Documentos\Informe ficticio.docx", All<TextBox>(d).Single().Text);
                LookTests.Save(d, "139-informe-word");
                Click(d, button);
            });
            Assert.Equal(button == "Abrir la carpeta", ConversionReportDialog.Show(w, "Exportar a Word", @"C:\Documentos\Informe ficticio.docx", notes));
        }
    });

    /// <summary>Cancelar a mitad de camino: no queda archivo, ni nuevo ni a medias, el documento sigue abierto y se puede volver a convertir.</summary>
    [Fact]
    public void Cancelling_LeavesNothingBehind() => With(Document(400), (w, doc) =>
    {
        string target = Path.Combine(_dir, "Salida.docx");
        bool cancelled = false;
        w.Converted = _ => { };
        Answer<ProgressDialog>(w, d =>
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(5) };
            timer.Tick += (_, _) =>
            {
                if (All<ProgressBar>(d).Single() is { IsIndeterminate: true } && d.IsVisible) return; // todavía no lee ninguna página
                timer.Stop();
                if (!d.IsVisible) return;
                LookTests.Save(d, "139-avance-word");
                Click(d, "Cancelar");
                cancelled = true;
            };
            timer.Start();
        });
        Assert.False(WpfThread.Wait(w.ConvertBuiltInAsync(doc, doc.Client!, BuiltInFormat.Word, target)));
        Assert.True(cancelled);
        Assert.Equal(["Ficticio.pdf"], Directory.GetFiles(_dir).Select(Path.GetFileName).Where(n => !n!.EndsWith(".json", StringComparison.Ordinal)));
        Assert.True(WpfThread.Wait(w.ConvertBuiltInAsync(doc, doc.Client!, BuiltInFormat.Word, target)));
        Assert.Contains("Titulo ficticio 400", Text(target), StringComparison.Ordinal);
    });

    [Fact]
    public void AScanWithoutText_IsNotPassedOffAsEditable() => With(MiniPdf.Build(
    [
        MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"), MiniPdf.Obj("<< /Type /Pages /Count 1 /Kids [3 0 R] >>"),
        MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R >>"), MiniPdf.Stream("", "0.5 g 50 50 400 600 re f"),
    ]), (w, doc) =>
    {
        string? note = null, target = Path.Combine(_dir, "Salida.docx");
        w.Converted = n => note = n;
        Assert.False(WpfThread.Wait(w.ConvertBuiltInAsync(doc, doc.Client!, BuiltInFormat.Word, target)));
        Assert.Contains("Reconocer texto (OCR)", note!, StringComparison.Ordinal);
        Assert.False(File.Exists(target));
        Preferences.WordMode = WordMode.Layout; // pedida a propósito, sí: una imagen por página, y se dice
        Assert.True(WpfThread.Wait(w.ConvertBuiltInAsync(doc, doc.Client!, BuiltInFormat.Word, target)));
        Assert.Contains("quedaron como imagen", note!, StringComparison.Ordinal);
    });

    [Fact]
    public void TheEngine_IsChosenInPreferences() => With(Document(1), (_, _) =>
    {
        Assert.Equal(WordEngine.Automatic, Preferences.WordEngine);
        var window = new PreferencesWindow { ShowActivated = false };
        window.Show();
        WpfThread.Pump();
        var list = All<ComboBox>(window).Single(c => AutomationProperties.GetAutomationId(c) == "motor-word");
        Assert.Equal(3, list.Items.Count);
        list.BringIntoView();
        WpfThread.Pump();
        LookTests.Save(window, "139-preferencias-word");
        list.SelectedIndex = 1;
        window.Close();
        Preferences.Reset();
        Assert.Equal(WordEngine.BuiltIn, Preferences.WordEngine);
        File.WriteAllText(Preferences.FilePath, """{ "WordEngine": 99, "WordMode": -4 }"""); // un archivo dañado o editado a mano
        Preferences.Reset();
        Assert.Equal((WordEngine.Automatic, WordMode.Balanced), (Preferences.WordEngine, Preferences.WordMode));
    });
}
