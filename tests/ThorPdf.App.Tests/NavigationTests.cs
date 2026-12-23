using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>Teclado, panel lateral y pantalla completa en la ventana real, con documentos abiertos.</summary>
[Collection("Preferencias")]
public sealed class NavigationTests : IDisposable
{
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-teclado-{Guid.NewGuid():N}");

    public NavigationTests()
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

    private static T Named<T>(MainWindow w, string name) where T : class => (T)w.FindName(name);

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(root); i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var nested in All<T>(child)) yield return nested;
        }
    }

    private static ScrollViewer Scroller(MainWindow w) => All<ScrollViewer>(Named<TabControl>(w, "Tabs")).Single(s => s.Name == "Scroller");

    private static bool Press(MainWindow w, Key key, ModifierKeys modifiers = ModifierKeys.None, IInputElement? focus = null)
    {
        bool handled = w.HandleNavigationKey(key, modifiers, focus);
        WpfThread.Pump();
        return handled;
    }

    private void WithDocuments(int count, Action<MainWindow, ObservableCollection<DocumentViewModel>> test) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { ShowActivated = false };
        var documents = (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        try
        {
            w.Show();
            for (int i = 1; i <= count; i++)
            {
                string path = Path.Combine(_dir, $"Ejemplo {i}.pdf");
                EngineMemoryExperiment.WriteIllustrated(path, 6, withText: true);
                WpfThread.Wait(w.OpenFileAsync(path));
            }
            WpfThread.PumpUntil(() => documents[^1].Pages[0].Image is not null);
            test(w, documents);
        }
        finally
        {
            foreach (var doc in documents.ToList()) WpfThread.Wait(doc.DisposeAsync().AsTask());
            documents.Clear();
            w.Close();
            WpfThread.Pump();
        }
    });

    [Fact]
    public void Keys_MoveTheDocument() => WithDocuments(2, (w, documents) =>
    {
        var doc = documents[1];
        var scroller = Scroller(w);
        Assert.True(Press(w, Key.Down));
        Assert.True(scroller.VerticalOffset > 0);
        Assert.True(Press(w, Key.Up));
        Assert.InRange(scroller.VerticalOffset, 0, 20);

        Assert.True(Press(w, Key.Space));
        double screen = scroller.VerticalOffset;
        Assert.InRange(screen, scroller.ViewportHeight * 0.8, scroller.ViewportHeight);
        Assert.True(Press(w, Key.Space, ModifierKeys.Shift));
        Assert.InRange(scroller.VerticalOffset, 0, 20);
        Assert.True(Press(w, Key.PageDown));
        Assert.InRange(scroller.VerticalOffset, screen - 20, screen + 20);
        Assert.True(Press(w, Key.PageUp));

        Assert.True(Press(w, Key.Right));
        Assert.Equal(2, doc.CurrentPage);
        Assert.True(Press(w, Key.Left));
        Assert.Equal(1, doc.CurrentPage);
        Assert.True(Press(w, Key.Left)); // en la primera página no hay adónde ir
        Assert.Equal(1, doc.CurrentPage);
        Assert.True(Press(w, Key.End));
        WpfThread.PumpUntil(() => doc.CurrentPage == 6);
        double end = scroller.VerticalOffset;
        Press(w, Key.Right);
        Assert.Equal(end, scroller.VerticalOffset, 0);
        Assert.True(Press(w, Key.Home));
        Assert.Equal(1, doc.CurrentPage);

        // Página ampliada: → la recorre a lo ancho antes de pasar a la siguiente.
        doc.SetZoom(4);
        WpfThread.Pump();
        scroller.ScrollToHorizontalOffset(0);
        WpfThread.Pump();
        Press(w, Key.Right);
        Assert.True(scroller.HorizontalOffset > 0);
        Assert.Equal(1, doc.CurrentPage);

        // «Una página» y «Libro» encajadas: una pantalla es una página o un par.
        foreach (var (mode, second) in new[] { (ViewMode.SinglePage, 2), (ViewMode.Book, 2) })
        {
            Named<ListBox>(w, "ViewModeBox").SelectedIndex = (int)mode;
            WpfThread.Pump();
            Press(w, Key.Home);
            Press(w, Key.Space);
            Assert.Equal(second, doc.CurrentPage);
            Press(w, Key.PageUp);
            Assert.Equal(1, doc.CurrentPage);
        }

        // Donde las teclas ya tienen uso, no se tocan.
        foreach (var control in new IInputElement[] { new TextBox(), new ComboBox(), new ListBoxItem(), new Button(), new CheckBox(), new MenuItem() })
        {
            Assert.False(Press(w, Key.Space, focus: control));
            Assert.False(Press(w, Key.Down, focus: control));
        }
        Assert.False(Press(w, Key.Left, ModifierKeys.Alt));

        // Ctrl+Tab: en círculo, y desde Inicio.
        var tabs = Named<TabControl>(w, "Tabs");
        Assert.True(Press(w, Key.Tab, ModifierKeys.Control));
        Assert.Same(documents[0], tabs.SelectedItem);
        Assert.True(Press(w, Key.Tab, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.Same(documents[1], tabs.SelectedItem);
        tabs.SelectedItem = null;
        WpfThread.Pump();
        Assert.False(Press(w, Key.Down));
        Assert.True(Press(w, Key.Tab, ModifierKeys.Control));
        Assert.Same(documents[0], tabs.SelectedItem);
        Assert.False(Press(w, Key.Tab));
    });

    [Fact]
    public void SidePanel_CollapsesToItsIcons_AndIsRemembered() => WithDocuments(2, (w, documents) =>
    {
        var side = All<TabControl>(Named<TabControl>(w, "Tabs")).Single();
        double viewer = Scroller(w).ActualWidth;
        LookTests.Save(w, "panel-desplegado");
        AppCommands.ToggleSidePanel.Execute(null, w);
        WpfThread.Pump();
        Assert.All(documents, d => Assert.False(d.IsSidePanelOpen));
        Assert.InRange(side.ActualWidth, 50, 54);
        Assert.True(Scroller(w).ActualWidth > viewer + 200);
        LookTests.Save(w, "panel-contraido");
        Preferences.Reset(); // como al volver a abrir THOR
        Assert.False(Preferences.SidePanelOpen);

        // Un ícono lo despliega en su sección.
        var outline = side.Items.OfType<TabItem>().ElementAt(1);
        outline.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
        WpfThread.Pump();
        Assert.All(documents, d => Assert.True(d.IsSidePanelOpen));
        Assert.True(side.ActualWidth > 250);
        Preferences.Reset();
        Assert.True(Preferences.SidePanelOpen);
    });

    [Fact]
    public void FullScreen_ShowsTheHint_AndLeavesWithEscOrTheButton() => WithDocuments(1, (w, documents) =>
    {
        var hint = Named<Border>(w, "FullScreenHint");
        var exit = Named<Border>(w, "FullScreenExit");
        var titleBar = Named<Grid>(w, "TitleBar");
        var side = All<TabControl>(Named<TabControl>(w, "Tabs")).Single();
        var before = (w.WindowState, w.WindowStyle, WindowChrome.GetWindowChrome(w).CaptionHeight);

        AppCommands.FullScreen.Execute(null, w);
        WpfThread.Pump();
        Assert.True(w.IsFullScreen && hint.IsVisible && !exit.IsVisible && !titleBar.IsVisible);
        Assert.Equal(0, WindowChrome.GetWindowChrome(w).CaptionHeight);
        Thread.Sleep(200);
        WpfThread.Pump();
        LookTests.Save(w, "pantalla-completa-aviso");
        WpfThread.PumpUntil(() => !hint.IsVisible); // se va solo

        w.FullScreenPointerMoved(400);
        Assert.False(exit.IsVisible);
        w.FullScreenPointerMoved(10);
        Thread.Sleep(200);
        WpfThread.Pump();
        Assert.True(exit.IsVisible);
        LookTests.Save(w, "pantalla-completa-boton");
        WpfThread.PumpUntil(() => !exit.IsVisible);

        AppCommands.ToggleSidePanel.Execute(null, w); // contraído en pantalla completa: ni los íconos
        WpfThread.Pump();
        Assert.False(side.IsVisible);

        w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
        WpfThread.Pump();
        Assert.True(!w.IsFullScreen && titleBar.IsVisible && side.IsVisible && !hint.IsVisible);
        Assert.Equal(before, (w.WindowState, w.WindowStyle, WindowChrome.GetWindowChrome(w).CaptionHeight));

        AppCommands.FullScreen.Execute(null, w);
        w.FullScreenPointerMoved(10);
        WpfThread.Pump();
        var button = (Button)exit.Child;
        ((RoutedCommand)button.Command).Execute(null, button);
        WpfThread.Pump();
        Assert.False(w.IsFullScreen);
        Assert.Equal(before, (w.WindowState, w.WindowStyle, WindowChrome.GetWindowChrome(w).CaptionHeight));
        Assert.True(documents[0].IsLoaded);
    });
}
