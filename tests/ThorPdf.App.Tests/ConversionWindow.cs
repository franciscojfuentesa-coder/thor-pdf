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

/// <summary>Una ventana real con un documento ficticio abierto, en una carpeta propia, y cómo responder los diálogos que muestre.</summary>
public abstract class ConversionWindow : IDisposable
{
    protected readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-word-{Guid.NewGuid():N}");
    private readonly List<DispatcherTimer> _waiting = [];
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;

    protected ConversionWindow()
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

    protected void With(byte[] pdf, Action<MainWindow, DocumentViewModel> test) => WpfThread.Run(() =>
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
            Assert.Empty(_waiting); // todo diálogo que se esperaba apareció
            Assert.Equal(pdf, File.ReadAllBytes(path)); // el original no se toca nunca
            Assert.False(documents.Single().HasUnsavedChanges);
        }
        finally
        {
            // Un temporizador tan seguido no deja terminar a Pump, que espera a que no quede nada pendiente: si algo falló antes, la prueba se detenía aquí y no se sabía qué fue.
            foreach (var timer in _waiting) timer.Stop();
            _waiting.Clear();
            foreach (var doc in documents.ToList()) WpfThread.Wait(doc.DisposeAsync().AsTask());
            documents.Clear();
            w.Close();
            WpfThread.Pump();
        }
    }, minutes: 4);

    /// <summary>Lo mismo que <see cref="All"/>, para quien no es una de estas pruebas.</summary>
    internal static IEnumerable<T> Every<T>(DependencyObject root) where T : DependencyObject => All<T>(root);

    protected static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var deeper in All<T>(child)) yield return deeper;
        }
    }

    /// <summary>Como un clic de verdad: también cierra los botones que solo son «cancelar», algo que levantar el evento no hace.</summary>
    protected static void Click(Window dialog, string text) =>
        typeof(ButtonBase).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(All<Button>(dialog).Single(b => Equals(b.Content, text)), null);

    /// <summary>Espera a que aparezca esa ventana, esté donde esté el trabajo, y la responde una vez.</summary>
    protected void Answer<T>(MainWindow w, Action<T> answer) where T : Window
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(5) };
        timer.Tick += (_, _) =>
        {
            if (w.OwnedWindows.OfType<T>().FirstOrDefault(d => d.IsLoaded) is not { } dialog) return;
            timer.Stop();
            _waiting.Remove(timer);
            answer(dialog);
        };
        _waiting.Add(timer);
        timer.Start();
    }

    protected static void Press(Button button) => typeof(ButtonBase).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(button, null);

    /// <summary>Actúa una vez, cuando el trabajo va de verdad por esa parte.</summary>
    internal static void WhenWorking(MainWindow w, WorkIndicator work, double from, Action act)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(5) };
        timer.Tick += (_, _) =>
        {
            if (w.IsVisible && !(work.IsRunning && work.Fraction >= from)) return;
            timer.Stop();
            if (work.IsRunning) act();
        };
        timer.Start();
    }

    /// <summary>Hojas con un título, un párrafo, texto tapado y, en la segunda, ninguna palabra.</summary>
    protected static byte[] Document(int pages)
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
}
