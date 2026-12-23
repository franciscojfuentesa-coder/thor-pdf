using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using Xunit;
using IOPath = System.IO.Path;

namespace ThorPdf.App.Tests;

/// <summary>
/// Un párrafo a medio escribir no se pierde por salir de él, en la ventana real y por cada camino: otra pestaña, Inicio, cerrar
/// las otras, cerrar todas, cerrar la aplicación, abrir otro PDF, guardar… «Cancelar» lo deja exactamente como estaba.
/// </summary>
[Collection("Preferencias")]
public sealed partial class UnfinishedParagraphTests : IDisposable
{
    private const string Typed = "Texto que todavía no se aplicó: áéí 123";
    private const int WM_SYSCOMMAND = 0x0112, SC_CLOSE = 0xF060;

    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;
    private readonly string _dir = IOPath.Combine(IOPath.GetTempPath(), $"thor-parrafo-{Guid.NewGuid():N}");

    public UnfinishedParagraphTests()
    {
        Directory.CreateDirectory(_dir);
        Preferences.FilePath = IOPath.Combine(_dir, "preferencias.json");
        RecentFiles.FilePath = IOPath.Combine(_dir, "recientes.json");
        Preferences.Reset();
        RecentFiles.Reset();
        Preferences.Language = AppLanguage.Spanish;
        Preferences.Theme = AppTheme.Light;
    }

