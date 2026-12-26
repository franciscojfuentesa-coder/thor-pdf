using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>Deshacer y rehacer todo lo que se puede deshacer, cuadros de texto ya puestos y el aviso antes de cambiar una fuente, con el motor aislado y la ventana real.</summary>
[Collection("Preferencias")]
public sealed class EditingTests : IDisposable
{
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-editar-{Guid.NewGuid():N}");

    public EditingTests()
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

    private void With(int documents, Action<MainWindow, ObservableCollection<DocumentViewModel>> test) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { ShowActivated = false, AskBeforeExit = _ => MessageBoxResult.Yes };
        var open = (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        try
        {
            w.Show();
            for (int i = 0; i < documents; i++)
            {
                string path = Path.Combine(_dir, $"Documento {i + 1}.pdf");
                SamplePdf.Write(path, 2);
                WpfThread.Wait(w.OpenFileAsync(path));
            }
            WpfThread.Pump();
            test(w, open);
        }
        finally
        {
            foreach (var doc in open.ToList()) WpfThread.Wait(doc.DisposeAsync().AsTask());
            w.Close();
            WpfThread.Pump();
        }
    });

    private static T Call<T>(MainWindow w, string method, params object?[] arguments) =>
        (T)typeof(MainWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, arguments)!;

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(root); i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var nested in All<T>(child)) yield return nested;
        }
    }

    /// <summary>Cómo está una página: sus comentarios, sus párrafos y lo que se ve.</summary>
    private static (string Comments, string Text, byte[] Picture) State(DocumentViewModel doc, int page = 0)
    {
        var client = doc.Client!;
        var notes = WpfThread.Wait(client.ListPageAnnotationsAsync(page, CancellationToken.None));
        var blocks = WpfThread.Wait(client.GetTextBlocksAsync(page, CancellationToken.None));
        var picture = WpfThread.Wait(client.RenderAsync(new RenderPageRequest(page, 500, 700, 0), CancellationToken.None));
        return (string.Join('\n', notes.Items.Select(i => i.ToString())), string.Join('\n', blocks.Select(b => b.ToString())), picture.Pixels.AsSpan(picture.Offset, picture.ByteCount).ToArray());
    }

    private static void Same((string Comments, string Text, byte[] Picture) expected, (string Comments, string Text, byte[] Picture) actual, string when)
    {
        Assert.True(expected.Comments == actual.Comments, $"{when}: comentarios\n{expected.Comments}\n--- y quedó\n{actual.Comments}");
        Assert.True(expected.Text == actual.Text, $"{when}: párrafos\n{expected.Text}\n--- y quedó\n{actual.Text}");
        // Un dibujo que volvió a su lugar puede diferir en el redondeo de un borde suavizado, nunca en más.
        int different = expected.Picture.Zip(actual.Picture).Count(p => Math.Abs(p.First - p.Second) > 4);
        Assert.True(expected.Picture.Length == actual.Picture.Length && different == 0, $"{when}: la página no se ve igual ({different}).");
    }

    [Fact]
    public void EveryChange_IsUndoneAndRedoneInOrder_WithCtrlZAndCtrlY() => With(2, (w, open) =>
    {
        var (other, doc) = (open[0], open[1]);
        var page = doc.Pages[0];
        AnnotationInfo Last(int subtype) => WpfThread.Wait(doc.Client!.ListPageAnnotationsAsync(0, CancellationToken.None)).Items.Last(a => a.Subtype == subtype);
        TextBlockInfo Block(int index) => WpfThread.Wait(doc.GetTextBlocksAsync(page))[index];
        PageImageInfo Image() => WpfThread.Wait(doc.GetImagesAsync(page)).Single();
        byte[] photo = Photo();

        // Alternadas a propósito: el motor lleva los comentarios y el contenido en listas aparte.
        (string Name, Func<Task> Do)[] steps =
        [
            ("cambiar un texto", () => doc.ReplaceTextAsync(page, Block(0), "Página uno de prueba")),
            ("poner una nota", () => doc.AddNoteAsync(page, 0.7, 0.2, "Primera", 0xFFE600)),
            ("cambiar el texto otra vez", () => doc.ReplaceTextAsync(page, Block(0), "Página uno de prueba, corregida")),
            ("poner un cuadro", () => doc.AddFreeTextAsync(page, 0.2, 0.5, "Cuadro", 14, 0x1F4FD8)),
            ("cambiar el cuadro", () => doc.EditFreeTextAsync(page, Last(3), "Cuadro\ncambiado", 18, 0xD42020)),
            ("agregar una imagen", () => doc.AddImageAsync(page, 0.6f, 0.6f, 0.2f, photo, false)),
            ("mover el cuadro", () => doc.MoveAnnotationAsync(page, Last(3), 0.3f, 0.55f, 0.3f + Last(3).Bounds.Width, 0.55f + Last(3).Bounds.Height)),
            ("mover la imagen", () => doc.MoveImageAsync(page, Image(), 0.5f, 0.7f, Image().W, Image().H, false)),
            ("agrandar el cuadro", () => doc.MoveAnnotationAsync(page, Last(3), 0.3f, 0.55f, 0.3f + Last(3).Bounds.Width * 1.5f, 0.55f + Last(3).Bounds.Height * 1.5f)),
            ("escribir texto nuevo", () => doc.AddTextAsync(page, 0.1f, 0.8f, 0.5f, "Texto agregado", null, false)),
            ("poner un sello", () => doc.AddStampAsync(page, StampKind.Approved, 0.5, 0.3, 0x1E8C3A)),
            ("dibujar", () => doc.AddInkAsync(page, [(0.1, 0.9), (0.3, 0.92), (0.4, 0.9)], 0x000000, 2)),
            ("poner un rectángulo", () => doc.AddShapeAsync(page, ShapeKind.Rectangle, 0.1, 0.1, 0.3, 0.2, 0x2457D6, 2)),
            ("cambiar la nota", () => doc.EditCommentAsync(Last(1), "Primera, cambiada")),
            ("cambiar el color de la nota", () => doc.RecolorAsync(Last(1), 0x5AB4FF)),
            ("eliminar el cuadro", () => doc.DeleteCommentAsync(Last(3))),
        ];
        var states = new List<(string, string, byte[])> { State(doc) };
        foreach (var (_, change) in steps)
        {
            WpfThread.Wait(change());
            states.Add(State(doc));
        }

        var root = (Grid)w.FindName("RootGrid");
        void Press(RoutedUICommand command, int expected, string when)
        {
            Assert.True(command.CanExecute(null, root), when);
            Call<Task>(w, command == ApplicationCommands.Undo ? "UndoLastAsync" : "RedoLastAsync", doc).ContinueWith(_ => { }, TaskScheduler.Default);
            WpfThread.PumpUntil(() => (expected == states.Count - 1 || doc.CanRedo) && (expected == 0 || doc.CanUndo));
            for (int i = 0; i < 3; i++) { WpfThread.Pump(); Thread.Sleep(15); }
            Same(states[expected], State(doc), when);
        }
        for (int i = steps.Length - 1; i >= 0; i--) Press(ApplicationCommands.Undo, i, "deshacer: " + steps[i].Name);
        Assert.False(ApplicationCommands.Undo.CanExecute(null, root));
        for (int i = 0; i < steps.Length; i++) Press(ApplicationCommands.Redo, i + 1, "rehacer: " + steps[i].Name);
        Assert.False(ApplicationCommands.Redo.CanExecute(null, root));

        // Cada pestaña tiene lo suyo.
        Assert.False(other.CanUndo || other.CanRedo);

        // Se deshacen unos pocos y se hace otra cosa: lo deshecho ya no se puede rehacer.
        for (int i = steps.Length - 1; i >= steps.Length - 3; i--) Press(ApplicationCommands.Undo, i, "deshacer otra vez: " + steps[i].Name);
        WpfThread.Wait(doc.AddNoteAsync(page, 0.8, 0.8, "Distinta", 0xFFE600));
        Assert.False(doc.CanRedo);

        // Guardado, el archivo tiene lo que se veía.
        var before = State(doc);
        string target = Path.Combine(_dir, "Guardado.pdf");
        File.WriteAllBytes(target, WpfThread.Wait(doc.SaveWithChangesAsync()));
        WpfThread.Wait(w.OpenFileAsync(target));
        Assert.True(before.Picture.AsSpan().SequenceEqual(State(open[^1]).Picture), "Lo guardado no se ve igual.");
    });

    private static byte[] Photo()
    {
        var pixels = new byte[60 * 40 * 3];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i * 7);
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(60, 40, 96, 96, PixelFormats.Rgb24, null, pixels, 180);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(bitmap) } };
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Responde la próxima ventana de ese tipo cuando aparezca.</summary>
    private static void Answer<T>(MainWindow w, Action<T> answer) where T : Window => w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
    {
        var dialog = w.OwnedWindows.OfType<T>().FirstOrDefault();
        Assert.True(dialog is not null, $"No apareció {typeof(T).Name}.");
        try { answer(dialog!); }
        catch { dialog!.Close(); throw; }
    });

    private static T ById<T>(Window w, string id) where T : FrameworkElement => All<T>(w).Single(e => AutomationProperties.GetAutomationId(e) == id);

    private static void Click(Window dialog, string text) => All<Button>(dialog).Single(b => Equals(b.Content, text)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    [Fact]
    public void ATextBoxSavedAndReopened_IsEditedWithWhatItHad() => With(1, (w, open) =>
    {
        var doc = open[0];
        WpfThread.Wait(doc.AddFreeTextAsync(doc.Pages[0], 0.2, 0.5, "Resistencia de 10 Ω", 13.5f, 0x3366AA)); // un tamaño y un color que la lista no ofrece
        string target = Path.Combine(_dir, "Con cuadro.pdf");
        File.WriteAllBytes(target, WpfThread.Wait(doc.SaveWithChangesAsync()));
        WpfThread.Wait(w.OpenFileAsync(target));
        doc = open[^1];
        var before = WpfThread.Wait(doc.Client!.ListPageAnnotationsAsync(0, CancellationToken.None)).Items.Single();
        Assert.Equal((13.5f, "Resistencia de 10 Ω", false), (before.FontSize, before.Contents, before.ForeignDrawing));

        Answer<FreeTextDialog>(w, dialog =>
        {
            var text = All<TextBox>(dialog).Single();
            Assert.Equal("Resistencia de 10 Ω", text.Text);
            Assert.Equal("Editar cuadro de texto", dialog.Title);
            var lists = All<ComboBox>(dialog).ToList();
            Assert.Equal($"{13.5} pt", lists[0].SelectedItem);
            Assert.Equal(5, lists[1].SelectedIndex); // «El que tiene»
            Assert.Contains("Ω", ById<TextBlock>(dialog, "letras-que-faltan").Text, StringComparison.Ordinal);
            Assert.False(ById<TextBlock>(dialog, "hecho-en-otro-programa").IsVisible);
            text.Text = "Resistencia \u0378"; // un código sin letra asignada, que ninguna fuente tiene: se avisa y no se deja aceptar
            WpfThread.Pump();
            Assert.False(All<Button>(dialog).Single(b => Equals(b.Content, "Guardar cambios")).IsEnabled);
            text.Text = "Resistencia de 22 Ω\r\ny otra línea";
            WpfThread.Pump();
            LookTests.Save(dialog, "139-editar-cuadro");
            Click(dialog, "Guardar cambios");
        });
        WpfThread.Wait(Call<Task>(w, "EditFreeTextAsync", doc, doc.Pages[0], before));
        var after = WpfThread.Wait(doc.Client!.ListPageAnnotationsAsync(0, CancellationToken.None)).Items.Single();
        Assert.Equal((13.5f, before.Rgb, before.Author, before.Created), (after.FontSize, after.Rgb, after.Author, after.Created));
        Assert.Equal("Resistencia de 22 Ω\ny otra línea", after.Contents.ReplaceLineEndings("\n"));
        Assert.Equal(before.Bounds.X, after.Bounds.X, 0.0005f);
        Assert.Equal(before.Bounds.Y, after.Bounds.Y, 0.0005f);

        // Sin cambios no queda nada pendiente que deshacer de más.
        Answer<FreeTextDialog>(w, dialog => Click(dialog, "Guardar cambios"));
        WpfThread.Wait(Call<Task>(w, "EditFreeTextAsync", doc, doc.Pages[0], after));
        Assert.Equal(after, WpfThread.Wait(doc.Client!.ListPageAnnotationsAsync(0, CancellationToken.None)).Items.Single());
        WpfThread.Wait(doc.UndoAnnotationAsync());
        Assert.Equal(before, WpfThread.Wait(doc.Client!.ListPageAnnotationsAsync(0, CancellationToken.None)).Items.Single());
        Assert.False(doc.CanUndo);
    });

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] keys);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    /// <summary>Ctrl y una letra en lo que tiene el teclado de esa ventana, por el mismo camino que una tecla de verdad: quien la reciba decide.</summary>
    private static void Ctrl(Window window, Key key)
    {
        var focus = Assert.IsAssignableFrom<UIElement>(FocusManager.GetFocusedElement(window));
        var keys = new byte[256];
        keys[0x11] = keys[0xA2] = 0x80;
        Assert.True(SetKeyboardState(keys));
        try
        {
            Assert.Equal(ModifierKeys.Control, Keyboard.Modifiers);
            var source = PresentationSource.FromVisual(window)!;
            var press = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            focus.RaiseEvent(press);
            if (!press.Handled) focus.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.KeyDownEvent });
        }
        finally
        {
            SetKeyboardState(new byte[256]);
        }
        WpfThread.Pump();
    }

    private static void Type(TextBox box, string text)
    {
        foreach (char c in text) TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, box, c.ToString()));
        WpfThread.Pump();
    }

    /// <summary>
    /// Doble clic en un cuadro ya guardado, con el teclado puesto antes en el número de página. Ctrl+Z y Ctrl+Y valen dentro de la ventana, sin dejar el cuadro vacío, y después
    /// en el documento, sin mover el cuadro.
    /// </summary>
    [Fact]
    public void ATextBoxSaved_IsUndoneAndRedoneWithTheKeyboard_InsideAndAfter() => With(1, (w, open) =>
    {
        var doc = open[0];
        WpfThread.Wait(doc.AddFreeTextAsync(doc.Pages[0], 0.2, 0.2, "Texto guardado", 14, 0x1F4FD8));
        string target = Path.Combine(_dir, "Con cuadro.pdf");
        File.WriteAllBytes(target, WpfThread.Wait(doc.SaveWithChangesAsync()));
        WpfThread.Wait(w.OpenFileAsync(target));
        doc = open[^1];
        var page = doc.Pages[0];
        AnnotationInfo Box() => WpfThread.Wait(doc.Client!.ListPageAnnotationsAsync(0, CancellationToken.None)).Items.Single();
        var before = Box();
        WpfThread.PumpUntil(() => doc.PageAnnotations(page) is not null);
        var pageBox = (TextBox)w.FindName("PageBox");
        pageBox.Focus();
        Assert.Same(pageBox, FocusManager.GetFocusedElement(w));

        // La página puede acomodarse, o armarse de nuevo, un momento después de abrir: se apunta hasta que esté quieta y el ratón, sobre el cuadro.
        FrameworkElement element = null!;
        Point Middle() => element.PointToScreen(new Point((before.Bounds.X + before.Bounds.Width / 2) * element.ActualWidth, (before.Bounds.Y + before.Bounds.Height / 2) * element.ActualHeight));
        WpfThread.PumpUntil(() =>
        {
            var shown = (Dictionary<PageViewModel, FrameworkElement>)typeof(MainWindow).GetField("_pageElements", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
            if (!shown.TryGetValue(page, out element!) || PresentationSource.FromVisual(element) is null) return false;
            var aim = Middle();
            Assert.True(SetCursorPos((int)aim.X, (int)aim.Y));
            WpfThread.Pump();
            return PresentationSource.FromVisual(element) is not null && Middle() == aim &&
                Call<AnnotationInfo?>(w, "MovableAt", doc, page, element, Mouse.GetPosition(element), false) is not null;
        }, "El ratón no llegó al cuadro.");
        var at = Middle();
        void Mouse_(RoutedEvent what, int clicks)
        {
            var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = what };
            typeof(MouseButtonEventArgs).GetProperty("ClickCount")!.GetSetMethod(nonPublic: true)!.Invoke(e, [clicks]);
            element.RaiseEvent(e);
        }
        Mouse_(UIElement.MouseLeftButtonDownEvent, 1);
        Mouse_(UIElement.MouseLeftButtonUpEvent, 1);
        Assert.NotSame(pageBox, FocusManager.GetFocusedElement(w));
        w.UpdateLayout();
        Assert.Equal(at, Middle()); // llevar el teclado al documento no mueve la página: el segundo clic cae en el mismo lugar

        Answer<FreeTextDialog>(w, dialog =>
        {
            var text = All<TextBox>(dialog).Single();
            Assert.Same(text, FocusManager.GetFocusedElement(dialog));
            Ctrl(dialog, Key.Z); // todavía no hay nada que deshacer
            Assert.Equal("Texto guardado", text.Text);
            Type(text, " y cambiado");
            Assert.Equal("Texto guardado y cambiado", text.Text);
            for (int i = 0; i < 30; i++) Ctrl(dialog, Key.Z);
            Assert.Equal("Texto guardado", text.Text);
            for (int i = 0; i < 30; i++) Ctrl(dialog, Key.Y);
            Assert.Equal("Texto guardado y cambiado", text.Text);
            Assert.False(doc.CanUndo); // nada de eso tocó el documento
            Click(dialog, "Guardar cambios");
        });
        Mouse_(UIElement.MouseLeftButtonDownEvent, 2); // vuelve cuando se cierra la ventana
        WpfThread.PumpUntil(() => doc.CanUndo);
        var after = Box();
        Assert.Equal("Texto guardado y cambiado", after.Contents);
        Assert.Equal((before.Bounds.X, before.Bounds.Y), (after.Bounds.X, after.Bounds.Y));

        for (int round = 0; round < 2; round++)
        {
            Ctrl(w, Key.Z);
            WpfThread.PumpUntil(() => doc.CanRedo);
            Assert.Equal(before, Box());
            Ctrl(w, Key.Y);
            WpfThread.PumpUntil(() => doc.CanUndo);
            Assert.Equal(after, Box());
        }

        // Desde el número de página también vale para el documento: ahí no hay nada escrito que deshacer.
        pageBox.Focus();
        Ctrl(w, Key.Z);
        WpfThread.PumpUntil(() => doc.CanRedo);
        Assert.Equal(before, Box());
    });

    [Fact]
    public void BeforeReplacingAFont_ItSaysWhichLettersAreMissing() => With(1, (w, open) =>
    {
        var doc = open[0];
        var page = doc.Pages[1];
        var serif = WpfThread.Wait(WindowsFonts.FindAsync("Georgia", false, false, "abc", CancellationToken.None))!;
        Assert.Equal("Georgia", serif.Name);
        WpfThread.Wait(doc.AddTextAsync(page, 0.1f, 0.5f, 0.6f, "Informe de ventas", null, false, new DocumentViewModel.FontPlan("", false, serif, null)));
        TextBlockInfo Block() => WpfThread.Wait(doc.GetTextBlocksAsync(page)).Single(b => b.Text.StartsWith("Informe", StringComparison.Ordinal));
        var block = Block();
        Assert.Contains("Georgia", block.FontName, StringComparison.OrdinalIgnoreCase);

        // La misma fuente, completa, está en Windows: no hay nada que preguntar.
        const string Spanish = "Informe de ventas: ñandú 12 €";
        var plan = WpfThread.Wait(doc.PlanFontAsync(page, block, Spanish));
        Assert.Equal((":ñú12€", true, "Georgia"), (string.Concat(plan.Missing.Where(c => c != 'a')), plan.Partial, plan.Only!.Name));
        Assert.Equal(false, Call<bool?>(w, "AskAboutLetters", block.FontName, plan, Spanish));

        // Una casilla no está en Georgia: hay que usar otra fuente, y se pregunta antes.
        const string Symbol = "Informe de ventas ☑ listo";
        plan = WpfThread.Wait(doc.PlanFontAsync(page, block, Symbol));
        Assert.Contains("☑", plan.Missing, StringComparison.Ordinal);
        Assert.Equal("Segoe UI Symbol", plan.Only!.Name);
        foreach (var (button, expected) in new (string, bool?)[] { ("Seguir editando", null), ("Todo el párrafo", false), ("Solo esas letras", true) })
        {
            Answer<MissingLettersDialog>(w, dialog =>
            {
                Assert.Contains("☑", string.Join(' ', All<TextBlock>(dialog).Select(t => t.Text)), StringComparison.Ordinal);
                Assert.Equal(Symbol, ById<TextBlock>(dialog, "muestra").Text);
                if (expected is null) LookTests.Save(dialog, "139-letras-que-faltan");
                Click(dialog, button);
            });
            Assert.Equal(expected, Call<bool?>(w, "AskAboutLetters", block.FontName, plan, Symbol));
        }
        var result = WpfThread.Wait(doc.ReplaceTextAsync(page, block, Symbol, true, plan, onlyMissing: true));
        Assert.Equal("Segoe UI Symbol", result.SubstituteFont);
        Assert.Equal((Symbol, block.FontName), (Block().Text, Block().FontName));
    });
}
