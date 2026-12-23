using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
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

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, uint message, nint wParam, nint lParam);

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
            var preview = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
            tab.RaiseEvent(preview);
            if (!preview.Handled) tab.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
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

        public void AssertUntouched(int asked, bool unsaved = false)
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
            Assert.Equal(unsaved, Editing.HasUnsavedChanges);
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

    private void WithParagraph(MessageBoxResult answer, Action<Scene> test) => WpfThread.Run(() =>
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
    public void Cancel_ChoosingAnotherTabWithTheKeyboard_KeepsTheText() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        int asked = 0;
        foreach (var key in new[] { Key.Left, Key.Right, Key.Home })
        {
            var tab = (ListBoxItem)s.Strip.ItemContainerGenerator.ContainerFromItem(s.Editing);
            var press = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(tab)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            tab.RaiseEvent(press);
            Assert.True(press.Handled);
            s.Settle();
            s.AssertUntouched(++asked);
        }
    });

    /// <summary>Red de seguridad: si la pestaña cambia por un camino que no preguntó antes, se vuelve y se pregunta igual.</summary>
    [Fact]
    public void Cancel_WhenTheTabChangedByItself_KeepsTheText() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        for (int i = 1; i <= 3; i++)
        {
            s.Tabs.SelectedItem = i % 2 == 0 ? null : s.First;
            s.Settle();
            var editor = All<TextBox>(s.Window).Single(t => t.Name == "Editor" && t.DataContext == s.Block);
            Assert.True(editor.IsVisible);
            Assert.Equal((Typed, Typed, i), (editor.Text, s.Block.EditText, s.Asked));
            Assert.Same(s.Editing, s.Tabs.SelectedItem);
            Assert.Same(s.Editing, s.Strip.SelectedItem);
        }
        s.Answer = MessageBoxResult.No;
        s.Strip.SelectedItem = s.First;
        s.Settle();
        Assert.Same(s.First, s.Tabs.SelectedItem);
        Assert.Same(s.First, s.Strip.SelectedItem);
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

    [Fact]
    public void Cancel_FinishingOrSaving_KeepsTheText() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        Call(s, "EndTextEdit_Click");
        s.AssertUntouched(1);
        Call(s, "EditImages_Click");
        s.AssertUntouched(2);
        ApplicationCommands.Save.Execute(null, s.Window);
        s.Settle();
        s.AssertUntouched(3);
    });

    /// <summary>«No» al párrafo y después «Cancelar» en la pregunta de guardar: tampoco se cierra ni se pierde nada.</summary>
    [Fact]
    public void Cancel_AtTheSaveQuestion_KeepsTheText() => WithParagraph(MessageBoxResult.No, s =>
    {
        Change(s.Editing);
        s.Window.AskBeforeClosing = _ => MessageBoxResult.Cancel;
        s.Window.AskBeforeExit = _ => MessageBoxResult.No;
        WpfThread.Wait(s.Window.CloseDocumentAsync(s.Editing));
        s.Settle();
        s.AssertUntouched(1, unsaved: true);
        WpfThread.Wait(s.Window.CloseSeveralAsync(keep: s.First));
        s.Settle();
        s.AssertUntouched(2, unsaved: true);
        s.CloseLikeWindows();
        s.AssertUntouched(3, unsaved: true);
    });

    /// <summary>Cerrar las otras conservando la que se edita: preguntar por otro documento no saca de donde se escribe.</summary>
    [Fact]
    public void ClosingTheOthers_WithUnsavedChanges_DoesNotLeaveTheParagraph() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        Change(s.First);
        s.Window.AskBeforeClosing = _ => MessageBoxResult.No;
        WpfThread.Wait(s.Window.CloseSeveralAsync(keep: s.Editing));
        s.Settle();
        s.AssertUntouched(0);
        Assert.Same(s.Editing, Assert.Single(s.Documents));
    });

    [Fact]
    public void Cancel_WithNewText_KeepsIt() => WithParagraph(MessageBoxResult.No, s =>
    {
        // El párrafo del principio se descarta y se escribe un texto nuevo.
        s.Window.GetType().GetMethod("CancelTextEdit", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(s.Window, null);
        s.Window.GetType().GetMethod("SetAddTextArmed", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(s.Window, [true]);
        var page = s.Editing.Pages[0];
        var border = All<Border>(s.Tabs).First(b => b.DataContext == page);
        var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent };
        Assert.True((bool)s.Window.GetType().GetMethod("StartAddTextOnPageClick", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(s.Window, [border, click])!);
        WpfThread.Pump();
        s.Block = page.TextBlocks.Single(b => b.IsNew);
        s.Editor = All<TextBox>(s.Window).Single(t => t.Name == "Editor" && t.DataContext == s.Block);
        s.Editor.Text = Typed;
        s.Editor.CaretIndex = 7;
        s.Answer = MessageBoxResult.Cancel;
        s.ClickTab(s.First);
        s.AssertUntouched(1);
        Home(s);
        s.AssertUntouched(2);
        s.CloseLikeWindows();
        s.AssertUntouched(3);
    });

    // ---------------------------------------------------------------- Descartar y aplicar

    public static TheoryData<string, bool> Ways()
    {
        var ways = new TheoryData<string, bool>();
        foreach (string way in new[] { "pestaña", "inicio", "abrir" })
        {
            ways.Add(way, true);
            ways.Add(way, false);
        }
        return ways;
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public void Leaving_AppliesOrDiscards_AndGoesOn(string way, bool apply) =>
        WithParagraph(apply ? MessageBoxResult.Yes : MessageBoxResult.No, s =>
        {
            if (way == "pestaña") s.ClickTab(s.First);
            else if (way == "inicio") Home(s);
            else WpfThread.Wait(s.Window.OpenFileAsync(Pdf("Cuatro.pdf")));
            s.Settle();
            Assert.Same(way switch { "pestaña" => s.First, "inicio" => null, _ => s.Documents[3] }, s.Tabs.SelectedItem);
            Assert.Same(s.Tabs.SelectedItem, s.Strip.SelectedItem);
            s.AssertInDocument(apply);
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClosingTabs_AppliesOrDiscards_AndCloses(bool apply) => WithParagraph(apply ? MessageBoxResult.Yes : MessageBoxResult.No, s =>
    {
        // Aplicado, el documento queda con cambios sin guardar y se pregunta por ellos; descartado, se cierra sin más.
        int save = 0;
        s.Window.AskBeforeClosing = d => { Assert.Same(s.Editing, d); save++; return MessageBoxResult.No; };
        WpfThread.Wait(s.Window.CloseSeveralAsync(keep: s.First));
        s.Settle();
        Assert.Same(s.Tabs.SelectedItem, Assert.Single(s.Documents));
        Assert.Equal((1, apply ? 1 : 0), (s.Asked, save));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClosingTheWindow_AppliesOrDiscards_AndCloses(bool apply) => WithParagraph(apply ? MessageBoxResult.Yes : MessageBoxResult.No, s =>
    {
        int unsaved = 0;
        s.Window.AskBeforeExit = n => { unsaved = n; return MessageBoxResult.No; };
        s.CloseLikeWindows();
        if (apply)
        {
            // Aplicado pero sin guardar: se pregunta, y no salir deja el documento abierto con el cambio.
            Assert.False(s.Closed);
            Assert.Equal(1, unsaved);
            s.AssertInDocument(true);
            s.Window.AskBeforeExit = _ => MessageBoxResult.Yes;
            s.CloseLikeWindows();
        }
        Assert.True(s.Closed);
        Assert.Equal(1, s.Asked);
    });

    /// <summary>Se pidió aplicar y enseguida se cierra o se cambia de pestaña: se espera al motor, sin preguntar otra vez.</summary>
    [Fact]
    public void Leaving_WhileItIsBeingApplied_WaitsForIt() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        int unsaved = 0;
        s.Window.AskBeforeExit = n => { unsaved = n; return MessageBoxResult.No; };
        typeof(MainWindow).GetMethod("TextApply_Click", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(s.Window, [s.Window, new RoutedEventArgs()]);
        Assert.True(Field<bool>(s.Window, "_applyingText"));
        s.CloseLikeWindows();
        Assert.False(s.Closed);
        Assert.Equal((0, 1), (s.Asked, unsaved));
        Assert.True(s.Editing.HasUnsavedChanges);
    });

    /// <summary>Si el motor no puede aplicarlo, se avisa y lo escrito sigue en su cuadro (se puede copiar o reintentar).</summary>
    [Fact]
    public void WhenItCannotBeApplied_TheTextStays() => WithParagraph(MessageBoxResult.Yes, s =>
    {
        int warned = 0;
        var close = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Normal, (_, _) =>
        {
            foreach (var dialog in Application.Current.Windows.OfType<Window>().Where(d => d.Title.EndsWith("Error", StringComparison.Ordinal)).ToList()) { warned++; dialog.Close(); }
        }, Dispatcher.CurrentDispatcher);
        using (var engine = Process.GetProcessById(s.Editing.EngineProcessId!.Value)) { engine.Kill(); engine.WaitForExit(); }
        s.ClickTab(s.First);
        s.CloseLikeWindows();
        close.Stop();
        Assert.Equal((2, 2), (s.Asked, warned));
        Assert.False(s.Closed);
        Assert.Same(s.Editing, s.Tabs.SelectedItem);
        Assert.Same(s.Block, Field<TextBlockOverlay?>(s.Window, "_editingBlock"));
        Assert.Equal(Typed, s.Block.EditText);
    });

    [Fact]
    public void WithoutChanges_NothingIsAsked() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        s.Editor.Text = s.Block.Info.Text.Replace("\n", "\r\n", StringComparison.Ordinal);
        s.ClickTab(s.First);
        Assert.Same(s.First, s.Tabs.SelectedItem);
        Assert.Equal(0, s.Asked);
        s.CloseLikeWindows();
        Assert.True(s.Closed);
    });

    private static void Call(Scene s, string handler)
    {
        typeof(MainWindow).GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(s.Window, [s.Window, new RoutedEventArgs()]);
        s.Settle();
    }

    private static void Change(DocumentViewModel doc)
    {
        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[0], 0.5, 0.5, "Nota de prueba", 0xFFE600));
        Assert.True(doc.HasUnsavedChanges);
    }
}
