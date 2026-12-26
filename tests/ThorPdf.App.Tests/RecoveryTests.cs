using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ThorPdf.App;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Xunit;
using IOPath = System.IO.Path;

namespace ThorPdf.App.Tests;

/// <summary>
/// Lo que no se había guardado sobrevive a una caída del motor (se termina su proceso de verdad) y Windows no se apaga sin
/// avisar; y los caminos que faltaba automatizar: OCR y Ctrl+Z con un párrafo a medio escribir.
/// </summary>
public sealed partial class UnfinishedParagraphTests
{
    private static byte[] Picture(DocumentViewModel doc, int page)
    {
        var render = doc.Client!.RenderAsync(new RenderPageRequest(page, 500, 700, 0), CancellationToken.None);
        WpfThread.Wait(render);
        return render.Result.Pixels.AsSpan(render.Result.Offset, render.Result.ByteCount).ToArray();
    }

    private static string[] Comments(DocumentViewModel doc)
    {
        var list = doc.Client!.ListAnnotationsAsync(CancellationToken.None);
        WpfThread.Wait(list);
        return [.. list.Result.Items.Select(i => i.ToString())];
    }

    private static bool Contains(DocumentViewModel doc, int page, string text)
    {
        var read = doc.GetTextBlocksAsync(doc.Pages[page]);
        WpfThread.Wait(read);
        return read.Result.Any(b => b.Text.Contains(text, StringComparison.Ordinal));
    }

    /// <summary>Termina el proceso del motor, como una caída, y espera a que THOR se dé cuenta.</summary>
    private static void Crash(DocumentViewModel doc)
    {
        using (var engine = Process.GetProcessById(doc.EngineProcessId!.Value)) { engine.Kill(); engine.WaitForExit(); }
        WpfThread.Wait(doc.LoadCommentsAsync()); // cualquier pedido lo descubre
        WpfThread.PumpUntil(() => doc.EngineStopped);
    }

    [Fact]
    public void Crash_ReopeningRecoversEveryUnsavedChange() => WithParagraph(MessageBoxResult.Yes, s =>
    {
        var doc = s.Editing;
        s.ClickTab(s.First); // aplica el párrafo
        s.ClickTab(doc);
        Change(doc);
        WpfThread.Wait(doc.AddStampAsync(doc.Pages[0], StampKind.Approved, 0.5, 0.2, 0xE0322D));
        WpfThread.Wait(doc.AddShapeAsync(doc.Pages[1], ShapeKind.Rectangle, 0.2, 0.2, 0.6, 0.5, 0x2457D6, 3));
        WpfThread.Wait(doc.UndoAnnotationAsync());
        WpfThread.Wait(doc.AddInkAsync(doc.Pages[1], [(0.1, 0.1), (0.3, 0.4), (0.6, 0.3)], 0xE0322D, 4));
        WpfThread.Wait(doc.AddTextAsync(doc.Pages[1], 0.1f, 0.7f, 0.5f, "Párrafo agregado: ñandú", null, true));
        string photo = IOPath.Combine(_dir, "foto.png");
        File.WriteAllBytes(photo, Png());
        WpfThread.Wait(doc.AddImageAsync(doc.Pages[1], 0.6f, 0.75f, 0.2f, File.ReadAllBytes(photo), false));
        WpfThread.Wait(doc.RotatePageAsync(doc.Pages[1], 1));
        s.Settle();
        s.Window.GoToPage(2);
        s.Settle();
        var before = (Comments(doc), Picture(doc, 0), Picture(doc, 1), doc.Pages[1].WidthPt, doc.Zoom, doc.CurrentPage, doc.CanUndoAnnotation);
        int engine = doc.EngineProcessId!.Value;

        Crash(doc);
        Assert.Contains("siguen en la memoria", doc.Error, StringComparison.Ordinal);
        Assert.True(WaitFor(s.Window.ReopenDocumentAsync(doc)));
        s.Settle();

        Assert.Contains(doc, s.Documents); // la misma pestaña
        Assert.False(doc.EngineStopped);
        Assert.Null(doc.Error);
        Assert.NotEqual(engine, doc.EngineProcessId);
        Assert.True(doc.HasUnsavedChanges);
        Assert.Equal(before.Item1, Comments(doc));
        Assert.True(before.Item2.AsSpan().SequenceEqual(Picture(doc, 0)), "La página 1 no quedó igual.");
        Assert.True(before.Item3.AsSpan().SequenceEqual(Picture(doc, 1)), "La página 2 no quedó igual.");
        Assert.Equal((before.WidthPt, before.Zoom, before.CurrentPage, before.CanUndoAnnotation), (doc.Pages[1].WidthPt, doc.Zoom, doc.CurrentPage, doc.CanUndoAnnotation));
        Assert.True(Contains(doc, 0, "todavía no se aplicó"));

        // Sigue siendo un documento normal: se deshace, se guarda y, guardado, ya no hay nada que repetir.
        int comments = Comments(doc).Length;
        WpfThread.Wait(doc.UndoAnnotationAsync());
        Assert.Equal(comments - 1, Comments(doc).Length);
        var save = doc.SaveWithChangesAsync();
        WpfThread.Wait(save);
        string saved = IOPath.Combine(_dir, "Guardado.pdf");
        File.WriteAllBytes(saved, save.Result);
        doc.MarkSaved(saved);
        Assert.Empty(doc.Changes.Steps);
        Change(doc);
        s.Window.AskBeforeReopening = _ => MessageBoxResult.Yes; // segunda caída seguida
        Crash(doc);
        Assert.True(WaitFor(s.Window.ReopenDocumentAsync(doc)));
        Assert.Equal(comments, Comments(doc).Length); // lo guardado más la nota nueva
        Assert.True(Contains(doc, 0, "todavía no se aplicó"));
    });

