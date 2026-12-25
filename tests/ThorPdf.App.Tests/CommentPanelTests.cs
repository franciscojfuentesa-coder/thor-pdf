using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// La beta 3 de la 1.3.7 en la ventana real: ordenar los comentarios, contar los pendientes de cada página, resolver varios de una vez y
/// dejar de verlos en pantalla, sin que la página ni la lista se muevan solas.
/// </summary>
[Collection("Preferencias")]
public sealed class CommentPanelTests : IDisposable
{
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-panel-{Guid.NewGuid():N}");

    public CommentPanelTests()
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

    private static string Hex(string text) => $"<FEFF{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text))}>";

    private static string Note(int y, string text, string author, string date, string extra = "") =>
        $"<< /Type /Annot /Subtype /Text /Rect [100 {y} 120 {y + 20}] /C [1 0.85 0] /F 28 /Contents {Hex(text)} {(author.Length > 0 ? $"/T {Hex(author)}" : "")} {(date.Length > 0 ? $"/M (D:{date}-03'00')" : "")} {extra} >>";

    /// <summary>
    /// Cuatro páginas. En la 1, «Uno» (con una respuesta) y «Dos» (sin autor ni fecha); en la 2, «Tres» y un campo de formulario; en la 4,
    /// «Cuatro», bloqueada por su autor, y «Cinco», resuelta.
    /// </summary>
    private static byte[] Sample()
    {
        const string Size = "/Parent 2 0 R /MediaBox [0 0 595 842]";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [11 0 R] /DA (/F1 12 Tf 0 g) /DR << /Font << /F1 15 0 R >> >> >> >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R 5 0 R 6 0 R] /Count 4 >>",
            $"<< /Type /Page {Size} /Annots [7 0 R 8 0 R 9 0 R] >>",
            $"<< /Type /Page {Size} /Annots [10 0 R 11 0 R] >>",
            $"<< /Type /Page {Size} >>",
            $"<< /Type /Page {Size} /Annots [12 0 R 13 0 R 14 0 R] >>",
            Note(700, "Uno", "Beatriz Soto", "20260110101500"),
            Note(700, "Respuesta a uno", "Luis", "20260301101500", "/IRT 7 0 R"),
            Note(600, "Dos", "", ""),
            Note(700, "Tres", "carla", "20260301090000"),
            "<< /Type /Annot /Subtype /Widget /Rect [100 400 300 420] /FT /Tx /T (nombre) /V (Ana) /DA (/F1 12 Tf 0 g) /F 4 >>",
            Note(700, "Cuatro", "Álvaro", "20251230120000").Replace("/F 28", "/F 92", StringComparison.Ordinal),
            Note(600, "Cinco", "beatriz soto", "20260201120000"),
            Note(600, "Completado", "Luis", "20260202120000", "/IRT 13 0 R /StateModel (Review) /State (Completed)").Replace("/F 28", "/F 30", StringComparison.Ordinal),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        ];
        using var ms = new MemoryStream();
        void W(string s) => ms.Write(Encoding.Latin1.GetBytes(s));
        W("%PDF-1.7\n");
        var offsets = new List<long>();
        for (int i = 0; i < objects.Length; i++) { offsets.Add(ms.Position); W($"{i + 1} 0 obj\n{objects[i]}\nendobj\n"); }
        long xref = ms.Position;
        W($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (long o in offsets) W($"{o:D10} 00000 n \n");
        W($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    private static T Named<T>(MainWindow w, string name) where T : class => (T)w.FindName(name);

    private static object? Call(MainWindow w, string method, params object?[] args) =>
        typeof(MainWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, args);

    private static ObservableCollection<DocumentViewModel> Documents(MainWindow w) =>
        (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(root); i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var nested in All<T>(child)) yield return nested;
        }
    }

    private void WithSample(Action<MainWindow, DocumentViewModel> test, bool panel = true) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { Width = 1200, Height = 800, AskBeforeClosing = _ => MessageBoxResult.No };
        try
        {
            w.Show();
            WpfThread.Pump();
            string path = Path.Combine(_dir, "Comentarios.pdf");
            File.WriteAllBytes(path, Sample());
            WpfThread.Wait(w.OpenFileAsync(path));
            var doc = Documents(w).Single();
            WpfThread.PumpUntil(() => doc.Pages[0].Image is not null);
            if (panel)
            {
                All<TabItem>(w).Single(t => Equals(t.ToolTip, L.T("Comentarios"))).IsSelected = true;
                WpfThread.PumpUntil(() => doc.Comments.Count > 0);
            }
            test(w, doc);
        }
        finally
        {
            foreach (var doc in Documents(w).ToList()) WpfThread.Wait(doc.DisposeAsync().AsTask());
            Documents(w).Clear();
            w.Close();
            WpfThread.Pump();
        }
    });

    private static T Result<T>(Task<T> task)
    {
        WpfThread.Wait(task);
        return task.Result;
    }

    private static string[] Roots(DocumentViewModel doc) => [.. doc.Comments.Where(c => c.IsRoot).Select(c => c.Text)];

    private static CommentEntry Entry(DocumentViewModel doc, string text) => doc.Comments.Single(c => c.Text == text);

    private static ListBox List(MainWindow w, DocumentViewModel doc) => All<ListBox>(w).Single(l => l.ItemsSource == doc.Comments);

    // ------------------------------------------------------------ Ordenar

    [Fact]
    public void Sorting_KeepsRepliesTogether_AndUnknownsLast() => WithSample((w, doc) =>
    {
        Assert.Equal(["Uno", "Dos", "Tres", "Cuatro", "Cinco"], Roots(doc));
        Assert.Equal(["Página 1 · 2 pendientes", "Página 2 · 1 pendiente", "Página 4 · 1 pendiente"], doc.Comments.Where(c => c.HasGroup).Select(c => c.Group));
        LookTests.Save(w, "panel-por-pagina");
        doc.CommentSort = CommentSort.Newest;
        Assert.Equal(["Tres", "Cinco", "Uno", "Cuatro", "Dos"], Roots(doc));
        Assert.Equal("Respuesta a uno", doc.Comments[doc.Comments.IndexOf(Entry(doc, "Uno")) + 1].Text);
        Assert.DoesNotContain(doc.Comments, c => c.HasGroup);
        doc.CommentSort = CommentSort.Oldest;
        Assert.Equal(["Cuatro", "Uno", "Cinco", "Tres", "Dos"], Roots(doc));
        doc.CommentSort = CommentSort.Author;
        Assert.Equal(["Cuatro", "Uno", "Cinco", "Tres", "Dos"], Roots(doc));
        Assert.Equal(["Álvaro", "Beatriz Soto", "carla", "Sin autor"], doc.Comments.Where(c => c.HasGroup).Select(c => c.Group)); // un grupo por autor, sin mirar mayúsculas
        Assert.Equal("Por autor", doc.CommentSortText);
        Assert.Equal("Por autor", Named2(w, "CommentsSort").Content);

        doc.CommentFilter = CommentFilter.Pending; // orden y filtro a la vez
        Assert.Equal(["Cuatro", "Uno", "Tres", "Dos"], Roots(doc));
        Assert.False(doc.HasUnsavedChanges);
    });

    private static ButtonBase Named2(MainWindow w, string name) => All<ButtonBase>(w).Single(b => b.Name == name);

    // ------------------------------------------------------------ Pendientes por página

    [Fact]
    public void Thumbnails_ShowPendingConversations_AndFollowChanges() => WithSample((w, doc) =>
    {
        var pages = doc.Pages;
        WpfThread.PumpUntil(() => pages.All(p => p.Thumb is not null && p.PendingComments >= 0 && p.PendingKnown && !p.CountingPending), "No se contaron los pendientes.");
        Assert.Equal([2, 1, 0, 1], pages.Select(p => p.PendingComments)); // la respuesta y el estado no cuentan
        Assert.Equal("Página 1 de 4. 2 comentarios pendientes", pages[0].ThumbName);
        Assert.Equal("Página 3 de 4", pages[2].ThumbName);
        LookTests.Save(w, "miniaturas-pendientes");

        var note = Result(doc.Client!.ListPageAnnotationsAsync(1, CancellationToken.None)).Items.Single(a => a.Contents == "Tres");
        WpfThread.Wait(doc.SetResolvedAsync(note, true));
        WpfThread.PumpUntil(() => pages[1].PendingComments == 0);
        WpfThread.Wait(doc.UndoAnnotationAsync());
        WpfThread.PumpUntil(() => pages[1].PendingComments == 1);
        WpfThread.Wait(doc.ReplyAsync(note, "Otra respuesta"));
        WpfThread.PumpUntil(() => pages[1].PendingKnown && !pages[1].CountingPending && pages[1].Thumb is not null);
        Assert.Equal(1, pages[1].PendingComments);
        WpfThread.Wait(doc.SetResolvedAsync(note, true));
        WpfThread.PumpUntil(() => pages[1].PendingComments == 0);
        WpfThread.Wait(doc.SetResolvedAsync(note, false));
        WpfThread.PumpUntil(() => pages[1].PendingComments == 1);
    }, panel: false);

    // ------------------------------------------------------------ Resolver varios

    [Fact]
    public void Several_AreResolvedAtOnce_AndUndoneTogether() => WithSample((w, doc) =>
    {
        w.GoToPage(3);
        WpfThread.Pump();
        var place = w.CapturePlace(doc);
        doc.Choosing = true;
        WpfThread.Pump();
        Assert.False(Named2(w, "ResolveChosen").IsEnabled);
        Assert.Equal("Marque los comentarios que quiera resolver o reabrir. Hay 1 bloqueado por su autor, que no se puede cambiar.", doc.ChosenText);
        doc.ToggleChosen(Entry(doc, "Cuatro")); // bloqueado: no se elige
        doc.ToggleChosen(Entry(doc, "Respuesta a uno"));
        Assert.DoesNotContain(doc.Comments, c => c.Chosen);

        // Con el teclado: la barra espaciadora marca, y el foco y la página se quedan donde están.
        var list = List(w, doc);
        w.Activate();
        list.SelectedItem = Entry(doc, "Tres");
        WpfThread.Pump();
        var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(Entry(doc, "Tres"));
        item.Focus();
        item.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(item)!, 0, Key.Space) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        WpfThread.Pump();
        Assert.True(Entry(doc, "Tres").Chosen);
        Assert.Equal("Resolver (1)", doc.ResolveChosenText);
        Assert.Equal(place, w.CapturePlace(doc));

        doc.ChooseAll();
        Assert.Equal(["Uno", "Dos", "Tres", "Cinco"], doc.Comments.Where(c => c.Chosen).Select(c => c.Text));
        Assert.Equal((3, 1), (doc.ChosenPending, doc.ChosenResolved));
        WpfThread.Pump();
        LookTests.Save(w, "panel-elegir-varios");
        doc.CommentFilter = CommentFilter.Pending; // lo que deja de verse deja de estar elegido
        Assert.Equal((3, 0), (doc.ChosenPending, doc.ChosenResolved));
        doc.CommentFilter = CommentFilter.All;
        Assert.Equal((3, 0), (doc.ChosenPending, doc.ChosenResolved));

        WpfThread.Wait((Task)Call(w, "SetChosenAsync", true)!);
        WpfThread.PumpUntil(() => doc.ResolvedComments == 4);
        Assert.StartsWith("Comentarios resueltos: 3.", Named<TextBlock>(w, "StatusText").Text, StringComparison.Ordinal);
        Assert.False(Entry(doc, "Cuatro").IsResolved);
        Assert.Equal((0, 3), (doc.ChosenPending, doc.ChosenResolved));
        Assert.Equal(place, w.CapturePlace(doc));
        WpfThread.Wait(doc.UndoAnnotationAsync()); // un solo Ctrl+Z
        WpfThread.PumpUntil(() => doc.ResolvedComments == 1);
        Assert.False(doc.CanUndoAnnotation);
        WpfThread.Wait(doc.RedoAnnotationAsync());
        WpfThread.PumpUntil(() => doc.ResolvedComments == 4);
        doc.Choosing = false;
        Assert.DoesNotContain(doc.Comments, c => c.Choosing || c.Chosen);
    });

    // ------------------------------------------------------------ Dejar de verlos

    [Fact]
    public void Hiding_IsOnlyOnScreen_AndEndsWhenAddingOne() => WithSample((w, doc) =>
    {
        byte[] Pixels(int page)
        {
            WpfThread.PumpUntil(() => doc.Pages[page].Image is not null && !doc.Pages[page].IsRendering && doc.Pages[page].RenderedZoom == doc.Zoom);
            var image = (System.Windows.Media.Imaging.BitmapSource)doc.Pages[page].Image!;
            var data = new byte[image.PixelHeight * ((image.PixelWidth * image.Format.BitsPerPixel + 31) / 32 * 4)];
            image.CopyPixels(data, (image.PixelWidth * image.Format.BitsPerPixel + 31) / 32 * 4, 0);
            return data;
        }
        byte[] seen = Pixels(0);
        var button = All<Button>(Named<Panel>(w, "ToolBars")).Single(b => Equals(b.Content, "Ocultar comentarios"));
        Call(w, "HideComments_Click", w, new RoutedEventArgs());
        WpfThread.PumpUntil(() => doc.HideComments && Tool.GetIsActive(button));
        Assert.True(Named<Button>(w, "PageBarComments").IsVisible);
        WpfThread.PumpUntil(() => !Pixels(0).AsSpan().SequenceEqual(seen), "Los comentarios se siguen viendo.");
        LookTests.Save(w, "comentarios-ocultos");
        Assert.Equal(6, doc.Comments.Count); // en la lista siguen
        Assert.False(doc.HasUnsavedChanges);
        WpfThread.PumpUntil(() => doc.PageAnnotations(doc.Pages[0]) is not null);
        Assert.Equal(doc.PageAnnotations(doc.Pages[0])!.Length, doc.HiddenNotes(doc.PageAnnotations(doc.Pages[0])!).Count);
        var fields = Result(doc.Client!.ListFormFieldsAsync(CancellationToken.None));
        Assert.Equal("Ana", Assert.Single(fields.Items).Value);

        // Marcar zonas para ocultar de verdad no los vuelve a mostrar; agregar un comentario, sí.
        var tools = typeof(MainWindow).GetNestedType("AnnotTool", BindingFlags.NonPublic)!;
        Call(w, "SetTool", Enum.Parse(tools, "Redact"));
        Assert.True(doc.HideComments);
        Call(w, "SetTool", Enum.Parse(tools, "Note"));
        WpfThread.Pump();
        Assert.False(doc.HideComments);
        Assert.False(Named<Button>(w, "PageBarComments").IsVisible);
        Call(w, "SetTool", Enum.Parse(tools, "None"));
        WpfThread.PumpUntil(() => Pixels(0).AsSpan().SequenceEqual(seen), "Los comentarios no volvieron igual.");
    });

    // ------------------------------------------------------------ Sin salir del panel

    [Fact]
    public void Resolving_InThePanel_MovesNothing_AndDraftsSurviveTheFilter() => WithSample((w, doc) =>
    {
        w.GoToPage(3);
        WpfThread.Pump();
        var place = w.CapturePlace(doc);
        Call(w, "CommentReply_Click", new Button { Tag = Entry(doc, "Tres") }, new RoutedEventArgs());
        doc.ReplyText = "A medio escribir";
        doc.CommentFilter = CommentFilter.Resolved;
        doc.CommentSort = CommentSort.Author;
        Assert.Equal(("A medio escribir", "Tres"), (doc.ReplyText, doc.ReplyTarget!.Text));
        doc.CommentFilter = CommentFilter.Pending;
        doc.CommentSort = CommentSort.Page;
        Assert.Equal("A medio escribir", doc.ReplyText);
        doc.ReplyTarget = null;

        // El botón de la lista, pulsado con el teclado: el comentario se va con el filtro y el foco pasa al que queda en su lugar.
        w.Activate();
        var list = List(w, doc);
        list.SelectedItem = Entry(doc, "Uno");
        WpfThread.Pump();
        Assert.Equal(place, w.CapturePlace(doc));
        var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(Entry(doc, "Uno"));
        var resolve = All<Button>(item).Single(b => AutomationProperties.GetName(b) == "Marcar como resuelto");
        bool focused = resolve.Focus() && list.IsKeyboardFocusWithin;
        resolve.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, resolve));
        WpfThread.PumpUntil(() => doc.ResolvedComments == 2);
        WpfThread.Pump();
        Assert.Equal(["Dos", "Tres", "Cuatro"], Roots(doc));
        Assert.Equal(place, w.CapturePlace(doc));
        if (focused) Assert.True(list.IsKeyboardFocusWithin, "El foco salió de la lista.");

        // Los bloqueados lo dicen, y sus botones no se pueden pulsar.
        list.ScrollIntoView(Entry(doc, "Cuatro"));
        WpfThread.Pump();
        var locked = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(Entry(doc, "Cuatro"));
        Assert.Contains("Bloqueado", AutomationProperties.GetName(locked), StringComparison.Ordinal);
        Assert.False(All<Button>(locked).Single(b => AutomationProperties.GetName(b) == "Responder").IsEnabled);
    });

    /// <summary>La lista cambia solo lo que cambió: el resto de los elementos es el mismo.</summary>
    [Fact]
    public void TheList_ChangesOnlyWhatChanged()
    {
        static CommentEntry E(int i) => new(new AnnotationInfo(0, i, 1, -1, $"N{i}", new HitRect(0, 0, 0, 0, 0)));
        var list = new CommentList();
        var actions = new List<string>();
        list.CollectionChanged += (_, e) => actions.Add($"{e.Action} {e.NewStartingIndex} {e.OldStartingIndex}");
        CommentEntry[] first = [.. Enumerable.Range(0, 10).Select(E)];
        list.Show(first);
        list.Show([.. first]);
        Assert.Equal(["Reset -1 -1"], actions);
        actions.Clear();
        CommentEntry[] changed = [.. first];
        changed[4] = changed[4] with { IsResolved = true };
        list.Show(changed);
        Assert.Equal(["Replace 4 4"], actions);
        actions.Clear();
        CommentEntry[] fewer = [.. changed.Where((_, i) => i is not (2 or 3))], more = [E(20), .. fewer, E(21)];
        list.Show(fewer);
        Assert.Equal(["Remove -1 2", "Remove -1 2"], actions);
        Assert.Equal(fewer, list);
        list.Show(more);
        Assert.Equal(more, list);
        list.Show([]);
        Assert.Empty(list);
        actions.Clear();
        list.Show(first);
        list.Forget();
        list.Show(first);
        Assert.Equal(["Reset -1 -1", "Reset -1 -1"], actions);
    }
}