    public void Dispose()
    {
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

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(root); i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var nested in All<T>(child)) yield return nested;
        }
    }

    private static T Field<T>(MainWindow w, string name) =>
        (T)typeof(MainWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;

    /// <summary>La ventana con tres documentos, un párrafo del segundo a medio escribir y la respuesta que dará el usuario.</summary>
    private sealed class Scene(MainWindow window, ObservableCollection<DocumentViewModel> documents)
    {
        public MainWindow Window => window;
        public ObservableCollection<DocumentViewModel> Documents => documents;
        public DocumentViewModel First => documents[0];
        public DocumentViewModel Editing { get; set; } = null!;
        public TextBlockOverlay Block { get; set; } = null!;
        public TextBox Editor { get; set; } = null!;
        public MessageBoxResult Answer { get; set; }
        public int Asked { get; set; }
        public bool Closed { get; set; }

        public TabControl Tabs => (TabControl)window.FindName("Tabs");
        public ListBox Strip => (ListBox)window.FindName("DocTabStrip");

        public void ClickTab(DocumentViewModel doc)
        {
            var tab = (ListBoxItem)Strip.ItemContainerGenerator.ContainerFromItem(doc);
            tab.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            Settle();
        }

        /// <summary>Lo mismo que hacen la X y Alt+F4: Windows le manda a la ventana la orden de cerrar.</summary>
        public void CloseLikeWindows()
        {
            _ = SendMessage(new WindowInteropHelper(window).Handle, WM_SYSCOMMAND, SC_CLOSE, 0);
            Settle();
        }

        /// <summary>Espera a que terminen la pregunta, el motor y lo que venga después.</summary>
        public void Settle()
        {
            for (int i = 0; i < 6; i++)
            {
                WpfThread.PumpUntil(() => !Field<bool>(window, "_applyingText"));
                Thread.Sleep(30);
            }
        }

        public void AssertUntouched(int asked)
        {
            Assert.False(Closed, "La ventana se cerró.");
            Assert.Contains(Editing, documents);
            Assert.True(Field<TextBlockOverlay?>(window, "_editingBlock") == Block, "El párrafo dejó de editarse y se perdió lo escrito.");
            Assert.Equal(Typed, Block.EditText);
            Assert.True(Block.IsEditing);
            Assert.Same(Editing, Tabs.SelectedItem);
            Assert.Same(Editing, Strip.SelectedItem);
            Assert.True(Editor.IsVisible, "El cuadro dejó de verse.");
            Assert.Equal(Typed, Editor.Text);
            Assert.Equal(7, Editor.CaretIndex);
            Assert.False(Editing.HasUnsavedChanges);
            Assert.Equal(asked, Asked);
        }

        /// <summary>El documento, leído otra vez del motor, tiene o no lo escrito.</summary>
        public void AssertInDocument(bool expected)
        {
            Assert.Equal(1, Asked);
            Assert.Null(Field<TextBlockOverlay?>(window, "_editingBlock"));
            Assert.Equal(expected, Editing.HasUnsavedChanges);
            var read = Editing.GetTextBlocksAsync(Editing.Pages[0]);
            WpfThread.Wait(read);
            Assert.Equal(expected, read.Result.Any(b => b.Text.Contains("todavía no se aplicó", StringComparison.Ordinal)));
        }
    }

    private void WithParagraph(MessageBoxResult answer, Action<Scene> test, bool newText = false) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { ShowActivated = false };
        var scene = new Scene(w, Field<ObservableCollection<DocumentViewModel>>(w, "_documents")) { Answer = answer };
        w.Closed += (_, _) => scene.Closed = true;
        w.AskAboutParagraph = () => { scene.Asked++; return scene.Answer; };
        try
        {
            w.Show();
            WpfThread.Pump();
            foreach (string name in new[] { "Uno.pdf", "Dos.pdf", "Tres.pdf" }) Open(w, name);
            scene.Editing = scene.Documents[1];
            scene.ClickTab(scene.Editing);
            Assert.Same(scene.Editing, scene.Tabs.SelectedItem);
            typeof(MainWindow).GetMethod("EditText_Click", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, [w, new RoutedEventArgs()]);
            var page = scene.Editing.Pages[0];
            WpfThread.PumpUntil(() => page.TextBlocks.Count > 0);
            // Clic en el párrafo y se escribe.
            scene.Block = page.TextBlocks[0];
            var frame = All<Rectangle>(w).Single(r => r.Name == "Frame" && r.DataContext == scene.Block);
            frame.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            WpfThread.Pump();
            scene.Editor = All<TextBox>(w).Single(t => t.Name == "Editor" && t.DataContext == scene.Block);
            scene.Editor.Text = Typed;
            scene.Editor.CaretIndex = 7;
            WpfThread.Pump();
            Assert.Equal(Typed, scene.Block.EditText);
            test(scene);
        }
        finally
        {
            w.AskAboutParagraph = () => MessageBoxResult.No;
            w.AskBeforeExit = _ => MessageBoxResult.Yes;
            foreach (var doc in scene.Documents.ToList()) WpfThread.Wait(doc.DisposeAsync().AsTask());
            if (!scene.Closed) w.Close();
            WpfThread.PumpUntil(() => scene.Closed);
        }
    });

    private string Pdf(string name)
    {
        string path = IOPath.Combine(_dir, name);
        if (!File.Exists(path)) EngineMemoryExperiment.WriteIllustrated(path, 2, withText: true);
        return path;
    }

    private void Open(MainWindow w, string name)
    {
        WpfThread.Wait(w.OpenFileAsync(Pdf(name)));
        var doc = Field<ObservableCollection<DocumentViewModel>>(w, "_documents")[^1];
        Assert.True(doc.IsLoaded, doc.Error);
        WpfThread.PumpUntil(() => doc.Pages[0].Image is not null);
    }

    private static void Home(Scene s)
    {
        All<Button>(s.Window).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Inicio: archivos recientes y abrir un PDF").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        s.Settle();
    }

    // ---------------------------------------------------------------- Cancelar: el texto queda como estaba

    [Fact]
    public void Cancel_ClickingAnotherTab_KeepsTheText() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        s.ClickTab(s.First);
        s.AssertUntouched(1);
        s.ClickTab(s.First); // y otra vez
        s.AssertUntouched(2);
    });

    [Fact]
    public void Cancel_GoingHome_KeepsTheText() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        Home(s);
        s.AssertUntouched(1);
        Assert.NotEqual(Visibility.Visible, ((FrameworkElement)s.Window.FindName("EmptyState")).Visibility);
    });

    [Fact]
    public void Cancel_ClosingTheOtherTabs_KeepsTheText() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        WpfThread.Wait(s.Window.CloseSeveralAsync(keep: s.First));
        s.Settle();
        s.AssertUntouched(1);
        Assert.Equal(3, s.Documents.Count);
    });

    [Fact]
    public void Cancel_ClosingAllTabs_KeepsTheText() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        WpfThread.Wait(s.Window.CloseSeveralAsync(keep: null));
        s.Settle();
        s.AssertUntouched(1);
    });

    [Fact]
    public void Cancel_ClosingTheWindow_KeepsTheText() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        s.CloseLikeWindows();
        s.AssertUntouched(1);
        s.CloseLikeWindows();
        s.AssertUntouched(2);
    });

    [Fact]
    public void Cancel_OpeningAnotherPdf_KeepsTheText() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        WpfThread.Wait(s.Window.OpenFileAsync(Pdf("Cuatro.pdf")));
        s.Settle();
        s.AssertUntouched(1);
        Assert.Equal(4, s.Documents.Count); // el nuevo queda abierto, en su pestaña
        WpfThread.Wait(s.Window.OpenFileAsync(Pdf("Uno.pdf"))); // ya abierto: solo se iría a su pestaña
        s.Settle();
        s.AssertUntouched(2);
    });
}