    private static byte[] Png()
    {
        var pixels = new byte[60 * 40 * 3];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i * 7);
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(60, 40, 96, 96, System.Windows.Media.PixelFormats.Rgb24, null, pixels, 180);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(bitmap) } };
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    [Fact]
    public void Crash_ReopeningKeepsTheParagraphBeingWritten() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        Change(s.Editing);
        Crash(s.Editing);
        s.Settle();
        s.AssertUntouched(0, unsaved: true);
        var copy = All<Button>(s.Window).Single(b => Equals(b.Content, "Copiar el párrafo que estaba escribiendo"));
        Assert.True(copy.IsVisible);
        LookTests.Save(s.Window, "beta3-recuperacion");
        Assert.True(WaitFor(s.Window.ReopenDocumentAsync(s.Editing)));
        s.Settle();
        s.AssertUntouched(0, unsaved: true);
        Assert.False(copy.IsVisible);
        Assert.Single(Comments(s.Editing));

        // Y ahora sí se puede aplicar.
        Call(s, "TextApply_Click");
        s.Settle();
        Assert.Null(Field<TextBlockOverlay?>(s.Window, "_editingBlock"));
        Assert.True(Contains(s.Editing, 0, "todavía no se aplicó"));
    });

    /// <summary>Si un cambio no se puede repetir, queda todo lo anterior y se avisa.</summary>
    [Fact]
    public void Crash_WhenAChangeCannotBeRepeated_KeepsThePreviousOnes_AndSaysSo() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        string? warning = null;
        s.Window.Warn = text => warning = text;
        Change(s.Editing);
        s.Editing.Changes.Add(new ChangeStep(MessageType.DeleteAnnotation, () => MessageCodec.Encode(new DeleteAnnotationRequest(0, 99, 1)), 12));
        Change(s.Editing);
        Crash(s.Editing);
        Assert.True(WaitFor(s.Window.ReopenDocumentAsync(s.Editing)));
        Assert.Contains("primeros 1 de 3", warning, StringComparison.Ordinal);
        Assert.Single(Comments(s.Editing));
        Assert.Single(s.Editing.Changes.Steps);
        s.AssertUntouched(0, unsaved: true);
    });

    [Fact]
    public void Crash_WhenTheChangesWereTooLarge_SaysTheyWereLost() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        long limit = ChangeLog.MaxBytes;
        try
        {
            ChangeLog.MaxBytes = 100;
            Change(s.First);
        }
        finally
        {
            ChangeLog.MaxBytes = limit;
        }
        Crash(s.First);
        Assert.Contains("se perdieron", s.First.Error, StringComparison.Ordinal);
        Assert.True(WaitFor(s.Window.ReopenDocumentAsync(s.First)));
        Assert.False(s.First.HasUnsavedChanges);
        Assert.Empty(Comments(s.First));
        Change(s.First); // desde aquí vuelven a conservarse
        Assert.Single(s.First.Changes.Steps);
        s.AssertUntouched(0);
    });

    /// <summary>Si vuelve a caer enseguida, se puede elegir reabrir sin los cambios (por si son la causa).</summary>
    [Fact]
    public void Crash_Again_LetsChooseWithoutTheChanges() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        var answers = new Queue<MessageBoxResult>([MessageBoxResult.Cancel, MessageBoxResult.No]);
        s.Window.AskBeforeReopening = changes => { Assert.True(changes); return answers.Dequeue(); };
        Change(s.Editing);
        Crash(s.Editing);
        Assert.True(WaitFor(s.Window.ReopenDocumentAsync(s.Editing)));
        Crash(s.Editing);
        Assert.False(WaitFor(s.Window.ReopenDocumentAsync(s.Editing)));
        s.AssertUntouched(0, unsaved: true);
        Assert.True(WaitFor(s.Window.ReopenDocumentAsync(s.Editing)));
        var fresh = (DocumentViewModel)s.Tabs.SelectedItem;
        Assert.NotSame(s.Editing, fresh);
        Assert.Equal(s.Editing.FilePath, fresh.FilePath);
        Assert.False(fresh.HasUnsavedChanges);
        Assert.Empty(answers);
    });

    private static bool WaitFor(Task<bool> task)
    {
        WpfThread.Wait(task);
        return task.Result;
    }

    // ---------------------------------------------------------------- Apagado de Windows

    private delegate bool WindowVisitor(nint window, nint data);

    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint thread, WindowVisitor visit, nint data);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    /// <summary>Lo que hace Windows al apagarse: pregunta a todas las ventanas de la aplicación.</summary>
    /// <returns>Si alguna pidió esperar.</returns>
    private static bool AskToEndSession()
    {
        const uint WM_QUERYENDSESSION = 0x0011;
        // La ventana oculta con la que WPF atiende el apagado: la crea Run(), que aquí no se usa.
        typeof(Application).GetMethod("EnsureHwndSource", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(Application.Current, null);
        var windows = new List<nint>();
        EnumThreadWindows(GetCurrentThreadId(), (window, _) => { windows.Add(window); return true; }, 0);
        return windows.Any(window => SendMessage(window, WM_QUERYENDSESSION, 0, 0) == 0);
    }

    [Fact]
    public void ShuttingDownWindows_WithUnsavedWork_IsAskedToWait() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        Assert.False(s.Window.AllowSessionEnd());
        Assert.True(AskToEndSession());
        s.Settle();
        s.AssertUntouched(0); // sin preguntas encima de la pantalla de Windows
        Assert.False(Application.Current.Dispatcher.HasShutdownStarted);
        _ = SendMessage(new System.Windows.Interop.WindowInteropHelper(s.Window).Handle, 0x0016, 0, 0); // el usuario volvió sin apagar
        s.AssertUntouched(0);

        Call(s, "TextCancel_Click");
        Assert.True(s.Window.AllowSessionEnd()); // nada que perder: Windows sigue
        Change(s.First);
        Assert.False(s.Window.AllowSessionEnd());
    });

    // ---------------------------------------------------------------- Ctrl+Z

    [Fact]
    public void Undo_OutsideTheBox_KeepsTheParagraph() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        // Un cambio anterior ya aplicado, y otro párrafo a medio escribir.
        Call(s, "TextApply_Click");
        s.Settle();
        var page = s.Editing.Pages[0];
        WpfThread.PumpUntil(() => page.TextBlocks.Count > 1);
        s.Block = page.TextBlocks[1];
        var frame = All<System.Windows.Shapes.Rectangle>(s.Window).Single(r => r.Name == "Frame" && r.DataContext == s.Block);
        frame.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        WpfThread.Pump();
        s.Editor = All<TextBox>(s.Window).Single(t => t.Name == "Editor" && t.DataContext == s.Block);
        s.Editor.Text = Typed;
        s.Editor.CaretIndex = 7;

        Assert.False(s.Window.HandleUndoKey(Key.Z, ModifierKeys.Control, s.Editor)); // dentro del cuadro, lo deshace el cuadro
        Assert.True(s.Window.HandleUndoKey(Key.Z, ModifierKeys.Control, s.Strip));
        s.Settle();
        s.AssertUntouched(0, unsaved: true);
        ApplicationCommands.Undo.Execute(null, (IInputElement)s.Window.FindName("RootGrid")); // el botón Deshacer
        s.Settle();
        s.AssertUntouched(0, unsaved: true);

        // Sin nada a medio escribir, deshace el cambio anterior.
        Call(s, "TextCancel_Click");
        Assert.True(s.Window.HandleUndoKey(Key.Z, ModifierKeys.Control, s.Strip));
        s.Settle();
        Assert.False(s.Editing.HasUnsavedChanges);
        Assert.False(Contains(s.Editing, 0, "todavía no se aplicó"));
    });

    // ---------------------------------------------------------------- OCR

    /// <summary>En la compilación el OCR está siempre; en otro equipo, solo si se descargó.</summary>
    private static bool OcrReady
    {
        get
        {
            bool ready = File.Exists(IOPath.Combine(AppContext.BaseDirectory, "ocr", "libtesseract-5.dll"));
            Assert.True(ready || Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is not { Length: > 0 }, "La compilación no copió el OCR.");
            return ready;
        }
    }

    /// <summary>Sigue a quien usa la ventana de OCR: elige todo el documento, pulsa «Reconocer texto» y, al ver el resultado, lo agrega.</summary>
    private static DispatcherTimer DriveOcr(Action opened)
    {
        bool started = false, added = false;
        return new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Normal, (_, _) =>
        {
            if (Application.Current.Windows.OfType<OcrWindow>().FirstOrDefault() is not { IsLoaded: true } window) return;
            if (started)
            {
                if (added || !window.State.CanAdd) return;
                added = true;
                All<Button>(window).Single(b => Equals(b.Content, "Agregar al documento")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return;
            }
            started = true;
            opened();
            All<RadioButton>(window).Single(r => Equals(r.Content, "Todo el documento")).IsChecked = true;
            All<Button>(window).Single(b => Equals(b.Content, "Reconocer texto")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }, Dispatcher.CurrentDispatcher);
    }

    [Fact]
    public void Ocr_Cancel_KeepsTheText_AndDoesNotStart() => WithParagraph(MessageBoxResult.Cancel, s =>
    {
        if (!OcrReady) return;
        int opened = 0;
        var driver = DriveOcr(() => opened++);
        Call(s, "Ocr_Click");
        driver.Stop();
        Assert.Equal(0, opened);
        s.AssertUntouched(1);
    });

    [Fact]
    public void Ocr_AppliesTheParagraph_AndItsResultSurvivesACrash()
    {
        if (!OcrReady) return;
        EngineMemoryExperiment.WriteIllustrated(IOPath.Combine(_dir, "Dos.pdf"), 2, withText: true, EngineMemoryExperiment.ScannedSheet()); // la segunda página, solo escaneada
        WithParagraph(MessageBoxResult.Yes, OcrThenCrash);
    }

    private static void OcrThenCrash(Scene s)
    {
        int opened = 0;
        var driver = DriveOcr(() => opened++);
        Call(s, "Ocr_Click");
        WpfThread.PumpUntil(() => opened == 1 && !Application.Current.Windows.OfType<OcrWindow>().Any(), "El OCR no terminó.");
        driver.Stop();
        s.Settle();
        Assert.Equal(1, s.Asked);
        Assert.True(s.Editing.HasUnsavedChanges);
        Assert.True(s.Editing.Changes.IsRebased);
        string Text(int page = 0)
        {
            var read = s.Editing.Client!.ExtractTextAsync(page, CancellationToken.None);
            WpfThread.Wait(read);
            return read.Result;
        }
        string text = Text();
        Assert.True(text.Contains("se aplicó", StringComparison.Ordinal), text);
        string recognized = Text(1);
        Assert.Contains("450000", recognized, StringComparison.Ordinal);
        Change(s.Editing);
        Crash(s.Editing);
        Assert.True(WaitFor(s.Window.ReopenDocumentAsync(s.Editing)));
        Assert.Equal(text, Text());
        Assert.Equal(recognized, Text(1));
        Assert.Single(Comments(s.Editing));
        Assert.True(s.Editing.HasUnsavedChanges);
    }
}
