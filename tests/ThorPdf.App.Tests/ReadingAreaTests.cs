using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// La beta 2 de la 1.3.1 en la ventana real: barra flotante, miniatura activa, ancho del panel, pestañas, inicio, barra de
/// estado y atajos. En la compilación deja imágenes en varios tamaños y escalas, en los dos idiomas y temas.
/// </summary>
[Collection("Preferencias")]
public sealed class ReadingAreaTests : IDisposable
{
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-lectura-{Guid.NewGuid():N}");

    public ReadingAreaTests()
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

    private static bool Building => Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is { Length: > 0 };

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

    private static ObservableCollection<DocumentViewModel> Documents(MainWindow w) =>
        (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;

    private static Rect Area(FrameworkElement element, Visual within) => element.TransformToAncestor(within).TransformBounds(new Rect(element.RenderSize));

    private void Open(MainWindow w, string name, int pages)
    {
        string path = Path.Combine(_dir, name);
        if (!File.Exists(path)) EngineMemoryExperiment.WriteIllustrated(path, pages, withText: true);
        WpfThread.Wait(w.OpenFileAsync(path));
        var doc = Documents(w).Single(d => d.FilePath == path);
        Assert.True(doc.IsLoaded, doc.Error);
        WpfThread.PumpUntil(() => doc.Pages[0].Image is not null);
    }

    private void WithWindow(Action<MainWindow, ObservableCollection<DocumentViewModel>> test) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { ShowActivated = false };
        var documents = Documents(w);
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
    });

    [Fact]
    public void PageBar_IsCentered_HidesItself_AndCanBePinned() => WithWindow((w, documents) =>
    {
        Open(w, "Ejemplo.pdf", 6);
        var pill = Named<Border>(w, "PagePill");
        var viewer = Named<Grid>(w, "ViewerArea");
        var scroller = Scroller(w);
        void Centered()
        {
            WpfThread.Pump();
            Rect bar = Area(pill, viewer), pages = Area(scroller, viewer);
            double center = Math.Clamp(pages.Left + (pages.Width - bar.Width) / 2, 0, Math.Max(0, viewer.ActualWidth - bar.Width));
            Assert.InRange(bar.Left, center - 1.5, center + 1.5);
            Assert.True(bar.Left >= -0.5 && bar.Right <= viewer.ActualWidth + 0.5);
        }

        Centered();
        AppCommands.ToggleSidePanel.Execute(null, w);
        Centered();
        AppCommands.ToggleSidePanel.Execute(null, w);
        Centered();

        // Se oculta sola y vuelve al acercar el mouse; el documento no se mueve ni cambia de tamaño.
        scroller.ScrollToVerticalOffset(700);
        WpfThread.Pump();
        var before = (scroller.VerticalOffset, scroller.ViewportHeight, documents[0].Zoom);
        WpfThread.PumpUntil(() => !w.IsPageBarShown);
        Assert.False(pill.IsHitTestVisible);
        w.PageBarPointerMoved(new Point(viewer.ActualWidth / 2, 100));
        Assert.False(w.IsPageBarShown);
        w.PageBarPointerMoved(new Point(20, viewer.ActualHeight - 20)); // sobre el panel lateral
        Assert.False(w.IsPageBarShown);
        w.PageBarPointerMoved(new Point(viewer.ActualWidth / 2, viewer.ActualHeight - 20));
        Assert.True(w.IsPageBarShown && pill.IsHitTestVisible);
        Thread.Sleep(250);
        WpfThread.Pump();
        Assert.Equal(before, (scroller.VerticalOffset, scroller.ViewportHeight, documents[0].Zoom));
        Save(w, "beta3-barra-flotante");

        // Fijada: debajo de las páginas, sin tapar, siempre visible y también en pantalla completa.
        var pin = Named<Button>(w, "PageBarPin");
        pin.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, pin));
        WpfThread.Pump();
        Assert.True(Area(pill, viewer).Top >= Area(scroller, viewer).Bottom - 0.5);
        Assert.Equal(before.VerticalOffset, scroller.VerticalOffset, 0);
        Thread.Sleep(3300);
        WpfThread.Pump();
        Assert.True(w.IsPageBarShown);
        Save(w, "beta3-barra-fija");
        AppCommands.FullScreen.Execute(null, w);
        WpfThread.Pump();
        Assert.True(w.IsPageBarShown && Area(pill, viewer).Top >= Area(scroller, viewer).Bottom - 0.5);
        AppCommands.FullScreen.Execute(null, w);
        Centered();
        Preferences.Reset(); // como al volver a abrir THOR
        Assert.True(Preferences.PageBarPinned);
        pin.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, pin));
        WpfThread.Pump();
        Assert.Equal(before.ViewportHeight, scroller.ViewportHeight, 0);
        Assert.False(Preferences.PageBarPinned);
    });

    [Fact]
    public void GoToPage_AndStatusBar_FollowTheDocument() => WithWindow((w, documents) =>
    {
        var status = Named<TextBlock>(w, "StatusText");
        var info = Named<TextBlock>(w, "DocumentInfoText");
        Assert.Contains("Ctrl+O", status.Text, StringComparison.Ordinal);
        Assert.Equal("", info.Text);
        Open(w, "Uno.pdf", 6);
        Open(w, "Dos.pdf", 3);
        var tabs = Named<TabControl>(w, "Tabs");
        Assert.StartsWith("Página 1 de 3  ·  ", info.Text, StringComparison.Ordinal);
        Assert.EndsWith("Vista continua", info.Text, StringComparison.Ordinal);

        // El error de la 1.3: el mensaje de Inicio seguía al volver a un documento abierto.
        var home = typeof(MainWindow).GetMethod("ShowHome", BindingFlags.NonPublic | BindingFlags.Instance)!;
        home.Invoke(w, null);
        Assert.StartsWith("Inicio:", status.Text, StringComparison.Ordinal);
        Assert.Equal("", info.Text);
        tabs.SelectedItem = documents[0];
        WpfThread.Pump();
        Assert.Equal("Uno.pdf: 6 páginas", status.Text);

        // Ctrl+G muestra la barra; un número que no existe no mueve nada y lo explica.
        WpfThread.PumpUntil(() => !w.IsPageBarShown);
        AppCommands.GoToPage.Execute(null, w);
        Assert.True(w.IsPageBarShown);
        var box = Named<TextBox>(w, "PageBox");
        void Enter(string text)
        {
            box.Text = text;
            box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
            WpfThread.Pump();
        }
        Enter("99");
        Assert.Equal(1, documents[0].CurrentPage);
        Assert.Contains("de 1 a 6", status.Text, StringComparison.Ordinal);
        Enter("4");
        Assert.Equal(4, documents[0].CurrentPage);
        Assert.StartsWith("Página 4 de 6", info.Text, StringComparison.Ordinal);
        documents[0].SetZoom(1.25);
        Named<ListBox>(w, "ViewModeBox").SelectedIndex = (int)ViewMode.Book;
        WpfThread.Pump();
        Assert.EndsWith("Libro", info.Text, StringComparison.Ordinal);
    });

    /// <summary>
    /// El número de página se sabe en el acto, pero el casillero se escribe una sola vez, después de dibujar: hacerlo en cada paso obligaba a
    /// distribuir la ventana de nuevo y alargaba las pausas al arrastrar la barra.
    /// </summary>
    [Fact]
    public void DraggingTheBar_KnowsThePageAtOnce_AndWritesItOnlyOnce() => WithWindow((w, documents) =>
    {
        Open(w, "Ejemplo.pdf", 60);
        var doc = documents[0];
        var scroller = Scroller(w);
        var box = Named<TextBox>(w, "PageBox");
        WpfThread.Pump();
        int written = 0;
        box.TextChanged += (_, _) => written++;
        var pages = new List<int>();
        foreach (double at in new[] { 0.3, 0.6, 0.9 })
        {
            scroller.ScrollToVerticalOffset(scroller.ScrollableHeight * at);
            scroller.UpdateLayout();
            pages.Add(doc.CurrentPage);
        }
        Assert.True(pages[0] > 1 && pages[0] < pages[1] && pages[1] < pages[2], string.Join(", ", pages));
        Assert.Equal(0, written);
        WpfThread.Pump();
        Assert.Equal(1, written);
        Assert.Equal(doc.CurrentPage.ToString(System.Globalization.CultureInfo.CurrentCulture), box.Text);
        Assert.StartsWith($"Página {doc.CurrentPage} de 60", Named<TextBlock>(w, "DocumentInfoText").Text, StringComparison.Ordinal);
    });

    [Fact]
    public void DrawingOrder_IsWhatIsSeen_AfterDraggingTheBar() => WithWindow((w, documents) =>
    {
        Open(w, "Ejemplo.pdf", 60);
        var doc = documents[0];
        var scroller = Scroller(w);
        foreach (double at in new[] { 0.5, 0.9, 0.2 })
        {
            double offset = scroller.ScrollableHeight * at;
            scroller.ScrollToVerticalOffset(offset);
            WpfThread.PumpUntil(() => Math.Abs(scroller.VerticalOffset - offset) < 1 && doc.Pages.Any(p => w.Nearness(p) < scroller.ViewportHeight + 1));
            var order = doc.Pages.Where(p => w.Nearness(p) is not null).OrderBy(p => w.Nearness(p)).Select(p => p.Number).ToList();
            var seen = doc.Pages.Where(p => w.Nearness(p) <= scroller.ViewportHeight).Select(p => p.Number).ToList();
            // Las que se ven van juntas, antes que las que Windows prepara fuera de la vista, y están donde se soltó la barra.
            Assert.Equal(seen.Order(), order.Take(seen.Count).Order());
            Assert.Equal(seen.Count - 1, seen.Max() - seen.Min());
            Assert.InRange(seen.Min(), 60 * at - 3, 60 * at + 3);
            Assert.True(order.Count > seen.Count, "Sin páginas preparadas fuera de la vista no se prueba nada.");
        }
    });

    [Fact]
    public void Thumbnail_FollowsThePage_WithoutFightingTheUser() => WithWindow((w, documents) =>
    {
        Open(w, "Ejemplo.pdf", 30);
        var doc = documents[0];
        var list = All<ListBox>(w).Single(l => l.Name == "ThumbList");
        var thumbs = All<ScrollViewer>(list).First();
        bool Visible(int page) => list.ItemContainerGenerator.ContainerFromIndex(page - 1) is ListBoxItem item &&
            Area(item, list) is var r && r.Top >= -1 && r.Bottom <= list.ActualHeight + 1;
        Assert.Same(doc.Pages[0], list.SelectedItem);
        w.GoToPage(20);
        WpfThread.PumpUntil(() => ReferenceEquals(list.SelectedItem, doc.Pages[19]) && Visible(20), "La miniatura no siguió a la página.");
        Assert.True(doc.Pages.Count(p => p.IsThumbRealized) < 20); // no se dibujan todas al pasar

        thumbs.ScrollToTop(); // a mano: sigue ahí mientras no cambie la página
        Thread.Sleep(400);
        WpfThread.Pump();
        Assert.False(Visible(20));
        Scroller(w).ScrollToVerticalOffset(Scroller(w).VerticalOffset + 40);
        Thread.Sleep(400);
        WpfThread.Pump();
        Assert.Equal(20, doc.CurrentPage);
        Assert.False(Visible(20));

        list.SetCurrentValue(Selector.SelectedItemProperty, doc.Pages[2]); // elegir una miniatura lleva a su página
        WpfThread.PumpUntil(() => doc.CurrentPage == 3);
        Assert.Same(doc.Pages[2], list.SelectedItem);
        w.GoToPage(8);
        WpfThread.PumpUntil(() => ReferenceEquals(list.SelectedItem, doc.Pages[7]) && Visible(8));

        // Otro documento: su propia página, sin saltar.
        Open(w, "Otro.pdf", 4);
        WpfThread.PumpUntil(() => ReferenceEquals(All<ListBox>(w).Single(l => l.Name == "ThumbList").SelectedItem, documents[1].Pages[0]));
        Named<TabControl>(w, "Tabs").SelectedItem = doc;
        WpfThread.PumpUntil(() => ReferenceEquals(All<ListBox>(w).Single(l => l.Name == "ThumbList").SelectedItem, doc.Pages[7]));
        Assert.Equal((8, 1), (doc.CurrentPage, documents[1].CurrentPage));
    });

    [Fact]
    public void SidePanel_Width_IsLimited_Remembered_AndRestored() => WithWindow((w, documents) =>
    {
        w.Width = 1000;
        Open(w, "Ejemplo.pdf", 3);
        var side = All<TabControl>(Named<TabControl>(w, "Tabs")).Single();
        void Is(double width)
        {
            WpfThread.Pump();
            Assert.InRange(side.ActualWidth, width - 2, width + 1);
        }
        Is(292);
        w.ResizeSidePanel(360, remember: true);
        Is(360);
        Preferences.Reset();
        Assert.Equal(360, Preferences.SidePanelWidth);
        w.ResizeSidePanel(20, remember: false);
        Is(240);
        w.ResizeSidePanel(5000, remember: false);
        WpfThread.Pump();
        Assert.True(Scroller(w).ActualWidth > 390); // siempre queda lugar para leer
        var edge = All<Thumb>(w).Single(t => t.Cursor == Cursors.SizeWE);
        edge.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent });
        Is(292);
        Preferences.Reset();
        Assert.Equal(292, Preferences.SidePanelWidth);
        AppCommands.ToggleSidePanel.Execute(null, w);
        WpfThread.Pump();
        Assert.False(edge.IsVisible);
    });

    [Theory]
    [InlineData("200,150,180", 600, "200,150,180")]   // caben: cada una lo suyo
    [InlineData("400,150,300", 600, "225,150,225")]   // se acortan solo las largas
    [InlineData("300,300,300,300", 400, "100,100,100,100")]
    [InlineData("300,300,300,300", 600, "133,200,133,133", 1)] // la elegida conserva más nombre
    [InlineData("150,400", 400, "150,250", 0)]
    public void Tabs_ShareTheWidth(string natural, double available, string expected, int selected = -1)
    {
        static double[] Parse(string s) => [.. s.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture))];
        Assert.Equal(Parse(expected), TabStripPanel.Share(Parse(natural), available, selected).Select(Math.Floor));
    }

    [Fact]
    public void Tabs_ShowPendingChanges_AndCloseAsking() => WithWindow((w, documents) =>
    {
        for (int i = 1; i <= 4; i++) Open(w, i == 2 ? "Informe anual de la cooperativa con un nombre bastante largo 2026.pdf" : $"Ejemplo {i}.pdf", 1);
        var strip = Named<ListBox>(w, "DocTabStrip");
        ListBoxItem Tab(DocumentViewModel d) => (ListBoxItem)strip.ItemContainerGenerator.ContainerFromItem(d);
        WpfThread.Pump();
        Assert.True(Area(strip, w).Right < w.ActualWidth - 150);

        var changed = documents[1];
        WpfThread.Wait(changed.AddStampAsync(changed.Pages[0], StampKind.Approved, 0.5, 0.2, 0xE0322D));
        WpfThread.Pump();
        var dot = All<System.Windows.Shapes.Ellipse>(Tab(changed)).Single(e => e.Name == "Unsaved");
        var title = All<TextBlock>(Tab(changed)).Single(t => t.Text == changed.Title);
        Assert.True(dot.IsVisible && Area(dot, w).Right <= Area(title, w).Left);
        Assert.False(All<System.Windows.Shapes.Ellipse>(Tab(documents[0])).Single(e => e.Name == "Unsaved").IsVisible);
        Assert.Contains("cambios sin guardar", System.Windows.Automation.AutomationProperties.GetName(Tab(changed)), StringComparison.Ordinal);
        Save(w, "beta3-pestanas");

        // Botón central: cierra esa pestaña sin pasar por ella.
        var first = documents[0];
        var current = Named<TabControl>(w, "Tabs").SelectedItem;
        foreach (var routed in new[] { Mouse.PreviewMouseDownEvent, Mouse.PreviewMouseUpEvent })
        {
            Tab(first)?.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Middle) { RoutedEvent = routed });
        }
        WpfThread.PumpUntil(() => !documents.Contains(first));
        Assert.Same(current, Named<TabControl>(w, "Tabs").SelectedItem);

        // Cancelar detiene el cierre y no se pierde nada; «Cerrar las otras» conserva la elegida.
        int asked = 0;
        var answer = MessageBoxResult.Cancel;
        w.AskBeforeClosing = d => { asked++; Assert.Same(changed, d); return answer; };
        WpfThread.Wait(w.CloseSeveralAsync(keep: null));
        Assert.True(documents.Contains(changed) && changed.HasUnsavedChanges);
        Assert.Equal(1, asked);
        while (documents.Count < 3) Open(w, $"Nuevo {documents.Count}.pdf", 1);
        WpfThread.Wait(w.CloseSeveralAsync(keep: changed));
        Assert.Same(changed, Assert.Single(documents));
        Assert.Equal(1, asked);
        Assert.False(WaitFor(w.CloseDocumentAsync(changed)));
        answer = MessageBoxResult.No;
        WpfThread.Wait(w.CloseSeveralAsync(keep: null));
        Assert.Empty(documents);
        Assert.Contains("Ctrl+O", Named<TextBlock>(w, "StatusText").Text, StringComparison.Ordinal);
    });

    private static bool WaitFor(Task<bool> task)
    {
        WpfThread.Wait(task);
        return task.Result;
    }

    [Fact]
    public void Recent_CanBeSearched_ByNameAndFolder() => WithWindow((w, _) =>
    {
        for (int i = 1; i <= 18; i++) RecentFiles.Add($@"C:\Ejemplos\Clientes\Informe {i}.pdf");
        RecentFiles.Add(@"C:\Ejemplos\Educación\Guía de biología.pdf");
        WpfThread.Pump();
        var search = Named<TextBox>(w, "RecentSearch");
        var list = Named<ItemsControl>(w, "RecentList");
        Assert.Equal(10, list.Items.Count);
        search.Text = "biologia";
        Assert.Equal("Guía de biología.pdf", ((RecentEntry)Assert.Single(list.Items.Cast<object>())).Name);
        search.Text = "EDUCACION guia";
        Assert.Single(list.Items);
        search.Text = "clientes"; // también los que se recuerdan pero no se muestran
        Assert.Equal(18, list.Items.Count);
        search.Text = "zzz";
        Assert.Empty(list.Items);
        Assert.Contains("«zzz»", Named<TextBlock>(w, "RecentEmptyText").Text, StringComparison.Ordinal);
        Assert.DoesNotContain("zzz", File.ReadAllText(RecentFiles.FilePath) + File.ReadAllText(Preferences.FilePath), StringComparison.Ordinal);
        search.Clear();
        Assert.Equal(10, list.Items.Count);
        RecentFiles.SetEnabled(false); // sin recientes no hay nada que buscar
        WpfThread.Pump();
        Assert.Empty(list.Items);
        Assert.False(Named<Grid>(w, "RecentSearchBox").IsVisible);
    });

    /// <summary>La ventana de atajos no se queda atrás: están todos los que tienen los comandos.</summary>
    [Fact]
    public void Shortcuts_ListEveryCommandGesture() => WpfThread.Run(() =>
    {
        L.Use(null);
        var listed = ShortcutsWindow.Groups.SelectMany(g => g.Items).SelectMany(i => i.Keys.Split(" / ")).ToHashSet();
        foreach (var field in typeof(AppCommands).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            foreach (var gesture in ((RoutedUICommand)field.GetValue(null)!).InputGestures.OfType<KeyGesture>().Take(1))
            {
                string key = gesture.Key switch { Key.D0 => "0", Key.D1 => "1", Key.D2 => "2", Key.OemComma => ",", Key.Left => "←", Key.Right => "→", Key.PageUp => "RePág", Key.PageDown => "AvPág", _ => gesture.Key.ToString() };
                string text = (gesture.Modifiers.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (gesture.Modifiers.HasFlag(ModifierKeys.Shift) ? "Mayús+" : "") + (gesture.Modifiers.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") + key;
                Assert.Contains(text, listed);
            }
        }
    });

    /// <summary>Con el alto contraste de Windows mandan sus colores; los textos y bordes contrastan con todos los fondos.</summary>
    [Fact]
    public void HighContrast_UsesTheSystemColors()
    {
        foreach (var (window, text, highlight, on) in new[]
        {
            (Colors.Black, Colors.White, Color.FromRgb(0x1A, 0xEB, 0xFF), Colors.Black), (Colors.White, Colors.Black, Color.FromRgb(0x37, 0, 0x6E), Colors.White),
        })
        {
            var colors = ThorTheme.HighContrast(window, text, highlight, on).ToDictionary(c => c.Key, c => c.Color);
            foreach (string back in new[] { "Thor.Base", "Thor.Surface", "Thor.Canvas", "Thor.Field", "Thor.Hover", "Thor.AccentSoft" })
            {
                foreach (string front in new[] { "Thor.Text", "Thor.SubText", "Thor.Border", "Thor.AccentText" }) Assert.True(Contrast(colors[front], colors[back]) >= 7);
            }
            Assert.True(Contrast(colors["Thor.OnAccent"], colors["Thor.Accent"]) >= 4.5);
        }
    }

    private static double Contrast(Color a, Color b)
    {
        static double Light(Color c)
        {
            static double Channel(byte v) => v / 255.0 is var x && x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
            return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        }
        double l = Light(a), m = Light(b);
        return (Math.Max(l, m) + 0.05) / (Math.Min(l, m) + 0.05);
    }

    /// <summary>
    /// La interfaz a los tamaños y escalas de Windows más comunes. Una pantalla de 1920×1080 al 150 % son 1280×720 unidades
    /// dibujadas a 144 ppp: es lo mismo que hace WPF. Se comprueba que nada importante quede fuera.
    /// </summary>
    [Theory]
    [InlineData(1024, 700, 1.0, false, false)]
    [InlineData(960, 500, 2.0, false, false)]    // Full HD al 200 %, sin la barra de tareas
    [InlineData(1280, 720, 1.5, false, true)]    // Full HD al 150 %
    [InlineData(1536, 816, 1.25, true, false)]   // Full HD al 125 %
    [InlineData(1920, 1040, 2.0, false, true)]   // 4K al 200 %
    [InlineData(1920, 1040, 1.0, true, false)]   // Full HD al 100 %
    [InlineData(1707, 920, 1.5, true, true)]     // 2K al 150 %
    [InlineData(2560, 1400, 1.0, false, false)]  // 2K al 100 % (o 4K al 150 %)
    public void Layout_FitsEveryScreen(int width, int height, double scale, bool english, bool dark) => WpfThread.Run(() =>
    {
        Preferences.Language = english ? AppLanguage.English : AppLanguage.Spanish;
        Preferences.Theme = dark ? AppTheme.Dark : AppTheme.Light;
        Preferences.Accent = dark ? "naranja" : "azul";
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        foreach (string name in new[] { "Contrato de arriendo", "Informe anual 2026", "Manual de usuario", "Presupuesto", "Guía de estudio", "Acta de reunión" })
        {
            // En la compilación los archivos existen de verdad (en Documentos), como los vería quien usa THOR.
            string folder = Path.Combine(Building ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : @"C:\Ejemplos", name.Length % 2 == 0 ? "Trabajo" : "Estudio");
            if (Building) File.WriteAllText(Path.Combine(Directory.CreateDirectory(folder).FullName, name + ".pdf"), "");
            RecentFiles.Add(Path.Combine(folder, name + ".pdf"));
        }
        var window = new MainWindow();
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        var host = new Border { Width = width, Height = height, Child = content, Resources = window.Resources };
        host.SetResourceReference(Border.BackgroundProperty, "Thor.Base");
        host.SetResourceReference(TextElement.ForegroundProperty, "Thor.Text");
        host.CommandBindings.AddRange(window.CommandBindings);
        if (NameScope.GetNameScope(window) is { } scope) NameScope.SetNameScope(host, scope);
        using var source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("vista", width, height) { WindowStyle = unchecked((int)0x80000000) }) { RootVisual = host };
        string suffix = $"{width}x{height}-{scale * 100:0}-{(english ? "en" : "es")}-{(dark ? "oscuro" : "claro")}";
        WpfThread.Pump();
        Thread.Sleep(200);
        WpfThread.Pump();
        Save(host, "beta3-inicio-" + suffix, scale);
        var list = Named<ItemsControl>(window, "RecentList");
        Assert.Equal(width >= 1280 ? 2 : 1, Convert.ToInt32(list.Tag, System.Globalization.CultureInfo.InvariantCulture));
        Inside("RecentSearchBox");

        for (int i = 1; i <= 7; i++)
        {
            string path = Path.Combine(_dir, i == 3 ? "Informe anual de la cooperativa 2026 (versión final).pdf" : $"Ejemplo {i}.pdf");
            if (!File.Exists(path)) EngineMemoryExperiment.WriteIllustrated(path, i == 7 ? 12 : 1, withText: true);
            WpfThread.Wait(window.OpenFileAsync(path));
        }
        var documents = Documents(window);
        var doc = documents[6];
        WpfThread.Wait(documents[2].AddStampAsync(documents[2].Pages[0], StampKind.Approved, 0.5, 0.2, 0xE0322D));
        window.GoToPage(5);
        WpfThread.PumpUntil(() => doc.CurrentPage == 5 && doc.Pages.Where(p => p.IsRealized).All(p => p.Image is not null && !p.IsRendering));
        Thread.Sleep(300);
        window.ShowPageBar();
        Thread.Sleep(200);
        WpfThread.PumpUntil(() => doc.Pages.Where(p => p.IsThumbRealized).All(p => p.Thumb is not null && !p.IsThumbRendering));
        Save(host, "beta3-documento-" + suffix, scale);
        Inside("PagePill");
        Inside("DocumentInfoText");
        Inside("DocTabStrip");
        Assert.True(Area(Named<ListBox>(window, "DocTabStrip"), host).Right < width - 150);
        if (width >= 1900)
        {
            // Con espacio, ningún nombre se recorta.
            foreach (var title in All<TextBlock>(Named<ListBox>(window, "DocTabStrip")).Where(t => t.Text.EndsWith(".pdf", StringComparison.Ordinal)))
            {
                var whole = new TextBlock { Text = title.Text, FontSize = title.FontSize, FontFamily = title.FontFamily, FontWeight = title.FontWeight };
                whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.True(title.ActualWidth >= whole.DesiredSize.Width - 0.5, $"«{title.Text}» recortado: {title.ActualWidth} de {whole.DesiredSize.Width}");
            }
        }
        foreach (var d in documents.ToList()) WpfThread.Wait(d.DisposeAsync().AsTask());

        void Inside(string name)
        {
            var element = Named<FrameworkElement>(window, name);
            var area = Area(element, host);
            Assert.True(element.IsVisible && area.Left >= -0.5 && area.Right <= width + 0.5 && area.Bottom <= height + 0.5, $"{name} queda fuera: {area}");
        }
    });

    [Fact]
    public void ShortcutsWindow_InBothLanguages() => WpfThread.Run(() =>
    {
        foreach (var (language, theme, name) in new[] { (AppLanguage.Spanish, AppTheme.Light, "es-claro"), (AppLanguage.English, AppTheme.Dark, "en-oscuro") })
        {
            Preferences.Language = language;
            Preferences.Theme = theme;
            Localization.Install();
            ThorTheme.Refresh(Application.Current);
            var w = new ShortcutsWindow { ShowActivated = false };
            w.Show();
            WpfThread.Pump();
            var texts = All<TextBlock>(w).Select(t => t.Text).ToList();
            Assert.Contains(language == AppLanguage.English ? "Ctrl+Shift+S" : "Ctrl+Mayús+S", texts);
            if (language == AppLanguage.English) Assert.DoesNotContain(texts, t => t.Any(c => "áéíóúñ".Contains(c)));
            Save(w, "beta3-atajos-" + name);
            w.Close();
        }
    });

    private static void Save(FrameworkElement host, string name, double scale = 1)
    {
        if (scale == 1)
        {
            LookTests.Save(host, name);
            return;
        }
        var bitmap = new RenderTargetBitmap((int)(host.ActualWidth * scale), (int)(host.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(host);
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is not { Length: > 0 } workspace) return;
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
        using var file = File.Create(Path.Combine(workspace, "artifacts", "mediciones", "vistas", name + ".png"));
        encoder.Save(file);
    }
}
