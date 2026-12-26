using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Reading;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// La beta 2 de la 1.3.7 en la ventana real: cambiar de lugar las pestañas, volver a abrir las cerradas, el color de una nota y
/// la tarjeta de comentarios en cualquier esquina, tamaño, idioma y tema. Todo con PDF ficticios.
/// </summary>
[Collection("Preferencias")]
public sealed class TabsAndCardsTests : IDisposable
{
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-pestanas-{Guid.NewGuid():N}");

    public TabsAndCardsTests()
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
            ThorTheme.Refresh(Application.Current);
            L.Use(null);
            LiveText.Instance.Refresh();
        });
        Directory.Delete(_dir, recursive: true);
    }

    private static T Named<T>(MainWindow w, string name) where T : class => (T)w.FindName(name);

    private static object? Call(MainWindow w, string method, params object?[] args) =>
        typeof(MainWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, args);

    private static ObservableCollection<DocumentViewModel> Documents(MainWindow w) =>
        (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;

    private static string[] Titles(MainWindow w) => [.. Documents(w).Select(d => Path.GetFileNameWithoutExtension(d.FilePath))];

    private void Session(Action<MainWindow> test, double width = 1200, double height = 800, double minutes = 4) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { ShowActivated = false, Width = width, Height = height, AskBeforeClosing = _ => MessageBoxResult.No };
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
    }, minutes);

    private DocumentViewModel Open(MainWindow w, string name, int pages = 12)
    {
        string path = Path.Combine(_dir, name + ".pdf");
        if (!File.Exists(path)) SamplePdf.Write(path, pages);
        WpfThread.Wait(w.OpenFileAsync(path));
        var doc = Documents(w).Single(d => d.FilePath == path);
        Assert.True(doc.IsLoaded, doc.Error);
        WpfThread.Pump();
        return doc;
    }

    // ------------------------------------------------------------ Pestañas

    [Theory]
    [InlineData(1, -10, 1)] // no llegó a la mitad de la otra
    [InlineData(1, -60, 0)]
    [InlineData(0, 60, 1)]
    [InlineData(0, 160, 1)]
    [InlineData(0, 300, 2)]
    [InlineData(2, -1000, 0)]
    [InlineData(1, 200, 2)] // la última es mucho más ancha: igual se la puede pasar
    public void DropIndex_IsWhereTheEdgeCrossesTheMiddle(int from, double offset, int expected) =>
        Assert.Equal(expected, MainWindow.DropIndex([(0, 100), (100, 100), (200, 380)], from, offset));

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, int dx, int dy, uint data, nuint extra);

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    private const uint LeftDown = 2, LeftUp = 4;

    private static ListBoxItem Tab(MainWindow w, DocumentViewModel doc) => (ListBoxItem)Named<ListBox>(w, "DocTabStrip").ItemContainerGenerator.ContainerFromItem(doc);

    private static void MoveCursor(FrameworkElement over, double x)
    {
        var at = over.PointToScreen(new Point(x, over.ActualHeight / 2));
        Assert.True(SetCursorPos((int)at.X, (int)at.Y));
        WpfThread.Pump();
        Thread.Sleep(30);
        WpfThread.Pump();
    }

    [Fact]
    public void Dragging_ReordersTheTabs_WithoutReloadingAnything() => Session(w =>
    {
        w.Topmost = true; // el mouse de verdad: que nada tape la barra
        var one = Open(w, "Uno");
        var two = Open(w, "Dos");
        var three = Open(w, "Tres");
        WpfThread.Wait(two.AddNoteAsync(two.Pages[0], 0.5, 0.5, "Sin guardar", 0xFFE600));
        var tabs = Named<TabControl>(w, "Tabs");
        tabs.SelectedItem = two;
        WpfThread.Pump();
        two.SetZoom(1.7);
        w.GoToPage(7);
        WpfThread.Pump();
        var place = w.CapturePlace(two)!;
        int[] engines = [.. Documents(w).Select(d => d.EngineProcessId!.Value)];
        var mark = Named<Border>(w, "TabDropMark");
        int elements = Documents(w).Count;

        void Same()
        {
            Assert.Same(two, tabs.SelectedItem);
            Assert.Same(two, Named<ListBox>(w, "DocTabStrip").SelectedItem);
            Assert.True(place.DistanceTo(w.CapturePlace(two)!) < 0.005, $"{place} → {w.CapturePlace(two)}");
            Assert.True(two.HasUnsavedChanges);
            Assert.False(one.HasUnsavedChanges || three.HasUnsavedChanges);
            Assert.Equal(engines.Order(), Documents(w).Select(d => d.EngineProcessId!.Value).Order());
            Assert.Equal(elements, Documents(w).Count);
            Assert.False(mark.IsVisible);
        }

        // Arrastrar «Dos» al principio, con el mouse de verdad.
        long? pressed = null;
        string heard = "no llegó ninguno";
        Named<ListBox>(w, "DocTabStrip").AddHandler(UIElement.MouseLeftButtonDownEvent, new MouseButtonEventHandler((_, e) => heard = $"clic número {e.ClickCount} sobre {e.OriginalSource}"), handledEventsToo: true);
        void Drag(DocumentViewModel doc, double by)
        {
            var tab = Tab(w, doc);
            var strip = Named<ListBox>(w, "DocTabStrip");
            double start = tab.TranslatePoint(new Point(tab.ActualWidth / 3, 0), strip).X;
            MoveCursor(strip, start);
            // Dos clics seguidos en el mismo lugar son un doble clic, que no arrastra: se deja pasar el plazo que tenga puesto Windows.
            // Con el mismo reloj con que Windows anota la hora de cada clic, que avanza de a unos 16 ms: con uno más fino, a veces faltaba un instante.
            while (Environment.TickCount64 - pressed <= GetDoubleClickTime()) Thread.Sleep(10);
            heard = "no llegó ninguno";
            mouse_event(LeftDown, 0, 0, 0, 0);
            pressed = Environment.TickCount64;
            // Windows entrega el clic cuando puede. Si el cursor se mueve antes, el arrastre empieza donde ya está, y no hay ninguno: a veces, con el equipo ocupado, fallaba por eso.
            try { WpfThread.PumpUntil(() => Mouse.Captured == tab); }
            catch (TimeoutException) { throw new TimeoutException($"La pestaña no recibió el clic: {heard}. Debajo del mouse: {Mouse.DirectlyOver}. Lo tiene: {Mouse.Captured}."); }
            foreach (double part in new[] { 0.1, 0.5, 1 }) MoveCursor(strip, start + by * part);
            if (Math.Abs(by) > 10) WpfThread.PumpUntil(() => mark.IsVisible, "No se vio dónde quedaría.");
        }
        void Drop()
        {
            mouse_event(LeftUp, 0, 0, 0, 0);
            WpfThread.PumpUntil(() => Mouse.LeftButton == MouseButtonState.Released && Mouse.Captured is null, "La pestaña no se soltó.");
        }
        Drag(two, -Tab(w, two).ActualWidth);
        bool marked = mark.IsVisible;
        double shifted = Tab(w, two).RenderTransform.Value.OffsetX;
        LookTests.Save(w, "pestana-arrastrada");
        Drop();
        Assert.True(marked, "No se vio dónde quedaría.");
        Assert.True(shifted < -30, $"La pestaña no siguió al mouse ({shifted}).");
        Assert.Equal(["Dos", "Uno", "Tres"], Titles(w));
        Same();
        Assert.Equal(1.0, Tab(w, two).Opacity);
        Assert.True(Tab(w, two).RenderTransform.Value.IsIdentity);

        // Esc a mitad de camino: todo queda igual, y soltar después no mueve nada.
        Drag(two, 400);
        w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(w)!, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        WpfThread.Pump();
        Assert.False(mark.IsVisible);
        Drop();
        Assert.Equal(["Dos", "Uno", "Tres"], Titles(w));
        Same();

        // Un clic con la mano temblorosa solo elige.
        Drag(two, 2);
        Drop();
        Assert.Equal(["Dos", "Uno", "Tres"], Titles(w));
        Same();
    });

    [Fact]
    public void Keyboard_MovesTheTab_AndStopsAtTheEnds() => Session(w =>
    {
        Open(w, "Uno");
        Open(w, "Dos");
        var three = Open(w, "Tres");
        var root = Named<Grid>(w, "RootGrid");
        foreach (var expected in new string[][] { ["Uno", "Tres", "Dos"], ["Tres", "Uno", "Dos"], ["Tres", "Uno", "Dos"] })
        {
            AppCommands.MoveTabLeft.Execute(null, root);
            Assert.Equal(expected, Titles(w));
            Assert.Same(three, Named<TabControl>(w, "Tabs").SelectedItem);
        }
        AppCommands.MoveTabRight.Execute(null, root);
        Assert.Equal(["Uno", "Tres", "Dos"], Titles(w));
        // Las flechas siguen el orden nuevo.
        WpfThread.Pump();
        Assert.Equal(["Uno", "Tres", "Dos"], Named<ListBox>(w, "DocTabStrip").Items.OfType<DocumentViewModel>().Select(d => Path.GetFileNameWithoutExtension(d.FilePath)));
    });

    [Fact]
    public void ClosedTabs_ComeBack_WhereTheyWere_WithoutDiscardedChanges() => Session(w =>
    {
        Open(w, "Uno");
        var two = Open(w, "Dos", 20);
        Open(w, "Tres");
        Named<TabControl>(w, "Tabs").SelectedItem = two;
        WpfThread.Pump();
        two.SetZoom(1.4);
        w.GoToPage(9);
        WpfThread.Pump();
        var place = w.CapturePlace(two)!;
        WpfThread.Wait(two.AddNoteAsync(two.Pages[8], 0.5, 0.5, "Esto se descarta", 0xFFE600));
        Assert.False(AppCommands.ReopenTab.CanExecute(null, Named<Grid>(w, "RootGrid")));
        WpfThread.Wait(w.CloseDocumentAsync(two)); // «No guardar»
        Assert.Equal(["Uno", "Tres"], Titles(w));
        Assert.True(AppCommands.ReopenTab.CanExecute(null, Named<Grid>(w, "RootGrid")));
        WpfThread.Wait(w.ReopenTabAsync());
        WpfThread.Pump();
        Assert.Equal(["Uno", "Dos", "Tres"], Titles(w));
        var again = Documents(w)[1];
        Assert.NotSame(two, again);
        Assert.True(place.DistanceTo(w.CapturePlace(again)!) < 0.01, $"{place} → {w.CapturePlace(again)}");
        Assert.False(again.HasUnsavedChanges);
        var notes = again.Client!.ListPageAnnotationsAsync(8, CancellationToken.None);
        WpfThread.Wait(notes);
        Assert.Empty(notes.Result.Items);

        // Todas: vuelven en orden inverso y quedan como estaban.
        WpfThread.Wait(w.CloseSeveralAsync(keep: null));
        Assert.Empty(Documents(w));
        for (int i = 0; i < 3; i++) WpfThread.Wait(w.ReopenTabAsync());
        Assert.Equal(["Uno", "Dos", "Tres"], Titles(w));
        WpfThread.Wait(w.ReopenTabAsync());
        Assert.Contains("No hay pestañas cerradas", Named<TextBlock>(w, "StatusText").Text, StringComparison.Ordinal);

        // Uno que ya no está: se dice, y se sigue con el anterior.
        WpfThread.Wait(w.CloseDocumentAsync(Documents(w)[0]));
        WpfThread.Wait(w.CloseDocumentAsync(Documents(w)[1]));
        File.Delete(Path.Combine(_dir, "Tres.pdf"));
        WpfThread.Wait(w.ReopenTabAsync());
        Assert.Contains("«Tres.pdf» ya no está", Named<TextBlock>(w, "StatusText").Text, StringComparison.Ordinal);
        WpfThread.Wait(w.ReopenTabAsync());
        Assert.Equal(["Uno", "Dos"], Titles(w));
    });

    [Fact]
    public void ClosedTabs_AreForgotten_WithTheRecentFiles() => Session(w =>
    {
        void Close(string name) { WpfThread.Wait(w.CloseDocumentAsync(Open(w, name))); WpfThread.Pump(); }
        bool Any() => AppCommands.ReopenTab.CanExecute(null, Named<Grid>(w, "RootGrid"));
        Close("Uno");
        Close("Dos");
        RecentFiles.Remove(Path.Combine(_dir, "Dos.pdf"));
        WpfThread.Pump();
        WpfThread.Wait(w.ReopenTabAsync());
        Assert.Equal(["Uno"], Titles(w)); // la que se quitó de los recientes no vuelve
        WpfThread.Wait(w.CloseDocumentAsync(Documents(w)[0]));
        Assert.True(Any());
        RecentFiles.Clear();
        WpfThread.Pump();
        Assert.False(Any());
        RecentFiles.SetEnabled(false);
        Close("Uno");
        Assert.False(Any());
        Assert.DoesNotContain("Uno", File.ReadAllText(RecentFiles.FilePath), StringComparison.Ordinal);
    });

    [Fact]
    public void ClosedTabs_KeepOnlyTheLastTen()
    {
        var tabs = new ClosedTabs();
        for (int i = 0; i < 15; i++) tabs.Add($@"C:\{i}.pdf", i);
        tabs.Add(@"C:\9.PDF", 3); // la misma, cerrada otra vez
        Assert.Equal(ClosedTabs.Max, tabs.Count);
        Assert.Equal((@"C:\9.PDF", 3), tabs.Take(_ => false));
        Assert.Equal(@"C:\12.pdf", tabs.Take(p => p is @"C:\14.pdf" or @"C:\13.pdf")!.Value.Path); // las que ya están abiertas se saltan
        tabs.KeepOnly([@"c:\7.pdf"]);
        Assert.Equal(1, tabs.Count);
    }

    // ------------------------------------------------------------ Notas

    private static AnnotationInfo[] Read(DocumentViewModel doc, int page = 0)
    {
        var list = doc.Client!.ListPageAnnotationsAsync(page, CancellationToken.None);
        WpfThread.Wait(list);
        return list.Result.Items;
    }

    private static Rect Area(FrameworkElement element, Visual from) => element.TransformToAncestor(from).TransformBounds(new Rect(element.RenderSize));

    [Fact]
    public void Color_ChangesFromTheCard_AndCanBeUndoneRedoneAndSaved() => Session(w =>
    {
        var doc = Open(w, "Notas");
        Preferences.NoteAuthor = "Francisca";
        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[0], 0.4, 0.3, "Revisar", 0xFFE600));
        WpfThread.Wait(doc.ReplyAsync(Read(doc)[0], "Ya está"));
        WpfThread.Wait(doc.SetResolvedAsync(Read(doc)[0], true));
        var before = Read(doc);
        WpfThread.Wait(w.OpenNoteAsync(doc, before[0]));
        var button = Named<Button>(w, "NoteColorButton");
        Assert.True(button.IsEnabled && button.IsVisible);
        Assert.Equal("Color de la nota: Amarillo", AutomationProperties.GetName(button));
        Named<TextBox>(w, "NoteText").Text = "Revisar todo"; // lo escrito se aplica antes
        WpfThread.Wait(w.RecolorNoteAsync(0x5AB4FF));
        WpfThread.Pump();
        var after = Read(doc);
        Assert.Equal((0x5AB4FF, "Revisar todo", "Francisca"), (after[0].Rgb, after[0].Contents, after[0].Author));
        Assert.Equal(before[1..], after[1..]); // la respuesta y el estado, intactos
        Assert.True(Named<Border>(w, "NoteCard").IsVisible);
        Assert.Equal("Color de la nota: Azul", AutomationProperties.GetName(button));

        Assert.False(doc.CanRedo);
        WpfThread.Wait(doc.UndoAnnotationAsync());
        Assert.Equal(0xFFE600, Read(doc)[0].Rgb);
        WpfThread.Wait(doc.UndoAnnotationAsync());
        Assert.Equal(before, Read(doc));
        Assert.True(doc.CanRedo);
        var root = Named<Grid>(w, "RootGrid");
        ApplicationCommands.Redo.Execute(null, root);
        WpfThread.PumpUntil(() => Read(doc)[0].Contents == "Revisar todo" && doc.CanRedo); // el pedido terminó del todo
        ApplicationCommands.Redo.Execute(null, root);
        WpfThread.PumpUntil(() => Read(doc)[0].Rgb == 0x5AB4FF);
        Assert.Equal(after, Read(doc)); // con la misma fecha
        Assert.False(doc.CanRedo);
        // Otro cambio después de deshacer: ya no se puede rehacer.
        WpfThread.Wait(doc.UndoAnnotationAsync());
        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[1], 0.5, 0.5, "Otra", 0xFFE600));
        Assert.False(doc.CanRedo);
        WpfThread.Wait(doc.UndoAnnotationAsync());
        Assert.True(doc.CanRedo);
        ApplicationCommands.Redo.Execute(null, root);
        WpfThread.PumpUntil(() => Read(doc, 1).Length == 1);

        var expected = (Read(doc), Read(doc, 1));
        string target = Path.Combine(_dir, "Guardado.pdf");
        w.ChooseTarget = _ => target;
        ApplicationCommands.Save.Execute(null, root);
        WpfThread.PumpUntil(() => File.Exists(target) && !doc.HasUnsavedChanges);
        Assert.False(doc.CanRedo);
        WpfThread.Wait(w.CloseSeveralAsync(keep: null));
        WpfThread.Wait(w.OpenFileAsync(target));
        var again = Documents(w).Single();
        Assert.Equal(expected, (Read(again), Read(again, 1)), (a, b) => a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2));
    });

    /// <summary>
    /// 1920×1080 con la escala de Windows en 100, 125, 150, 175 y 200 %: lo que cabe es la pantalla dividida por la escala. La tarjeta tiene que
    /// quedar entera a la vista, con sus botones, para notas en las cuatro esquinas.
    /// </summary>
    [Theory]
    [InlineData(1.0, false, false)]
    [InlineData(1.25, true, false)]
    [InlineData(1.5, false, true)]
    [InlineData(1.75, true, true)]
    [InlineData(2.0, false, false)]
    [InlineData(2.0, true, true)]
    public void Card_IsAlwaysWholeInView(double windowsScale, bool english, bool dark)
    {
        Preferences.Language = english ? AppLanguage.English : AppLanguage.Spanish;
        Preferences.Theme = dark ? AppTheme.Dark : AppTheme.Light;
        Session(w =>
        {
            (w.Width, w.Height) = (1920 / windowsScale, 1040 / windowsScale);
            WpfThread.Pump();
            var doc = Open(w, "Esquinas");
            foreach (var (x, y) in new[] { (0.01, 0.01), (0.95, 0.01), (0.01, 0.96), (0.95, 0.96) })
            {
                WpfThread.Wait(doc.AddNoteAsync(doc.Pages[0], x, y, string.Concat(Enumerable.Repeat("Una nota larga que ocupa varias líneas. ", 12)), 0xFFE600));
            }
            foreach (var note in Read(doc)) WpfThread.Wait(doc.ReplyAsync(note, "Respuesta"));
            var area = Named<Grid>(w, "ViewerArea");
            foreach (var size in Enum.GetValues<CommentSize>())
            {
                Preferences.CommentSize = size;
                ThorTheme.RefreshCommentSize(Application.Current);
                foreach (var note in Read(doc).Where(a => a.ReplyTo < 0))
                {
                    w.GoToPage(1, note.Bounds.Y);
                    WpfThread.Pump();
                    WpfThread.Wait(w.OpenNoteAsync(doc, note));
                    WpfThread.Pump();
                    Named<TextBox>(w, "NoteText").Text += "!"; // aparecen Aplicar y Cancelar
                    WpfThread.Pump();
                    string where = $"{size}, nota en {note.Bounds.X:0.00}×{note.Bounds.Y:0.00}, {w.ActualWidth:0}×{w.ActualHeight:0}";
                    var card = Named<Border>(w, "NoteCard");
                    var visible = new Rect(area.RenderSize);
                    var box = Area(card, area);
                    Assert.True(visible.Contains(box), $"La tarjeta se sale: {box} en {visible} ({where}).");
                    foreach (string name in new[] { "NoteClose", "NoteWiden", "NoteColorButton", "NoteDelete", "NoteReplyButton", "NoteResolve", "NoteStates", "NoteApply", "NoteCancel" })
                    {
                        var b = Named<Button>(w, name);
                        Assert.True(b.IsVisible, name + " no se ve: " + where);
                        // Entero y sin recortes: el espacio que recibió alcanza para lo que pidió.
                        Assert.True(b.ActualWidth + 0.5 >= b.DesiredSize.Width - b.Margin.Left - b.Margin.Right && box.Contains(Area(b, area)), $"{name} queda cortado: {Area(b, area)} en {box} ({where}).");
                        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(b)) && b.Content is not string, name + " no tiene nombre para el Narrador.");
                    }
                    if (size == CommentSize.Larger && note.Index == 0) LookTests.Save(w, $"tarjeta-{windowsScale * 100:0}-{(english ? "en" : "es")}-{(dark ? "oscuro" : "claro")}");
                    Call(w, "CancelNote");
                }
            }
        });
    }

    [Fact]
    public void Size_ChangesOnlyTheScreen_AndIsRemembered() => Session(w =>
    {
        var doc = Open(w, "Letras");
        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[0], 0.4, 0.3, "Texto de la nota", 0xFFE600));
        var before = Read(doc);
        WpfThread.Wait(w.OpenNoteAsync(doc, before[0]));
        WpfThread.Pump();
        var area = Named<Grid>(w, "ViewerArea");
        double Height() => Area(Named<TextBlock>(w, "NoteTitle"), area).Height;
        double normal = Height(), width = Named<Border>(w, "NoteCard").ActualWidth;
        Preferences.CommentSize = CommentSize.Larger;
        ThorTheme.RefreshCommentSize(Application.Current);
        Call(w, "PlaceNoteCard");
        WpfThread.Pump();
        Assert.Equal(normal * 1.45, Height(), 1.0);
        Assert.Equal(width * 1.45, Named<Border>(w, "NoteCard").ActualWidth, 1.0);
        Named<Button>(w, "NoteWiden").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Preferences.Reset(); // como en otro inicio
        Assert.True(Preferences.NoteCardWide);
        Assert.Equal(CommentSize.Larger, Preferences.CommentSize);
        Assert.Equal(before, Read(doc));
    });
}
