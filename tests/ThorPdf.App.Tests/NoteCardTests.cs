using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ThorPdf.App;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// La beta 4 de la 1.3.1 en la ventana real: abrir una nota con un clic o desde el panel, cambiarla, moverla, eliminarla y
/// recuperarla; buscar y filtrar comentarios; y que ninguna forma de guardar pierda algo sin decirlo.
/// </summary>
[Collection("Preferencias")]
public sealed class NoteCardTests : IDisposable
{
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-notas-{Guid.NewGuid():N}");

    public NoteCardTests()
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

    // ------------------------------------------------------------ Documento de prueba

    private const string LongText = "Revisar el cuadro de la página siguiente: los totales no coinciden con el informe anterior. ";

    private static string Annot(string subtype, string rect, string extra) => $"<< /Type /Annot /Subtype /{subtype} /Rect [{rect}] {extra} >>";

    private static string Hex(string text) => $"<FEFF{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text))}>";

    /// <summary>Dos páginas con notas como las que dejan Acrobat y otros lectores, y un formulario.</summary>
    private static byte[] Sample()
    {
        string content = "BT /F1 24 Tf 60 770 Td (Informe de ejemplo) Tj ET BT /F1 12 Tf 60 730 Td 18 TL " +
                         string.Concat(Enumerable.Repeat("(Texto de relleno para mostrar una nota junto a un parrafo.) Tj T* ", 18)) + "ET";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [14 0 R] /DA (/F1 0 Tf 0 g) /DR << /Font << /F1 5 0 R >> >> >> >>",
            "<< /Type /Pages /Kids [3 0 R 13 0 R] /Count 2 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R /Annots [6 0 R 7 0 R 8 0 R 9 0 R 10 0 R 11 0 R 12 0 R 14 0 R] >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            Annot("Text", "150 660 170 680", $"/Contents {Hex("Comprobar esta cifra con contabilidad antes de enviar el informe.")} /T {Hex("Ana Pérez")} /M (D:20260112101500-03'00') /C [1 0.85 0] /F 28 /RC (<body><p><b>Comprobar</b></p></body>)"),
            Annot("Popup", "400 600 580 700", "/Parent 6 0 R"),
            Annot("Text", "150 660 170 680", $"/Contents {Hex("Ya la comprobé: es correcta.")} /T (Luis Soto) /IRT 6 0 R /M (D:20260113090000-03'00') /F 30"),
            Annot("Text", "150 660 170 680", "/Contents (Completado) /T (Luis Soto) /IRT 6 0 R /StateModel (Review) /State (Completed) /M (D:20260113090100-03'00') /F 30"),
            Annot("Text", "300 560 320 580", $"/Contents {Hex(string.Concat(Enumerable.Repeat(LongText, 12)))} /T {Hex("Ana Pérez")} /M (D:20260114120000-03'00') /C [0.4 0.8 1] /F 28"),
            Annot("Highlight", "60 605 330 622", $"/QuadPoints [60 622 330 622 60 605 330 605] /C [0.6 0.9 0.4] /Contents {Hex("¿Falta una frase aquí?")} /T (Carla) /M (D:20260115120000-03'00') /F 4"),
            Annot("Text", "60 480 80 500", "/Contents (Nota bloqueada por su autor) /T (Revisor) /F 732 /C [1 0.4 0.4]"),
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>",
            Annot("Widget", "60 380 300 400", "/FT /Tx /T (nombre) /V (Valor original) /DA (/F1 12 Tf 0 g) /P 3 0 R /F 4"),
        ];
        return Raw(objects);
    }

    private static byte[] Raw(string[] objects)
    {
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

    // ------------------------------------------------------------ Ventana

    private static ObservableCollection<DocumentViewModel> Documents(MainWindow w) =>
        (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;

    private static object? Call(MainWindow w, string method, params object?[] args) =>
        typeof(MainWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, args);

    private static T Named<T>(MainWindow w, string name) where T : class => (T)w.FindName(name);

    private void WithSample(Action<MainWindow, DocumentViewModel> test, byte[]? pdf = null, double minutes = 3) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { ShowActivated = false, Width = 1280, Height = 860 };
        try
        {
            w.Show();
            (w.Width, w.Height) = (1280, 860); // el tamaño de estas pruebas, aunque no quepa en la pantalla de la compilación
            w.Top = (SystemParameters.WorkArea.Height - w.Height) / 2;
            WpfThread.Pump();
            string path = Path.Combine(_dir, "Informe.pdf");
            File.WriteAllBytes(path, pdf ?? Sample());
            WpfThread.Wait(w.OpenFileAsync(path));
            var doc = Documents(w).Single();
            WpfThread.PumpUntil(() => doc.Pages[0].Image is not null);
            test(w, doc);
        }
        finally
        {
            foreach (var doc in Documents(w).ToList()) WpfThread.Wait(doc.DisposeAsync().AsTask());
            Documents(w).Clear();
            w.Close();
            WpfThread.Pump();
        }
    }, minutes);

    private static AnnotationInfo[] Read(DocumentViewModel doc, int page = 0)
    {
        var list = doc.Client!.ListPageAnnotationsAsync(page, CancellationToken.None);
        WpfThread.Wait(list);
        return list.Result.Items;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    private static Border Card(MainWindow w) => Named<Border>(w, "NoteCard");

    private static TextBox Text(MainWindow w) => Named<TextBox>(w, "NoteText");

    private static Point _lastPress;

    /// <summary>Lo que hace el ratón sobre una nota de la página: apretar en su centro, moverse y soltar.</summary>
    private static void Mouse(MainWindow w, DocumentViewModel doc, int index, Vector drag)
    {
        var page = doc.Pages[0];
        var element = ((Dictionary<PageViewModel, FrameworkElement>)typeof(MainWindow).GetField("_pageElements", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!)[page];
        WpfThread.PumpUntil(() => doc.PageAnnotations(page) is not null);
        var info = doc.PageAnnotations(page)!.Single(a => a.Index == index);
        var (u, v) = (info.Bounds.X + info.Bounds.Width / 2, info.Bounds.Y + info.Bounds.Height / 2);
        if (doc.Rotation == 1) (u, v) = (1 - v, u);
        var at = new Point(u * element.ActualWidth, v * element.ActualHeight);
        Assert.Equal(info, Call(w, "NoteAt", doc, page, element, at));
        // Al tomar el ratón, WPF avisa dónde está el cursor de verdad: que esté ahí.
        var screen = element.PointToScreen(at);
        Assert.True(SetCursorPos((int)screen.X, (int)screen.Y));
        WpfThread.Pump();
        _lastPress = element.TransformToAncestor(w).Transform(at);
        Call(w, "MoveStart", doc, page, element, info, at, false);
        Call(w, "MoveDrag", at + drag / 2);
        Call(w, "MoveDrag", at + drag);
        Call(w, "MoveEnd", at + drag);
        WpfThread.Pump();
    }

    private static void Click(MainWindow w, DocumentViewModel doc, int index)
    {
        Mouse(w, doc, index, new Vector(1, 1)); // con un temblor de la mano
        // Con otra nota abierta y texto sin aplicar, la tarjeta ya está a la vista mientras se guarda ese cambio: se espera a que muestre la pedida.
        var shown = typeof(MainWindow).GetField("_note", BindingFlags.NonPublic | BindingFlags.Instance)!;
        WpfThread.PumpUntil(() => Card(w).IsVisible && (shown.GetValue(w) as AnnotationInfo)?.Index == index, "La tarjeta no se abrió.");
    }

    private static void Press(MainWindow w, string button)
    {
        var b = Named<Button>(w, button);
        Assert.True(b.IsEnabled && b.IsVisible, $"«{button}» no se puede pulsar.");
        b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, b));
        WpfThread.Pump();
    }

    private static void PressKey(UIElement target, Key key)
    {
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        WpfThread.Pump();
    }

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(root); i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var nested in All<T>(child)) yield return nested;
        }
    }

    private static void OpenComments(MainWindow w, DocumentViewModel doc)
    {
        var tab = All<TabItem>(w).Single(t => Equals(t.ToolTip, L.T("Comentarios")));
        tab.IsSelected = true;
        WpfThread.PumpUntil(() => doc.Comments.Count > 0);
    }

    // ------------------------------------------------------------ Notas

    [Fact]
    public void Clicking_OpensTheWholeNote_AndDraggingMovesIt() => WithSample((w, doc) =>
    {
        var before = Read(doc);
        Click(w, doc, 4);
        Assert.Equal(string.Concat(Enumerable.Repeat(LongText, 12)), Text(w).Text); // más de 1.000 caracteres, entera
        Assert.Contains("Ana Pérez", Named<TextBlock>(w, "NoteByline").Text, StringComparison.Ordinal);
        Assert.False(Named<Button>(w, "NoteApply").IsEnabled); // sin cambios
        // Junto a su nota y entera dentro del visor.
        var card = Card(w).TransformToAncestor(w).TransformBounds(new Rect(Card(w).RenderSize));
        var area = Named<Grid>(w, "ViewerArea");
        Assert.True(area.TransformToAncestor(w).TransformBounds(new Rect(area.RenderSize)).Contains(card));
        var icon = _lastPress;
        Assert.InRange(icon.Y, card.Top - 1, card.Bottom + 1);
        Assert.InRange(Math.Min(Math.Abs(card.Left - icon.X), Math.Abs(card.Right - icon.X)), 5, 45);
        Assert.False(doc.HasUnsavedChanges);
        PressKey(Text(w), Key.Escape);
        Assert.False(Card(w).IsVisible);
        Assert.Equal(before, Read(doc));

        Mouse(w, doc, 4, new Vector(60, 40));
        WpfThread.PumpUntil(() => doc.HasUnsavedChanges);
        Assert.False(Card(w).IsVisible);
        var moved = Read(doc)[3];
        Assert.True(moved.Bounds.X > before[3].Bounds.X + 0.02f);
        Assert.Equal(before[3], moved with { Bounds = before[3].Bounds }); // solo cambió de lugar

        // Bloqueada: se abre para leerla, pero no se mueve, ni se cambia, ni se elimina.
        Click(w, doc, 6);
        Assert.True(Text(w).IsReadOnly);
        Assert.Contains("bloqueó", Named<TextBlock>(w, "NoteNotice").Text, StringComparison.Ordinal);
        Assert.False(Named<Button>(w, "NoteDelete").IsEnabled);
        Assert.False(Named<Button>(w, "NoteApply").IsVisible);
        Press(w, "NoteClose");
        Mouse(w, doc, 6, new Vector(60, 40));
        Assert.Equal(before[5], Read(doc)[5]);

        // Con la vista girada también se abre.
        doc.Rotate(1);
        WpfThread.Pump();
        Click(w, doc, 0);
        Assert.Equal(before[0].Contents, Text(w).Text);
    });

    [Fact]
    public void Editing_Applies_Cancels_Undoes_AndSurvivesReopening() => WithSample((w, doc) =>
    {
        var before = Read(doc);
        Click(w, doc, 0);
        Assert.Contains("formato", Named<TextBlock>(w, "NoteNotice").Text, StringComparison.Ordinal); // avisa antes de perder las negritas
        Assert.Contains("Completado", Named<TextBlock>(w, "NoteState").Text, StringComparison.Ordinal);
        Assert.Contains(All<TextBlock>(Card(w)), t => t.IsVisible && t.Text == "Ya la comprobé: es correcta.");
        Text(w).Text = "Esto se descarta";
        Press(w, "NoteCancel");
        Assert.Equal(before, Read(doc));

        Click(w, doc, 0);
        Text(w).Text = "Texto cambiado: ñ";
        Press(w, "NoteApply");
        WpfThread.PumpUntil(() => !Card(w).IsVisible);
        var after = Read(doc);
        Assert.Equal(before[0] with { Contents = "Texto cambiado: ñ", HasFormat = false }, after[0] with { Modified = before[0].Modified });
        Assert.True(DateTimeOffset.Now - PdfDate.Parse(after[0].Modified) < TimeSpan.FromMinutes(5));
        Assert.Equal(before[1..], after[1..]);
        WpfThread.Wait(doc.UndoAnnotationAsync());
        Assert.Equal(before, Read(doc));
        Assert.False(doc.HasUnsavedChanges);

        // Salir de la tarjeta por otro lado (aquí, abrir otra nota) aplica lo escrito.
        Click(w, doc, 0);
        Text(w).Text = "Aplicado al salir";
        Click(w, doc, 4);
        Assert.Equal("Aplicado al salir", Read(doc)[0].Contents);
        // Y guardar también, aunque la tarjeta siga abierta.
        Text(w).Text = "Aplicado al guardar";
        string target = Path.Combine(_dir, "Guardado.pdf");
        w.ChooseTarget = _ => target;
        ApplicationCommands.Save.Execute(null, Named<Grid>(w, "RootGrid"));
        WpfThread.PumpUntil(() => File.Exists(target) && !doc.HasUnsavedChanges);
        Assert.False(Card(w).IsVisible);
        var saved = Read(doc);
        Assert.Equal(["Aplicado al salir", "Aplicado al guardar"], new[] { saved[0].Contents, saved[3].Contents });

        // Otro motor, desde el disco: lo mismo.
        WpfThread.Wait(w.OpenFileAsync(target));
        Assert.Equal(saved, Read(Documents(w).Single(d => d.FilePath == target)));
    });

    [Fact]
    public void Deleting_CanBeUndone_AndACrashLosesNothing() => WithSample((w, doc) =>
    {
        var before = Read(doc);
        Click(w, doc, 0);
        int? asked = null;
        w.AskDeleteThread = replies => { asked = replies; return replies == 1 && doc.HasUnsavedChanges; }; // la primera vez, no
        Press(w, "NoteDelete");
        Assert.Equal(1, asked);
        Assert.Equal(before, Read(doc));
        w.AskDeleteThread = _ => true;
        Press(w, "NoteDelete");
        WpfThread.PumpUntil(() => doc.HasUnsavedChanges);
        Assert.Equal([4, 5, 6], Read(doc).Select(a => a.Index)); // con su respuesta y su estado
        WpfThread.Wait(doc.UndoAnnotationAsync());
        Assert.Equal(before, Read(doc));

        // Cambios de todo tipo, una copia guardada en medio (que quita de verdad lo eliminado) y más cambios.
        WpfThread.Wait(doc.DeleteCommentAsync(before[0]));
        string copy = Path.Combine(_dir, "Copia.pdf");
        w.ChooseTarget = _ => copy;
        WpfThread.Wait(w.SaveCopyAsync(doc));
        WpfThread.Pump();
        Assert.True(doc.HasUnsavedChanges);
        Assert.False(doc.CanUndoAnnotation);
        var now = Read(doc);
        Assert.Equal([0, 1, 2], now.Select(a => a.Index));
        WpfThread.Wait(doc.EditCommentAsync(now[0], "Después de la copia"));
        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[1], 0.5, 0.5, "Nota en la 2", 0xFFE600));
        WpfThread.Wait(doc.DeleteCommentAsync(now[1]));
        var expected = (Read(doc), Read(doc, 1));

        // El motor cae con otra nota a medio escribir: se reabre con todo y lo escrito sigue en la tarjeta.
        Click(w, doc, 0);
        Text(w).Text = "Escrito durante la caída";
        using (var engine = Process.GetProcessById(doc.EngineProcessId!.Value)) { engine.Kill(); engine.WaitForExit(); }
        Press(w, "NoteApply");
        WpfThread.PumpUntil(() => doc.EngineStopped);
        Assert.True(Card(w).IsVisible);
        Assert.Equal("Escrito durante la caída", Text(w).Text);
        WpfThread.Wait(w.ReopenDocumentAsync(doc));
        WpfThread.Pump();
        Assert.Equal(expected.Item1, Read(doc));
        Assert.Equal(expected.Item2, Read(doc, 1));
        Assert.True(Card(w).IsVisible);
        Press(w, "NoteApply");
        WpfThread.PumpUntil(() => !Card(w).IsVisible);
        Assert.Equal("Escrito durante la caída", Read(doc)[0].Contents);
    });

    [Fact]
    public void NewNotes_CarryTheNameOnlyIfItWasGiven() => WithSample((w, doc) =>
    {
        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[1], 0.2, 0.2, "Sin nombre", 0xFFE600));
        Preferences.NoteAuthor = "  Francisca\n Rojas ";
        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[1], 0.4, 0.4, "Con nombre", 0xFFE600));
        Assert.Equal(["", "Francisca Rojas"], Read(doc, 1).Select(a => a.Author));
        Assert.All(Read(doc, 1), a => Assert.NotNull(PdfDate.Parse(a.Created)));
        Preferences.Reset();
        Assert.Equal("Francisca Rojas", Preferences.NoteAuthor); // guardado en este equipo
    });

    [Fact]
    public void ThePanel_SearchesFiltersAndOpens() => WithSample((w, doc) =>
    {
        OpenComments(w, doc);
        Assert.Equal("4 comentarios.", doc.CommentsStatus);
        Assert.Equal(["Nota", "Respuesta", "Nota", "Resaltado", "Nota"], doc.Comments.Select(c => c.Kind));
        Assert.Equal("Completado", doc.Comments[0].StatusText);
        doc.CommentFilter = CommentFilter.Resolved;
        Assert.Equal([0, 2], doc.Comments.Select(c => c.Info.Index));
        doc.CommentFilter = CommentFilter.Pending;
        Assert.Equal([4, 5, 6], doc.Comments.Select(c => c.Info.Index));
        Assert.Equal("Se muestran 3 de 4 comentarios.", doc.CommentsStatus);
        doc.CommentFilter = CommentFilter.All;
        doc.CommentQuery = "COMPROBE"; // sin tilde ni mayúsculas, y dentro de una respuesta
        WpfThread.PumpUntil(() => doc.Comments.Count == 2);
        doc.CommentQuery = "nada de esto";
        WpfThread.PumpUntil(() => doc.Comments.Count == 0);
        Assert.Contains("Ningún comentario", doc.CommentsStatus, StringComparison.Ordinal);
        doc.CommentQuery = "";
        WpfThread.PumpUntil(() => doc.Comments.Count == 5);

        // Abrir desde el panel: también el comentario de un resaltado.
        var list = All<ListBox>(w).Single(l => l.ItemsSource == doc.Comments);
        list.SelectedItem = doc.Comments[3];
        PressKey(list, Key.Enter);
        WpfThread.PumpUntil(() => Card(w).IsVisible);
        Assert.Equal("¿Falta una frase aquí?", Text(w).Text);
        Text(w).Text = "Ya no falta";
        Press(w, "NoteApply");
        WpfThread.PumpUntil(() => doc.Comments.Any(c => c.Text == "Ya no falta")); // la lista se pone al día sola
        list.SelectedItem = doc.Comments[3];
        PressKey(list, Key.Delete);
        WpfThread.PumpUntil(() => doc.Comments.Count == 4);
    });

    // ------------------------------------------------------------ Conversaciones

    [Fact]
    public void ReplyingAndResolving_FromTheCard() => WithSample((w, doc) =>
    {
        Preferences.NoteAuthor = "Francisca";
        OpenComments(w, doc);
        Click(w, doc, 4);
        Assert.False(Named<StackPanel>(w, "NoteReplyBox").IsVisible);
        Press(w, "NoteReplyButton");
        Assert.True(Named<StackPanel>(w, "NoteReplyBox").IsVisible);
        Assert.False(Named<DockPanel>(w, "NotePendingBar").IsVisible); // todavía no hay nada que aplicar
        Named<TextBox>(w, "NoteReply").Text = "Los revisé: coinciden.";
        Assert.Equal("Responder", Named<Button>(w, "NoteApply").Content);
        // Resolver aplica antes la respuesta escrita, y no cierra la tarjeta.
        Press(w, "NoteResolve");
        WpfThread.PumpUntil(() => Equals(Named<Button>(w, "NoteResolve").Content, "Reabrir"));
        Assert.True(Card(w).IsVisible);
        Assert.Contains("Completado por Francisca", Named<TextBlock>(w, "NoteState").Text, StringComparison.Ordinal);
        Assert.True(Named<TextBlock>(w, "NoteStateTick").IsVisible);
        Assert.Contains(All<TextBlock>(Card(w)), t => t.IsVisible && t.Text == "Los revisé: coinciden.");
        WpfThread.PumpUntil(() => doc.ResolvedComments == 2);
        Assert.Equal((4, 2, 2), (doc.AllComments, doc.PendingComments, doc.ResolvedComments));
        Press(w, "NoteResolve");
        WpfThread.PumpUntil(() => Equals(Named<Button>(w, "NoteResolve").Content, "Resolver"));
        Assert.Contains("Reabierto por Francisca", Named<TextBlock>(w, "NoteState").Text, StringComparison.Ordinal);
        Press(w, "NoteHistoryButton");
        Assert.Equal(["Completado", "Reabierto"], Named<ItemsControl>(w, "NoteHistory").Items.Cast<string>().Select(h => h.Split(" · ")[0]));
        Assert.All(Named<ItemsControl>(w, "NoteHistory").Items.Cast<string>(), h => Assert.Equal(3, h.Split(" · ").Length)); // estado, autor y fecha

        // Cerrar no cambia el estado.
        int changes = doc.Changes.Steps.Length;
        Press(w, "NoteClose");
        Assert.False(Card(w).IsVisible);
        Assert.Equal(changes, doc.Changes.Steps.Length);

        // Cambiar y eliminar la respuesta, y deshacer todo hasta el principio.
        Click(w, doc, 4);
        var reply = Named<ItemsControl>(w, "NoteReplies").Items.Cast<CommentEntry>().Single();
        Assert.True(reply.CanEdit && reply.CanDelete);
        Call(w, "ReplyEdit_Click", new Button { Tag = reply }, new RoutedEventArgs());
        WpfThread.PumpUntil(() => Text(w).Text == "Los revisé: coinciden.");
        Text(w).Text = "Los revisé dos veces: coinciden.";
        Press(w, "NoteBack");
        WpfThread.PumpUntil(() => Text(w).Text.StartsWith("Revisar el cuadro", StringComparison.Ordinal));
        reply = Named<ItemsControl>(w, "NoteReplies").Items.Cast<CommentEntry>().Single();
        Assert.Equal(("Los revisé dos veces: coinciden.", "Francisca"), (reply.Info.Contents, reply.Info.Author));
        Call(w, "ReplyDelete_Click", new Button { Tag = reply }, new RoutedEventArgs());
        WpfThread.PumpUntil(() => !Named<StackPanel>(w, "NoteRepliesBox").IsVisible);
        Assert.True(Card(w).IsVisible);
        while (doc.CanUndoAnnotation) WpfThread.Wait(doc.UndoAnnotationAsync());
        Assert.False(doc.HasUnsavedChanges);
        Assert.Equal([0, 2, 3, 4, 5, 6], Read(doc).Select(a => a.Index));
    });

    [Fact]
    public void EveryState_CanBeChosen_FromTheCardAndThePanel() => WithSample((w, doc) =>
    {
        Preferences.NoteAuthor = "Francisca";
        OpenComments(w, doc);
        Click(w, doc, 4);
        void Choose(string state)
        {
            ContextMenu? menu = null;
            var button = Named<Button>(w, "NoteStates");
            Assert.True(button.IsVisible && button.IsEnabled);
            var entry = CommentThread.Build(Read(doc)).Single(t => t.Root.Info.Index == 4).Root;
            Press(w, "NoteStates");
            WpfThread.PumpUntil(() => (menu = PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>()
                .Select(h => h.RootVisual).OfType<FrameworkElement>().SelectMany(All<ContextMenu>).FirstOrDefault(m => m.IsOpen && m.PlacementTarget == button)) is not null);
            Assert.Equal(["Completado", "Aceptado", "Rechazado", "Cancelado"], menu!.Items.OfType<MenuItem>().Take(4).Select(i => (string)i.Header));
            Assert.Equal(entry.HasStatus && entry.Status!.State != "None", menu.Items.OfType<MenuItem>().Any(i => (string)i.Tag == "None"));
            menu.Items.OfType<MenuItem>().Single(i => (string)i.Tag == state).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
        }
        foreach (var (state, text, resolved) in new[] { ("Rejected", "Rechazado", true), ("Accepted", "Aceptado", false), ("Cancelled", "Cancelado", true), ("None", "Reabierto", false), ("Cancelled", "Cancelado", true) })
        {
            Choose(state);
            WpfThread.PumpUntil(() => Named<TextBlock>(w, "NoteState").Text.StartsWith(text + " por Francisca", StringComparison.Ordinal), $"No cambió a {text}.");
            WpfThread.PumpUntil(() => doc.Comments.First(c => c.Info.Index == 4).StatusText == text);
            Assert.Equal(resolved ? 2 : 1, doc.ResolvedComments);
            Assert.Equal(resolved ? "Reabrir" : "Resolver", Named<Button>(w, "NoteResolve").Content);
            Assert.Equal(resolved ? "\uE711" : "\uE73E", Named<TextBlock>(w, "NoteStateTick").Text);
        }
        Press(w, "NoteClose");
        // Desde el panel, en un comentario que no es nota.
        var list = All<ListBox>(w).Single(l => l.ItemsSource == doc.Comments);
        list.SelectedItem = doc.Comments.First(c => c.Info.Index == 5);
        list.RaiseEvent((ContextMenuEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs), BindingFlags.NonPublic | BindingFlags.Instance, null, [list, true], null)!);
        list.ContextMenu!.Items.OfType<MenuItem>().Single(i => (string)i.Tag == "Rejected").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        WpfThread.PumpUntil(() => doc.ResolvedComments == 3);
        Assert.Equal("Rechazado", doc.Comments.First(c => c.Info.Index == 5).StatusText);
        while (doc.CanUndoAnnotation) WpfThread.Wait(doc.UndoAnnotationAsync());
        Assert.False(doc.HasUnsavedChanges);
    });

    [Fact]
    public void ConversationsSurviveSavingAndACrash() => WithSample((w, doc) =>
    {
        Preferences.NoteAuthor = "Francisca";
        var note = Read(doc)[3];
        WpfThread.Wait(doc.ReplyAsync(note, "Primera"));
        WpfThread.Wait(doc.SetResolvedAsync(note, true));
        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[1], 0.5, 0.5, "Nota nueva", 0xFFE600));
        WpfThread.Wait(doc.ReplyAsync(Read(doc, 1).Single(), "Respuesta a la nueva"));
        var expected = (Read(doc), Read(doc, 1));
        OpenComments(w, doc);
        Call(w, "CommentReply_Click", new Button { Tag = doc.Comments.First(c => c.Info.Index == 4) }, new RoutedEventArgs());
        doc.ReplyText = "Escrita en el panel durante la caída";
        using (var engine = Process.GetProcessById(doc.EngineProcessId!.Value)) { engine.Kill(); engine.WaitForExit(); }
        WpfThread.Wait((Task)Call(w, "SendPanelReplyAsync", doc)!);
        WpfThread.PumpUntil(() => doc.EngineStopped);
        Assert.True(doc.HasPendingReply);
        WpfThread.Wait(w.ReopenDocumentAsync(doc));
        WpfThread.Pump();
        Assert.Equal(expected.Item1, Read(doc));
        Assert.Equal(expected.Item2, Read(doc, 1));

        // Guardar incluye la respuesta que seguía escrita en el panel; al reabrir está todo, con su historial.
        string target = Path.Combine(_dir, "Conversación.pdf");
        w.ChooseTarget = _ => target;
        ApplicationCommands.Save.Execute(null, Named<Grid>(w, "RootGrid"));
        WpfThread.PumpUntil(() => File.Exists(target) && !doc.HasUnsavedChanges);
        Assert.False(doc.HasPendingReply);
        WpfThread.Wait(doc.SetResolvedAsync(Read(doc)[3], false)); // y se sigue trabajando sobre lo guardado
        var all = Read(doc);
        w.ChooseTarget = _ => target + "2.pdf";
        WpfThread.Wait(w.SaveCopyAsync(doc));
        WpfThread.Wait(w.OpenFileAsync(target + "2.pdf"));
        var again = Documents(w).Single(d => d.FilePath == target + "2.pdf");
        Assert.Equal(all, Read(again));
        var thread = CommentThread.Build(Read(again)).Single(t => t.Root.Info.Index == 4);
        Assert.Equal(["Primera", "Escrita en el panel durante la caída"], thread.Replies.Select(r => r.Info.Contents));
        Assert.Equal(["Completed", "None"], thread.Root.History.Select(h => h.State));
        Assert.Equal(("Reabierto", false), (thread.Root.StatusText, thread.Root.IsResolved));
        Assert.Equal("Respuesta a la nueva", CommentThread.Build(Read(again, 1)).Single().Replies.Single().Info.Contents);
    });

    [Fact]
    public void ThePanel_CollapsesHidesAndStepsThroughPending_InSyncWithThePage() => WithSample((w, doc) =>
    {
        OpenComments(w, doc);
        Assert.Equal((4, 3, 1), (doc.AllComments, doc.PendingComments, doc.ResolvedComments));
        // Contraer y volver a mostrar.
        Assert.True(doc.Comments[0].Expanded);
        doc.ToggleThread(doc.Comments[0]);
        Assert.Equal(4, doc.Comments.Count);
        doc.CommentQuery = "correcta"; // la búsqueda abre la conversación donde está lo que se busca
        WpfThread.PumpUntil(() => doc.Comments.Count == 2);
        doc.CommentQuery = "";
        WpfThread.PumpUntil(() => doc.Comments.Count == 4);
        doc.ToggleThread(doc.Comments[0]);

        // Página → panel.
        var list = All<ListBox>(w).Single(l => l.ItemsSource == doc.Comments);
        Click(w, doc, 4);
        Assert.Equal(4, ((CommentEntry)list.SelectedItem).Info.Index);
        Assert.NotNull(doc.Pages[0].CommentFocus);
        Press(w, "NoteClose");
        // Panel → página: el siguiente pendiente, el anterior, y la vuelta.
        Call(w, "NextPending_Click", w, new RoutedEventArgs());
        Assert.Equal(5, doc.SelectedComment!.Info.Index);
        Call(w, "NextPending_Click", w, new RoutedEventArgs());
        Call(w, "NextPending_Click", w, new RoutedEventArgs()); // el 0 está resuelto: se salta
        Assert.Equal(4, doc.SelectedComment!.Info.Index);
        Call(w, "PreviousPending_Click", w, new RoutedEventArgs());
        Assert.Equal(6, doc.SelectedComment!.Info.Index);

        // Ocultar los resueltos: ni en la lista ni bajo el cursor. El documento no cambia.
        doc.HideResolved = true;
        Assert.Equal([4, 5, 6], doc.Comments.Select(c => c.Info.Index));
        Assert.Equal(1, doc.ResolvedComments);
        WpfThread.PumpUntil(() => doc.PageAnnotations(doc.Pages[0]) is not null);
        Assert.Equal([0], doc.HiddenNotes(doc.PageAnnotations(doc.Pages[0])!));
        Assert.False(doc.HasUnsavedChanges);
        doc.CommentFilter = CommentFilter.Resolved; // si se piden, se ven
        Assert.Equal([0, 2], doc.Comments.Select(c => c.Info.Index));
        doc.CommentFilter = CommentFilter.All;
        doc.HideResolved = false;

        // Responder y resolver sin salir del panel.
        Call(w, "CommentReply_Click", new Button { Tag = doc.Comments.First(c => c.Info.Index == 5) }, new RoutedEventArgs());
        Assert.Equal("Responder a Carla", doc.ReplyTitle);
        Assert.True(((TextBox)All<TextBox>(w).Single(t => t.Name == "PanelReplyBox")).IsVisible);
        doc.ReplyText = "Sí, la agrego";
        WpfThread.Wait((Task)Call(w, "SendPanelReplyAsync", doc)!);
        WpfThread.PumpUntil(() => doc.Comments.Any(c => c.IsReply && c.Text == "Sí, la agrego"));
        Assert.False(doc.IsReplying);
        Call(w, "CommentResolve_Click", new Button { Tag = doc.Comments.First(c => c.Info.Index == 5) }, new RoutedEventArgs());
        WpfThread.PumpUntil(() => doc.ResolvedComments == 2);

        // Con el panel cerrado no queda nada en memoria ni se relee al cambiar algo.
        Call(w, "SetSidePanel", false);
        Assert.Empty(doc.Comments);
        Assert.False(doc.HasCommentList);
        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[1], 0.5, 0.5, "Con el panel cerrado", 0xFFE600));
        WpfThread.Pump();
        Assert.Empty(doc.Comments);
        Call(w, "SetSidePanel", true);
        WpfThread.PumpUntil(() => doc.AllComments == 5);
    });

    [Fact]
    public void TheCard_NeverCoversThePageBar_AndFitsInSmallWindows() => WithSample((w, doc) =>
    {
        Preferences.NoteAuthor = "Francisca María de los Ángeles";
        foreach (bool resolved in new[] { true, false, true }) WpfThread.Wait(doc.SetResolvedAsync(Read(doc).Single(a => a.Index == 4), resolved));
        for (int i = 0; i < 4; i++) WpfThread.Wait(doc.ReplyAsync(Read(doc).Single(a => a.Index == 4), LongText));
        foreach (var (width, height) in new[] { (1280, 860), (900, 560), (1700, 900) })
        {
            (w.Width, w.Height) = (width, height);
            WpfThread.Pump();
            foreach (int index in new[] { 0, 4, 5 })
            {
                w.GoToPage(1, 0.4);
                WpfThread.Pump();
                foreach (bool wide in new[] { false, true })
                {
                    WpfThread.Wait(w.OpenNoteAsync(doc, Read(doc).Single(a => a.Index == index)));
                    WpfThread.Pump();
                    if (wide) Press(w, "NoteWiden");
                    WpfThread.Pump();
                    Rect In(FrameworkElement f) => f.TransformToAncestor(w).TransformBounds(new Rect(f.RenderSize));
                    if (index == 4 && Named<ItemsControl>(w, "NoteHistory").Visibility != Visibility.Visible) Press(w, "NoteHistoryButton");
                    WpfThread.Pump();
                    var history = In(Named<Button>(w, "NoteHistoryButton"));
                    var (card, bar, area) = (In(Card(w)), In(Named<Border>(w, "PagePill")), In(Named<Grid>(w, "ViewerArea")));
                    Assert.False(card.IntersectsWith(bar), $"{width}x{height}, nota {index}: la tarjeta tapa la barra ({card} y {bar}).");
                    Assert.True(area.Contains(card), $"{width}x{height}, nota {index}: la tarjeta se sale ({card} de {area}).");
                    var reply = In(Named<Button>(w, "NoteReplyButton"));
                    Assert.True(card.Contains(reply), "Responder quedó fuera de la vista.");
                    Assert.True(index != 4 || (history.Left >= card.Left && history.Right <= card.Right), "El historial quedó cortado.");
                    Press(w, "NoteReplyButton");
                    Named<TextBox>(w, "NoteReply").Text = LongText;
                    WpfThread.Pump();
                    card = In(Card(w));
                    Assert.True(area.Contains(card) && !card.IntersectsWith(bar), $"{width}x{height}, nota {index}: al responder, la tarjeta tapa la barra o se sale.");
                    Assert.True(card.Contains(In(Named<Button>(w, "NoteApply"))) && card.Contains(In(Named<Button>(w, "NoteResolve"))), "Las acciones quedaron fuera de la vista.");
                    if (wide) Press(w, "NoteWiden");
                    Press(w, "NoteCancel");
                }
            }
        }
    });

    [Fact]
    public void MergingInBatch_WarnsWhatIsLost() => WithSample((w, doc) =>
    {
        var pdf = doc.Client!.ProtectAsync(new ProtectRequest("", "permisos", true, true, true, true, true, true), CancellationToken.None);
        WpfThread.Wait(pdf);
        string plain = Path.Combine(_dir, "Simple.pdf"), secret = Path.Combine(_dir, "Protegido.pdf");
        EngineMemoryExperiment.WriteIllustrated(plain, 1, withText: true);
        File.WriteAllBytes(secret, pdf.Result);
        var batch = new BatchWindow([plain, secret]);
        string outDir = Path.Combine(_dir, "salida");
        Directory.CreateDirectory(outDir);
        T Get<T>(string field) => (T)typeof(BatchWindow).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(batch)!;
        void Run() => WpfThread.Wait((Task)typeof(BatchWindow).GetMethod("RunAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(batch, null)!);
        Get<TextBox>("_output").Text = outDir;
        var operation = Get<ComboBox>("_operation");
        var asked = new List<string>();
        bool answer = false;
        batch.AskLosses = text => { asked.Add(text); return answer; };
        void Choose(string op)
        {
            for (int i = 0; ; i++)
            {
                operation.SelectedIndex = i;
                if (typeof(BatchWindow).GetProperty("SelectedOperation", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(batch)!.ToString() == op) return;
            }
        }
        Choose("Merge");
        Run();
        Assert.Empty(Directory.GetFiles(outDir));
        Assert.Contains("contraseña", asked.Single(), StringComparison.Ordinal);
        Assert.Contains("formulario", asked.Single(), StringComparison.Ordinal);
        answer = true;
        Run();
        Assert.Single(Directory.GetFiles(outDir));
        // Girar ya no pierde nada, así que no pregunta.
        asked.Clear();
        Choose("Rotate");
        Run();
        Assert.Empty(asked);
        WpfThread.Wait(w.OpenFileAsync(Directory.GetFiles(outDir, "Protegido*").Single()));
        var turned = Documents(w).Last();
        Assert.True(turned.IsEncrypted);
        Assert.Equal((FormKind.AcroForm, 842f), (turned.FormKind, turned.Pages[0].WidthPt));
        batch.Close();
    });

    /// <summary>Memoria de la ventana con miles de conversaciones, con el panel a la vista y cerrado.</summary>
    [Fact]
    public void ThousandsOfConversations_OnlyUseMemoryWhileThePanelIsOpen()
    {
        const int Pages = 2_000;
        var sb = new List<string> { "<< /Type /Catalog /Pages 2 0 R >>", $"<< /Type /Pages /Count {Pages} /Kids [{string.Join(' ', Enumerable.Range(0, Pages).Select(i => $"{3 + i * 6} 0 R"))}] >>" };
        for (int p = 0; p < Pages; p++)
        {
            int n = 3 + p * 6;
            sb.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Annots [{string.Join(' ', Enumerable.Range(1, 5).Select(i => $"{n + i} 0 R"))}] >>");
            sb.Add(Annot("Text", "100 700 120 720", $"/Contents (Comentario {p}. {LongText.Replace("á", "a", StringComparison.Ordinal)}) /T (Ana) /C [1 0.8 0] /M (D:20260101120000Z) /F 28"));
            sb.Add(Annot("Text", "100 700 120 720", $"/Contents (Primera respuesta a {p}) /T (Luis) /IRT {n + 1} 0 R /M (D:20260102120000Z) /F 28"));
            sb.Add(Annot("Text", "100 700 120 720", $"/Contents (Segunda respuesta a {p}) /T (Ana) /IRT {n + 1} 0 R /M (D:20260103120000Z) /F 28"));
            sb.Add(Annot("Text", "100 700 120 720", $"/Contents (Completado) /T (Luis) /IRT {n + 1} 0 R /State ({(p % 2 == 0 ? "Completed" : "Accepted")}) /StateModel (Review) /M (D:20260104120000Z) /F 30"));
            sb.Add(Annot("Text", "200 700 220 720", $"/Contents (Otro comentario {p}) /T (Eva) /C [0.4 0.8 1] /M (D:20260105120000Z) /F 28"));
        }
        WithSample((w, doc) =>
        {
            static double Managed() { for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); } return GC.GetTotalMemory(true) / 1048576.0; }
            static double Private() { using var me = Process.GetCurrentProcess(); return me.PrivateMemorySize64 / 1048576.0; }
            var (m0, p0) = (Managed(), Private());
            var clock = Stopwatch.StartNew();
            OpenComments(w, doc);
            WpfThread.Pump();
            long open = clock.ElapsedMilliseconds;
            Assert.Equal((4_000, 3_000, 1_000), (doc.AllComments, doc.PendingComments, doc.ResolvedComments));
            var (m1, p1) = (Managed(), Private());
            clock.Restart();
            doc.CommentFilter = CommentFilter.Resolved;
            WpfThread.Pump();
            long filter = clock.ElapsedMilliseconds;
            doc.CommentFilter = CommentFilter.All;
            clock.Restart();
            WpfThread.Wait(doc.ReplyAsync(doc.Comments[0].Info, "Nueva"));
            WpfThread.PumpUntil(() => doc.Comments.Any(c => c.Text == "Nueva"));
            long reply = clock.ElapsedMilliseconds;
            clock.Restart();
            for (int i = 0; i < 20; i++) Call(w, "NextPending_Click", w, new RoutedEventArgs());
            WpfThread.Pump();
            long step = clock.ElapsedMilliseconds / 20;
            Call(w, "SetSidePanel", false);
            WpfThread.Pump();
            var (m2, p2) = (Managed(), Private());
            Record($"10.000 notas en 2.000 páginas: abrir el panel {open} ms; filtrar {filter} ms; responder {reply} ms; saltar al siguiente pendiente {step} ms.");
            Record($"Memoria administrada de la ventana: panel cerrado {m0:N1} MB; abierto {m1:N1} MB; cerrado otra vez {m2:N1} MB. Privada: {p0:N0} / {p1:N0} / {p2:N0} MB.");
            Assert.True(m2 < m0 + (m1 - m0) * 0.35 + 1, $"La lista sigue en memoria: {m0:N1} → {m1:N1} → {m2:N1} MB.");
        }, Raw([.. sb]), minutes: 5);
    }

    [Fact]
    public void ADocumentThatForbidsComments_CanStillBeRead() => WithSample((w, doc) =>
    {
        var pdf = doc.Client!.ProtectAsync(new ProtectRequest("", "permisos", true, true, false, false, false, false), CancellationToken.None);
        WpfThread.Wait(pdf);
        string path = Path.Combine(_dir, "Protegido.pdf");
        File.WriteAllBytes(path, pdf.Result);
        WpfThread.Wait(w.OpenFileAsync(path));
        var locked = Documents(w).Single(d => d.FilePath == path);
        WpfThread.PumpUntil(() => locked.Pages[0].Image is not null);
        Click(w, locked, 0);
        Assert.True(Text(w).IsReadOnly);
        Assert.False(Named<Button>(w, "NoteDelete").IsEnabled);
        Assert.Contains("no permite", Named<TextBlock>(w, "NoteNotice").Text, StringComparison.Ordinal);
    });

    // ------------------------------------------------------------ Guardar

    [Fact]
    public void SavingACopy_KeepsEverything() => WithSample((w, doc) =>
    {
        string target = Path.Combine(_dir, "Copia.pdf");
        w.ChooseTarget = _ => target;
        w.AskSignatureLoss = _ => throw new InvalidOperationException("No había firma.");
        WpfThread.Wait(w.SaveCopyAsync(doc));
        Assert.Equal(File.ReadAllBytes(doc.FilePath), File.ReadAllBytes(target)); // sin cambios, el mismo archivo

        // Protegido, con una nota nueva y un campo escrito del que todavía no se salió.
        var pdf = doc.Client!.ProtectAsync(new ProtectRequest("", "permisos", true, false, true, true, true, true), CancellationToken.None);
        WpfThread.Wait(pdf);
        string path = Path.Combine(_dir, "Protegido.pdf");
        File.WriteAllBytes(path, pdf.Result);
        WpfThread.Wait(w.OpenFileAsync(path));
        var secret = Documents(w).Single(d => d.FilePath == path);
        Assert.True(secret.IsEncrypted);
        WpfThread.Wait(secret.LoadFormFieldsAsync());
        WpfThread.Wait(secret.AddNoteAsync(secret.Pages[1], 0.5, 0.5, "Nota nueva", 0xFFE600));
        foreach (int turns in new[] { 0, 1 })
        {
            secret.FormFields.Single().Text = "Escrito sin salir " + turns;
            if (turns == 1) secret.Rotate(1);
            target = Path.Combine(_dir, $"Copia {turns}.pdf");
            var copied = w.SaveCopyAsync(secret);
            WpfThread.Wait(copied);
            Assert.True(copied.Result);
            Assert.True(secret.HasUnsavedChanges); // es una copia: el abierto sigue pendiente
            WpfThread.Wait(w.OpenFileAsync(target));
            var copy = Documents(w).Single(d => d.FilePath == target);
            Assert.True(copy.IsEncrypted);
            Assert.Equal(FormKind.AcroForm, copy.FormKind);
            WpfThread.Wait(copy.LoadFormFieldsAsync());
            Assert.Equal("Escrito sin salir " + turns, copy.FormFields.Single().Text);
            Assert.Equal("Nota nueva", Read(copy, 1).Single().Contents);
            Assert.Equal(Read(secret), Read(copy).Select((a, i) => turns == 0 ? a : a with { Bounds = Read(secret)[i].Bounds }));
            Assert.Equal(turns == 0 ? 595f : 842f, copy.Pages[0].WidthPt);
            Assert.Equal(595f, secret.Pages[0].WidthPt);
            Named<TabControl>(w, "Tabs").SelectedItem = secret;
            WpfThread.Pump();
        }

        // Extraer páginas sí crea otro documento: dice qué se pierde antes de hacerlo.
        string? asked = null;
        w.AskPlainResult = text => { asked = text; return false; };
        var accepted = w.AcceptPlainResultAsync(secret, w, [new PagePick(0, 0, 0), new PagePick(0, 1, 0)]);
        WpfThread.Wait(accepted);
        Assert.False(accepted.Result);
        Assert.Contains("contraseña", asked, StringComparison.Ordinal);
        Assert.Contains("formulario", asked, StringComparison.Ordinal);
    });

    /// <summary>«Guardar como PDF» y «Guardar una copia» con un documento grande y sus cambios.</summary>
    [Fact]
    public void LargeDocuments_AreSavedWhole() => WpfThread.Run(() =>
    {
        Localization.Install();
        var w = new MainWindow { ShowActivated = false };
        try
        {
            w.Show();
            string path = Path.Combine(_dir, "Grande.pdf");
            EngineMemoryExperiment.WriteIllustrated(path, 160, withText: true);
            WpfThread.Wait(w.OpenFileAsync(path));
            var doc = Documents(w).Single();
            WpfThread.Wait(doc.AddNoteAsync(doc.Pages[5], 0.5, 0.5, "Nota en un documento grande", 0xFFE600));
            var block = doc.GetTextBlocksAsync(doc.Pages[7]);
            WpfThread.Wait(block);
            WpfThread.Wait(doc.ReplaceTextAsync(doc.Pages[7], block.Result[0], "Titulo cambiado"));
            long original = new FileInfo(path).Length;
            foreach (bool isCopy in new[] { true, false })
            {
                string target = Path.Combine(_dir, isCopy ? "Copia grande.pdf" : "Guardar como.pdf");
                w.ChooseTarget = _ => target;
                var clock = Stopwatch.StartNew();
                var save = isCopy ? w.SaveCopyAsync(doc) : SaveAsAsync();
                async Task<bool> SaveAsAsync() => await (Task<string?>)Call(w, "SaveToAsync", doc, target, 0, false)! == target;
                WpfThread.Wait(save);
                Assert.True(save.Result);
                long size = new FileInfo(target).Length;
                Record($"{(isCopy ? "Guardar una copia" : "Guardar como PDF")}: {original >> 20} MB → {size >> 20} MB en {clock.ElapsedMilliseconds} ms.");
                Assert.True(size < original * 1.3);
                WpfThread.Wait(w.OpenFileAsync(target));
                var saved = Documents(w).Single(d => d.FilePath == target);
                Assert.Equal(160, saved.PageCount);
                Assert.Equal("Nota en un documento grande", Read(saved, 5).Single().Contents);
                var text = saved.GetTextBlocksAsync(saved.Pages[7]);
                WpfThread.Wait(text);
                Assert.Contains(text.Result, b => b.Text.Contains("Titulo cambiado", StringComparison.Ordinal));
                Named<TabControl>(w, "Tabs").SelectedItem = doc;
                WpfThread.Pump();
            }
        }
        finally
        {
            foreach (var doc in Documents(w).ToList()) WpfThread.Wait(doc.DisposeAsync().AsTask());
            Documents(w).Clear();
            w.Close();
            WpfThread.Pump();
        }
    });

    // ------------------------------------------------------------ Rendimiento e imágenes

    [Fact]
    public void ThousandsOfComments_FilterQuickly()
    {
        var page = Enumerable.Range(0, 20_000).Select(i => new AnnotationInfo(0, i, 1, 0xFFE600, $"Comentario número {i} " + LongText, new HitRect(0, 0, 0, 0.1f, 0.1f))
        {
            Author = "Ana", ReplyTo = i % 4 == 1 ? i - 1 : -1, State = i % 4 == 2 ? "Completed" : "", Flags = 28,
        }).Select(a => a.State.Length > 0 ? a with { ReplyTo = a.Index - 2 } : a).ToArray();
        var clock = Stopwatch.StartNew();
        var threads = CommentThread.Build(page);
        long build = clock.ElapsedMilliseconds;
        Assert.Equal(10_000, threads.Count);
        Assert.Equal(5_000, threads.Count(t => t.Root.IsResolved));
        clock.Restart();
        Assert.Single(threads, t => t.Matches(CommentFilter.All, "NUMERO 19999 "));
        Record($"20.000 comentarios: agruparlos {build} ms; buscar en todos {clock.ElapsedMilliseconds} ms.");
        Assert.True(clock.ElapsedMilliseconds < 3_000);

        // Un PDF dañado donde dos comentarios se responden en círculo no cuelga nada.
        _ = CommentThread.Build([page[0] with { ReplyTo = 1 }, page[1] with { ReplyTo = 0 }, page[2] with { ReplyTo = 2 }, page[3] with { ReplyTo = 99 }]);
    }

    [Theory]
    [InlineData("D:20260112101500-03'00'", 2026, 1, 12, 13)]
    [InlineData("D:20260112101500Z", 2026, 1, 12, 10)]
    [InlineData("D:20260112101500+05'30", 2026, 1, 12, 4)]
    public void PdfDates_AreUnderstood(string text, int year, int month, int day, int utcHour)
    {
        var date = PdfDate.Parse(text)!.Value.UtcDateTime;
        Assert.Equal((year, month, day, utcHour), (date.Year, date.Month, date.Day, date.Hour));
        Assert.Equal(PdfDate.Parse(text), PdfDate.Parse(PdfDate.Format(PdfDate.Parse(text)!.Value)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ayer")]
    [InlineData("D:20261350")]
    public void InvalidPdfDates_AreIgnored(string text) => Assert.Null(PdfDate.Parse(text));

    [Fact]
    public void Pictures()
    {
        foreach (var (theme, language, name) in new[] { (AppTheme.Light, AppLanguage.Spanish, "claro-es"), (AppTheme.Dark, AppLanguage.English, "oscuro-en") })
        {
            Preferences.Theme = theme;
            Preferences.Language = language;
            WithSample((w, doc) =>
            {
                OpenComments(w, doc);
                Click(w, doc, 0);
                WpfThread.Pump();
                LookTests.Save(w, $"beta5-{name}-nota");
                Text(w).Text += " (corregida)";
                Click(w, doc, 4);
                Text(w).Text = "Los totales ya coinciden. " + Text(w).Text;
                WpfThread.Pump();
                LookTests.Save(w, $"beta5-{name}-larga");
                Press(w, "NoteCancel");
                Preferences.NoteAuthor = "Francisca";
                Click(w, doc, 4);
                Press(w, "NoteReplyButton");
                Named<TextBox>(w, "NoteReply").Text = "Los revisé con Luis y ya coinciden.";
                WpfThread.Pump();
                LookTests.Save(w, $"beta5-{name}-responder");
                Press(w, "NoteResolve");
                WpfThread.PumpUntil(() => doc.ResolvedComments == 2);
                Press(w, "NoteResolve");
                WpfThread.PumpUntil(() => doc.ResolvedComments == 1);
                Press(w, "NoteResolve");
                WpfThread.PumpUntil(() => doc.ResolvedComments == 2);
                Press(w, "NoteHistoryButton");
                WpfThread.PumpUntil(() => doc.Pages[0].Image is not null);
                LookTests.Save(w, $"beta5-{name}-resuelta-historial");
                Press(w, "NoteWiden");
                WpfThread.Pump();
                LookTests.Save(w, $"beta5-{name}-ampliada");
                Press(w, "NoteWiden");
                Press(w, "NoteClose");
                Call(w, "CommentReply_Click", new Button { Tag = doc.Comments.First(c => c.Info.Index == 5) }, new RoutedEventArgs());
                doc.ReplyText = "Sí, la agrego en la próxima versión.";
                WpfThread.Pump();
                LookTests.Save(w, $"beta5-{name}-panel-responder");
                doc.ReplyTarget = null;
                WpfThread.Wait(doc.SetStateAsync(Read(doc).Single(a => a.Index == 5), "Accepted"));
                WpfThread.Wait(doc.SetStateAsync(Read(doc).Single(a => a.Index == 4), "Rejected"));
                Click(w, doc, 4);
                Thread.Sleep(400);
                WpfThread.Pump();
                LookTests.Save(w, $"beta5-{name}-rechazada");
                Press(w, "NoteClose");
                doc.HideResolved = true;
                WpfThread.Pump();
                Thread.Sleep(400);
                WpfThread.Pump();
                LookTests.Save(w, $"beta5-{name}-resueltos-ocultos");
                doc.HideResolved = false;
                Click(w, doc, 6);
                Press(w, "NoteClose");
                var tip = new Border { Padding = new Thickness(10), Child = MainWindow.NotePreview(Read(doc)[3]) };
                tip.SetResourceReference(Border.BackgroundProperty, "Thor.Surface");
                tip.SetResourceReference(TextBlock.ForegroundProperty, "Thor.Text");
                tip.Measure(new Size(360, 400));
                tip.Arrange(new Rect(tip.DesiredSize));
                tip.UpdateLayout();
                LookTests.Save(tip, $"beta5-{name}-vista-previa");
                var preferences = new PreferencesWindow { Owner = w };
                preferences.Show();
                WpfThread.Pump();
                LookTests.Save((FrameworkElement)preferences.Content, $"beta5-{name}-preferencias");
                preferences.Close();
            });
        }
    }

    private static void Record(string line)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is not { Length: > 0 } workspace) return;
        string dir = Path.Combine(workspace, "artifacts", "mediciones");
        Directory.CreateDirectory(dir);
        File.AppendAllText(Path.Combine(dir, "notas-ventana.txt"), line + Environment.NewLine);
    }
}
