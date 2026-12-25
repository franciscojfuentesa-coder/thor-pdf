using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Reading;
using Xunit;
using Xunit.Abstractions;

namespace ThorPdf.App.Tests;

/// <summary>
/// La beta 1 de la 1.3.7 en la ventana real: volver al lugar exacto, atrás y adelante, búsqueda sin tildes con su lista y
/// desplazamiento suave. Todo con PDF ficticios.
/// </summary>
[Collection("Preferencias")]
public sealed class ReadingPlaceTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-lugar-{Guid.NewGuid():N}");

    public ReadingPlaceTests(ITestOutputHelper output)
    {
        _output = output;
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
            MainWindow.AnimationsAllowed = null;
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

    private static ObservableCollection<DocumentViewModel> Documents(MainWindow w) =>
        (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;

    private string File_(string name, int pages, bool mixed = false, int linkTo = 0)
    {
        string path = Path.Combine(_dir, name);
        if (!File.Exists(path)) SamplePdf.Write(path, pages, mixedSizes: mixed, linkTo: linkTo);
        return path;
    }

    private static DocumentViewModel Open(MainWindow w, string path)
    {
        WpfThread.Wait(w.OpenFileAsync(path));
        var doc = Documents(w).Single(d => d.FilePath == path);
        Assert.True(doc.IsLoaded, doc.Error);
        WpfThread.Pump();
        return doc;
    }

    /// <summary>Abre THOR, hace algo y lo cierra como el usuario: con la «×» de la ventana.</summary>
    private static void Session(Action<MainWindow> test, double width = 1200, double height = 800) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { ShowActivated = false, Width = width, Height = height, AskBeforeClosing = _ => MessageBoxResult.No };
        var documents = Documents(w);
        try
        {
            w.Show();
            WpfThread.Pump();
            test(w);
        }
        finally
        {
            w.Close();
            WpfThread.Pump();
            foreach (var doc in documents.ToList()) WpfThread.Wait(doc.DisposeAsync().AsTask());
            documents.Clear();
        }
    });

    private static void ScrollTo(MainWindow w, DocumentViewModel doc, int page, double top)
    {
        w.GoToPage(page);
        WpfThread.Pump();
        var scroller = Scroller(w);
        scroller.ScrollToVerticalOffset(scroller.VerticalOffset + top * doc.Pages[page - 1].DisplayHeight);
        WpfThread.Pump();
    }

    private static void Same(ReadingPlace expected, ReadingPlace? actual, double pixels = 2)
    {
        Assert.NotNull(actual);
        Assert.True(expected.DistanceTo(actual) * 800 <= pixels, $"Se esperaba {expected} y quedó {actual}.");
        Assert.Equal((expected.Mode, expected.Rotation, expected.Fit), (actual.Mode, actual.Rotation, actual.Fit));
    }

    [Fact]
    public void Place_ComesBack_AfterClosingThor_InAnyWindowSize()
    {
        string a = File_("Con zoom.pdf", 40, mixed: true), b = File_("Libro.pdf", 21), c = File_("Al ancho.pdf", 30);
        ReadingPlace first = null!, second = null!, third = null!;
        Session(w =>
        {
            var doc = Open(w, a);
            doc.SetZoom(1.5);
            WpfThread.Pump();
            ScrollTo(w, doc, 17, 0.43);
            Scroller(w).ScrollToHorizontalOffset(60);
            WpfThread.Pump();
            first = w.CapturePlace(doc)!;
            Assert.Equal((17, 1.5, ZoomFit.None), (first.Page, first.Zoom, first.Fit));
            Assert.InRange(first.Top, 0.35, 0.45);

            var book = Open(w, b);
            Named<ListBox>(w, "ViewModeBox").SelectedIndex = (int)ViewMode.Book;
            WpfThread.Pump();
            w.GoToPage(8);
            WpfThread.Pump();
            second = w.CapturePlace(book)!;
            Assert.Equal((8, (int)ViewMode.Book, ZoomFit.Whole), (second.Page, second.Mode, second.Fit));

            var wide = Open(w, c);
            ScrollTo(w, wide, 9, 0.6);
            third = w.CapturePlace(wide)!;
            Assert.Equal(ZoomFit.Width, third.Fit);
        });

        RecentFiles.Reset(); // como en otro inicio: se lee del archivo
        Session(w =>
        {
            var doc = Open(w, a);
            Same(first, w.CapturePlace(doc));
            Assert.Equal(1.5, doc.Zoom);
            Assert.Equal(17, doc.CurrentPage);
            Assert.Equal(first.Left, w.CapturePlace(doc)!.Left, 0.02);
            var book = Open(w, b);
            Same(second, w.CapturePlace(book), 12);
            Assert.Equal((int)ViewMode.Book, Named<ListBox>(w, "ViewModeBox").SelectedIndex);
            LookTests.Save(w, "lugar-libro-recuperado");
            // En una ventana más angosta, el ajuste al ancho se calcula de nuevo y se sigue en la misma línea.
            var wide = Open(w, c);
            Same(third, w.CapturePlace(wide));
            Assert.True(wide.Zoom < third.Zoom - 0.1);
            var scroller = Scroller(w);
            Assert.True(scroller.ExtentWidth <= scroller.ViewportWidth + 1);
        }, width: 900, height: 600);
    }

    [Fact]
    public void Place_IsOfEachTab_AndDoesNotReloadAnything() => Session(w =>
    {
        var one = Open(w, File_("Uno.pdf", 30, mixed: true));
        ScrollTo(w, one, 12, 0.3);
        var placeOne = w.CapturePlace(one)!;
        var two = Open(w, File_("Dos.pdf", 5));
        Assert.Equal(1, two.CurrentPage);
        two.SetZoom(2);
        ScrollTo(w, two, 3, 0.7);
        var placeTwo = w.CapturePlace(two)!;
        int engine = one.EngineProcessId!.Value;
        var tabs = Named<TabControl>(w, "Tabs");
        for (int i = 0; i < 3; i++)
        {
            tabs.SelectedItem = one;
            WpfThread.Pump();
            Same(placeOne, w.CapturePlace(one));
            Assert.Equal(12, one.CurrentPage);
            tabs.SelectedItem = two;
            WpfThread.Pump();
            Same(placeTwo, w.CapturePlace(two));
        }
        // También al pasar por Inicio.
        tabs.SelectedItem = null;
        WpfThread.Pump();
        tabs.SelectedItem = one;
        WpfThread.Pump();
        Same(placeOne, w.CapturePlace(one));
        Assert.Equal(engine, one.EngineProcessId);
    });

    /// <summary>Saltar a una página y cambiar de pestaña sin esperar: al volver, cada una sigue en la página que se pidió.</summary>
    [Fact]
    public void Place_IsWhereTheJumpWasGoing_WhenTheTabIsLeftBeforeItArrives() => Session(w =>
    {
        var docs = new List<DocumentViewModel>();
        for (int i = 0; i < 6; i++)
        {
            var doc = Open(w, File_($"Salto {i}.pdf", 80, mixed: true));
            docs.Add(doc);
            doc.SetZoom(i % 2 == 0 ? 1.25 : 0.75);
            WpfThread.Pump();
            w.GoToPage(60);
            WpfThread.Pump();
            w.GoToPage(11 + i); // y enseguida se abre el siguiente
        }
        WpfThread.Pump();
        var tabs = Named<TabControl>(w, "Tabs");
        var wrong = new List<string>();
        void Check(string when)
        {
            for (int i = 0; i < docs.Count; i++)
            {
                int left = docs[i].CurrentPage;
                tabs.SelectedItem = docs[i];
                WpfThread.Pump();
                var place = w.CapturePlace(docs[i]);
                if (left != 11 + i || docs[i].CurrentPage != 11 + i || place?.Page != 11 + i) wrong.Add($"{when} {i}: al salir {left}, al volver {docs[i].CurrentPage}, {place}");
            }
        }
        Check("al abrir otro");
        for (int i = 0; i < docs.Count; i++)
        {
            tabs.SelectedItem = docs[i];
            WpfThread.Pump();
            w.GoToPage(70);
            WpfThread.Pump();
            w.GoToPage(11 + i);
            tabs.SelectedItem = docs[(i + 1) % docs.Count];
        }
        WpfThread.Pump();
        Check("al cambiar");
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    });

    [Fact]
    public void Place_RespectsPrivacy_AndChangedFiles()
    {
        string path = File_("Privado.pdf", 20), other = File_("Otro.pdf", 20);
        void Read(string file, int page, int expected) => Session(w =>
        {
            var doc = Open(w, file);
            Assert.Equal(expected, doc.CurrentPage);
            ScrollTo(w, doc, page, 0.2);
        });

        Read(path, 8, expected: 1);
        Read(path, 9, expected: 8);
        Read(other, 5, expected: 1); // independiente del anterior
        // Otro programa lo cambió: la página 9 puede ser cualquier otra cosa.
        SamplePdf.Write(path, 20, i => [$"Otro contenido {i}"]);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-3));
        Read(path, 7, expected: 1);
        Read(path, 7, expected: 7);
        SamplePdf.Write(path, 3);
        Read(path, 2, expected: 1);

        // Quitar de recientes, borrar la lista o no recordar borra también por dónde iba.
        RecentFiles.Remove(other);
        Assert.DoesNotContain("Otro.pdf", File.ReadAllText(RecentFiles.FilePath), StringComparison.Ordinal);
        Read(other, 6, expected: 1);
        RecentFiles.Clear();
        Read(other, 6, expected: 1);
        Assert.Contains("\"place\"", File.ReadAllText(RecentFiles.FilePath), StringComparison.Ordinal);
        RecentFiles.SetEnabled(false);
        Read(other, 6, expected: 1);
        Read(other, 6, expected: 1);
        string saved = File.ReadAllText(RecentFiles.FilePath);
        Assert.DoesNotContain("Otro.pdf", saved, StringComparison.Ordinal);
        Assert.DoesNotContain("\"place\"", saved, StringComparison.Ordinal);

        // Un registro alterado no impide abrir ni lleva a un lugar imposible.
        RecentFiles.SetEnabled(true);
        Read(other, 6, expected: 1);
        string text = File.ReadAllText(RecentFiles.FilePath);
        File.WriteAllText(RecentFiles.FilePath, text.Replace("\"page\": 6", "\"page\": 600000", StringComparison.Ordinal));
        RecentFiles.Reset();
        Read(other, 4, expected: 1);
    }

    [Theory]
    [InlineData(true, 40, 1)]
    [InlineData(false, 40, 1)]
    [InlineData(true, 40, 2)]
    [InlineData(false, 40, 2)]
    public void Repetir_Salto(bool antes, int demora, int semilla) => Session(w =>
    {
        int bad = 0, late = 0, total = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var random = new Random(semilla);
        bool slow = false;
        System.Windows.Threading.DispatcherHookEventHandler hook = (_, e) =>
        {
            if (slow && random.Next(demora > 300 ? 12 : 4) == 0) Thread.Sleep(random.Next(1, demora));
        };
        w.Dispatcher.Hooks.OperationStarted += hook;
        bool was = MainWindow.Antes;
        try
        {
            MainWindow.Antes = antes;
            var doc = Open(w, File_("Enlaces.pdf", 40, linkTo: 25));
            for (int i = 0; i < 400 && clock.Elapsed.TotalSeconds < 140; i++)
            {
                doc.SetZoom(1.25);
                ScrollTo(w, doc, 1, 0.1);
                w.JumpTo(25);
                WpfThread.Pump();
                doc.SetZoom(3);
                WpfThread.Pump();
                for (int k = 0; k < 5; k++) w.HandleNavigationKey(Key.Down, ModifierKeys.None, null);
                WpfThread.Pump();
                w.Travel(false); WpfThread.Pump();
                w.Travel(true); WpfThread.Pump();
                w.Travel(false); WpfThread.Pump();
                int target = i % 2 == 0 ? 40 : random.Next(5, 40);
                MainWindow.Rastro = [];
                slow = true;
                w.JumpTo(target);
                WpfThread.Pump();
                slow = false;
                w.Anota("final");
                int at = doc.CurrentPage;
                var trace = MainWindow.Rastro;
                Thread.Sleep(20);
                WpfThread.Pump();
                w.Anota("despues");
                MainWindow.Rastro = null;
                total++;
                if (at != target) bad++;
                if (doc.CurrentPage != target) late++;
                if (at != target && bad <= 3) DocumentNoticesTests.Report($"SALTO antes={antes} demora={demora} vuelta {i}: a la {target} y quedó en {at} | " + string.Join(" | ", trace));
            }
        }
        finally
        {
            MainWindow.Antes = was;
            w.Dispatcher.Hooks.OperationStarted -= hook;
            DocumentNoticesTests.Report($"SALTO RESUMEN antes={antes} demora={demora}: mal {bad} de {total}, y siguen mal {late}; {clock.ElapsedMilliseconds} ms");
        }
    });

    /// <summary>
    /// En un equipo lento, la vista llegaba antes de que las páginas avisaran que terminaron de cargar, y el número quedaba en una anterior.
    /// Aquí se quita ese aviso, para no depender de la velocidad.
    /// </summary>
    [Theory]
    [InlineData(ViewMode.Continuous)]
    [InlineData(ViewMode.TwoPage)]
    public void CurrentPage_IsTheOneShown_EvenIfItsPagesHaveNotLoadedYet(ViewMode mode) => Session(w =>
    {
        var doc = Open(w, File_("Lento.pdf", 40));
        Named<ListBox>(w, "ViewModeBox").SelectedIndex = (int)mode;
        WpfThread.Pump();
        doc.SetZoom(1.25);
        doc.AutoFitView = false; // como el zoom elegido a mano
        WpfThread.Pump();
        var known = (System.Collections.IDictionary)typeof(MainWindow).GetField("_pageElements", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        foreach (int page in new[] { 39, 7, 25, 1 })
        {
            w.GoToPage(page);
            WpfThread.Pump();
            Assert.Equal(page, doc.CurrentPage);
            known.Clear();
            doc.CurrentPage = page == 25 ? 3 : 25; // la que quedaba anotada mientras la vista pasaba por ahí
            var scroller = Scroller(w);
            scroller.ScrollToVerticalOffset(scroller.VerticalOffset + 3);
            scroller.UpdateLayout();
            Assert.Equal(page, doc.CurrentPage);
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Repetir_Rodar(bool antes) => Session(w =>
    {
        bool was = MainWindow.Antes;
        MainWindow.Antes = antes;
        var doc = Open(w, File_("Largo.pdf", 2000));
        var scroller = Scroller(w);
        for (int i = 0; i < 100; i++) { scroller.ScrollToVerticalOffset(scroller.VerticalOffset + 90); scroller.UpdateLayout(); }
        MainWindow.Ticks = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 1500; i++) { scroller.ScrollToVerticalOffset(scroller.VerticalOffset + 90); scroller.UpdateLayout(); if (i % 10 == 0) WpfThread.Pump(); }
        double each = MainWindow.Ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / 1500, all = clock.Elapsed.TotalMilliseconds / 1500;
        MainWindow.Ticks = 0;
        for (int i = 0; i < 40; i++) { scroller.ScrollToVerticalOffset(i % 2 == 0 ? scroller.ExtentHeight * 0.9 : 0); scroller.UpdateLayout(); WpfThread.Pump(); }
        double far = MainWindow.Ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / 40;
        MainWindow.Antes = was;
        DocumentNoticesTests.Report($"SALTO RODAR antes={antes}: buscar la página {each:0.000} ms por paso, paso completo {all:0.00} ms; de punta a punta de 2000 páginas {far:0.000} ms");
    });

    [Fact]
    public void History_GoesBackAndForward_InEachTab() => Session(w =>
    {
        var doc = Open(w, File_("Enlaces.pdf", 40, linkTo: 25));
        var other = Open(w, File_("Otra.pdf", 10));
        var tabs = Named<TabControl>(w, "Tabs");
        tabs.SelectedItem = doc;
        WpfThread.Pump();
        var back = Named<Button>(w, "PageBarBack");
        Assert.False(back.IsVisible);
        doc.SetZoom(1.25);
        ScrollTo(w, doc, 1, 0.1);
        var start = w.CapturePlace(doc)!;

        // Un enlace de la página.
        WpfThread.PumpUntil(() => doc.Pages[0].Links.Count > 0);
        typeof(MainWindow).GetMethod("OpenLink", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, [doc.Pages[0].Links[0].Link]);
        WpfThread.Pump();
        Assert.Equal(25, doc.CurrentPage);
        Assert.True(back.IsVisible);
        LookTests.Save(w, "historial-botones");
        // La barra crece con los dos botones y sigue entera, también en una ventana angosta.
        foreach (double width in new[] { w.Width, 860 })
        {
            w.Width = width;
            WpfThread.Pump();
            var (pill, area) = (Named<Border>(w, "PagePill"), Named<Grid>(w, "ViewerArea"));
            double from = pill.TransformToAncestor(area).Transform(default).X, needed = ((Panel)pill.Child).Children.Cast<UIElement>().Sum(c => c.DesiredSize.Width);
            Assert.True(from >= 0 && pill.ActualWidth >= needed && from + pill.ActualWidth <= area.ActualWidth + 1, $"{width}: {from} + {pill.ActualWidth} de {area.ActualWidth}, pide {needed}");
        }
        w.Width = 1200;
        WpfThread.Pump();
        doc.SetZoom(3);
        WpfThread.Pump();

        // Leer un poco no se anota.
        for (int i = 0; i < 5; i++) w.HandleNavigationKey(Key.Down, ModifierKeys.None, null);
        w.HandleNavigationKey(Key.Right, ModifierKeys.None, null);
        WpfThread.Pump();
        var before = w.CapturePlace(doc)!;

        AppCommands.Back.Execute(null, w); // Alt+←
        WpfThread.Pump();
        Same(start, w.CapturePlace(doc));
        Assert.Equal(1.25, doc.Zoom);
        Assert.False(AppCommands.Back.CanExecute(null, w));
        Assert.True(w.HandleSideButton(MouseButton.XButton2)); // adelante con el mouse
        WpfThread.Pump();
        Same(before, w.CapturePlace(doc));
        Assert.Equal(3, doc.Zoom);
        Assert.True(w.HandleSideButton(MouseButton.XButton1));
        WpfThread.Pump();
        Same(start, w.CapturePlace(doc));

        // El índice, y las teclas de verdad.
        w.JumpTo(40);
        WpfThread.Pump();
        Assert.Equal(40, doc.CurrentPage);
        var gesture = (KeyGesture)AppCommands.Back.InputGestures[0];
        Assert.Equal((Key.Left, ModifierKeys.Alt), (gesture.Key, gesture.Modifiers));

        // La otra pestaña tiene el suyo.
        tabs.SelectedItem = other;
        WpfThread.Pump();
        Assert.False(AppCommands.Back.CanExecute(null, w));
        Assert.False(back.IsVisible);
        Assert.True(w.HandleSideButton(MouseButton.XButton1));
        Assert.Equal(1, other.CurrentPage);
        tabs.SelectedItem = doc;
        WpfThread.Pump();
        Assert.True(w.Travel(forward: false));
        Same(start, w.CapturePlace(doc));

        // Cambiar de vista después del salto no se deshace con «Atrás».
        w.JumpTo(30);
        WpfThread.Pump();
        Named<ListBox>(w, "ViewModeBox").SelectedIndex = (int)ViewMode.SinglePage;
        WpfThread.Pump();
        Assert.True(w.Travel(forward: false));
        WpfThread.Pump();
        Assert.Equal((ViewMode.SinglePage, 1), (doc.Mode, doc.CurrentPage));
    });

    [Fact]
    public void Search_ListsResults_AndGoesToThem() => Session(w =>
    {
        var doc = Open(w, File_("Buscar.pdf", 60));
        ApplicationCommands.Find.Execute(null, w);
        WpfThread.Pump();
        WpfThread.Wait(doc.SearchAsync("pagina", () => { }));
        Assert.Equal(120, doc.Results.Count); // «Página» y «pagina» en cada una
        Assert.Equal("1 de 120", doc.SearchStatus);
        Assert.Equal("120 coincidencias en 60 páginas", doc.SearchSummary);
        Assert.Equal(doc.Results.Select(r => (r.Page, r.Text, r.Start)).Distinct().Count(), doc.Results.Count);
        Assert.All(doc.Results, (r, i) => Assert.Equal((i, i / 2), (r.Index, r.Page)));
        Assert.Equal(["Página", "pagina"], doc.Results.Take(2).Select(r => r.Match));

        // La lista, en el panel lateral.
        typeof(MainWindow).GetMethod("SearchList_Click", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, [w, new RoutedEventArgs()]);
        WpfThread.Pump();
        var list = All<ListBox>(Named<TabControl>(w, "Tabs")).Single(l => l.Name == "SearchResults");
        Assert.True(list.IsVisible);
        Assert.Same(doc.Results[0], list.SelectedItem);
        int realized = All<ListBoxItem>(list).Count();
        Assert.InRange(realized, 3, 60); // solo los que se ven
        LookTests.Save(w, "busqueda-lista-es-claro");

        w.GoToResult(doc, doc.Results[81]);
        WpfThread.Pump();
        Assert.Equal(41, doc.CurrentPage);
        Assert.Same(doc.Results[81], list.SelectedItem);
        Assert.Equal("82 de 120", doc.SearchStatus);
        WpfThread.PumpUntil(() => doc.Pages[40].Highlights.Count == 2);
        Assert.Equal([false, true], doc.Pages[40].Highlights.Select(h => h.IsCurrent));
        Assert.True(doc.Pages.Count(p => p.Highlights.Count > 0) < 12); // las que no se ven no dibujan nada
        AppCommands.FindNext.Execute(null, w);
        WpfThread.Pump();
        Assert.Equal("83 de 120", doc.SearchStatus);
        Assert.Equal(42, doc.CurrentPage);

        // Exacto: solo las que llevan tilde; y la ñ no es una n.
        doc.MatchAccents = true;
        Assert.False(doc.IsCurrentSearch("pagina"));
        WpfThread.Wait(doc.SearchAsync("página", () => { }));
        Assert.Equal(60, doc.Results.Count);
        doc.MatchAccents = false;
        WpfThread.Wait(doc.SearchAsync("ano", () => { }));
        Assert.Equal("Sin coincidencias", doc.SearchStatus);
        Assert.Empty(doc.Results);
        doc.MatchCase = true;
        WpfThread.Wait(doc.SearchAsync("esta pagina", () => { }));
        Assert.Empty(doc.Results);

        // En inglés, con la lista a la vista.
        doc.MatchCase = false;
        WpfThread.Wait(doc.SearchAsync("año", () => { }));
        Preferences.Language = AppLanguage.English;
        Preferences.Theme = AppTheme.Dark;
        ThorTheme.Refresh(Application.Current);
        w.ApplyLanguage();
        WpfThread.Pump();
        Assert.Equal("60 matches on 60 pages", doc.SearchSummary);
        Assert.Contains("Page 1", All<TextBlock>(list).Select(t => t.Text));
        LookTests.Save(w, "busqueda-lista-en-oscuro");
        doc.ClearSearch();
        Assert.All(doc.Pages, p => Assert.Empty(p.Highlights));
    });

    /// <summary>2.000 páginas: la ventana sigue respondiendo, una búsqueda nueva detiene la anterior y la memoria queda acotada.</summary>
    [Fact]
    public void Search_In2000Pages_IsCancelable_AndDoesNotBlock() => Session(w =>
    {
        string path = Path.Combine(_dir, "Grande.pdf");
        string filler = string.Join(' ', Enumerable.Repeat("texto de relleno para que cada renglon mida", 2));
        SamplePdf.Write(path, 2000, i => [$"Página {i}", .. Enumerable.Repeat(filler, 24), i % 100 == 0 ? "aguja en el pajar" : "nada"]);
        var doc = Open(w, path);
        w.JumpTo(1000);
        WpfThread.Pump();

        GC.Collect();
        long memory = GC.GetTotalMemory(true);
        double longest = 0;
        void Watch(Task task)
        {
            var frame = Stopwatch.StartNew();
            while (!task.IsCompleted)
            {
                frame.Restart();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Input);
                longest = Math.Max(longest, frame.Elapsed.TotalMilliseconds);
                Thread.Sleep(1);
            }
            task.GetAwaiter().GetResult();
        }

        // Una búsqueda enorme, reemplazada por otra a medio camino.
        var old = doc.SearchAsync("e", () => { });
        WpfThread.PumpUntil(() => doc.Results.Count > 500);
        var clock = Stopwatch.StartNew();
        Watch(doc.SearchAsync("aguja", () => { }));
        clock.Stop();
        Assert.True(old.IsCompletedSuccessfully);
        Assert.Equal(20, doc.Results.Count);
        Assert.All(doc.Results, r => Assert.Equal("aguja", r.Match));
        Report($"Buscar en 2.000 páginas: {clock.ElapsedMilliseconds} ms; espera más larga de la ventana: {longest:0} ms");
        Assert.True(longest < 1000, $"La ventana dejó de responder {longest:0} ms.");

        // Detener conserva lo encontrado.
        var stopped = doc.SearchAsync("texto", () => { });
        WpfThread.PumpUntil(() => doc.Results.Count > 200);
        doc.StopSearch();
        int kept = doc.Results.Count;
        WpfThread.Wait(stopped);
        Assert.Equal(kept, doc.Results.Count);
        Assert.False(doc.IsSearching);
        Assert.StartsWith("Búsqueda detenida", doc.SearchSummary, StringComparison.Ordinal);
        Assert.NotNull(doc.NavigateMatch(1));

        // Con muchísimas coincidencias, la lista y la memoria tienen tope.
        clock.Restart();
        Watch(doc.SearchAsync("e", () => { }));
        Assert.Equal(Limits.MaxSearchListed, doc.Results.Count);
        long grown = GC.GetTotalMemory(true) - memory;
        Report($"Más de 100.000 coincidencias: {clock.ElapsedMilliseconds} ms; memoria de la ventana: +{grown / 1048576.0:0.0} MB");
        Assert.True(grown < 40L << 20);
        Assert.Contains("primeras 5000", doc.SearchSummary, StringComparison.Ordinal);
    });

    [Fact]
    public void SmoothScrolling_IsOptional_Arrives_AndRests() => Session(w =>
    {
        var doc = Open(w, File_("Suave.pdf", 40));
        var scroller = Scroller(w);
        WpfThread.PumpUntil(() => doc.Pages[0].Image is not null);
        void Wheel(int delta)
        {
            var host = All<ItemsControl>(Named<TabControl>(w, "Tabs")).Single(i => i.Name == "PagesHost");
            var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent, Source = host };
            scroller.RaiseEvent(preview);
            if (!preview.Handled) scroller.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = Mouse.MouseWheelEvent });
        }

        MainWindow.AnimationsAllowed = () => true;
        Assert.False(Preferences.SmoothScrolling); // apagado si no se pide
        double before = scroller.VerticalOffset;
        Wheel(-120);
        Assert.False(w.IsGliding);
        WpfThread.Pump();
        double notch = scroller.VerticalOffset - before;
        Assert.InRange(notch, 40, 60);

        Preferences.SmoothScrolling = true;
        before = scroller.VerticalOffset;
        Wheel(-120);
        Assert.True(w.IsGliding);
        WpfThread.PumpUntil(() => !w.IsGliding);
        Assert.Equal(before + notch, scroller.VerticalOffset, 1.0); // recorre lo mismo que sin suavizar

        // Muchas muescas seguidas: avanza siempre, sin volver atrás, y se detiene.
        var offsets = new List<double>();
        var frames = new List<double>();
        var clock = Stopwatch.StartNew();
        double last = 0;
        void Frame(object? sender, EventArgs e)
        {
            double now = clock.Elapsed.TotalMilliseconds;
            if (last > 0) frames.Add(now - last);
            last = now;
            offsets.Add(scroller.VerticalOffset);
        }
        before = scroller.VerticalOffset;
        using var self = Process.GetCurrentProcess();
        var cpu = self.TotalProcessorTime;
        CompositionTarget.Rendering += Frame;
        for (int i = 0; i < 30; i++)
        {
            Wheel(-120);
            WpfThread.Pump();
            Thread.Sleep(15);
        }
        WpfThread.PumpUntil(() => !w.IsGliding);
        CompositionTarget.Rendering -= Frame;
        double busy = (self.TotalProcessorTime - cpu).TotalMilliseconds;
        Assert.Equal(before + 30 * notch, scroller.VerticalOffset, 3.0);
        for (int i = 1; i < offsets.Count; i++) Assert.True(offsets[i] >= offsets[i - 1] - 0.01, $"Retrocedió de {offsets[i - 1]} a {offsets[i]}.");
        frames.Sort();
        Report($"Desplazamiento suave: {frames.Count} cuadros; mediana {frames[frames.Count / 2]:0.0} ms, percentil 95 {frames[frames.Count * 95 / 100]:0.0} ms; CPU {busy:0} ms en {clock.ElapsedMilliseconds} ms");

        // Cambiar de sentido, y detenerse en el comienzo.
        Wheel(-1200);
        WpfThread.Pump();
        Wheel(120);
        double turn = scroller.VerticalOffset;
        WpfThread.PumpUntil(() => !w.IsGliding);
        Assert.True(scroller.VerticalOffset < turn);
        w.GoToPage(1);
        Wheel(12000);
        WpfThread.PumpUntil(() => !w.IsGliding);
        Assert.Equal(0, scroller.VerticalOffset, 0.5);
        Wheel(120);
        Assert.False(w.IsGliding); // ya está arriba: no queda nada corriendo

        // Saltar mientras se desliza: gana el salto.
        Wheel(-1200);
        w.GoToPage(20);
        Assert.False(w.IsGliding);
        WpfThread.Pump();
        Assert.Equal(20, doc.CurrentPage);

        // En reposo no usa procesador: se mide después de que terminen las páginas y miniaturas del salto.
        WpfThread.PumpUntil(() => doc.Pages[19].Image is not null);
        clock.Restart();
        WpfThread.PumpUntil(() => clock.ElapsedMilliseconds > 2000);
        self.Refresh();
        cpu = self.TotalProcessorTime;
        clock.Restart();
        while (clock.ElapsedMilliseconds < 1500)
        {
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.SystemIdle);
            Thread.Sleep(50);
        }
        Report($"En reposo con desplazamiento suave: {(self.TotalProcessorTime - cpu).TotalMilliseconds:0} ms de CPU en 1,5 s");

        // Windows con las animaciones apagadas: como siempre.
        MainWindow.AnimationsAllowed = () => false;
        Wheel(-120);
        Assert.False(w.IsGliding);
        WpfThread.Pump();
        Assert.Equal((48.0, 24.0, 300.0), (MainWindow.WheelDistance(-120, 3, 800), MainWindow.WheelDistance(-60, 3, 800), MainWindow.WheelDistance(-120, -1, 300)));
    });

    /// <summary>Una medida: en la salida de la prueba y, en la compilación de GitHub, también en el registro.</summary>
    private void Report(string line)
    {
        _output.WriteLine(line);
        DocumentNoticesTests.Report(line);
    }
}
