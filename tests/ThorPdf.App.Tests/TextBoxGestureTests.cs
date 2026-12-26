using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ThorPdf.App.ViewModels;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// Cuadros de texto con el ratón y el teclado de verdad: crear, cambiar, mover, cambiar de tamaño, eliminar, deshacer y rehacer. En cada paso se mira lo que tiene el PDF y lo que hay en
/// la ventana. En la beta.8 quedaban rectángulos azules sobre la página que ninguna tecla quitaba: el documento estaba bien y por eso ninguna prueba lo notaba.
/// </summary>
[Collection("Preferencias")]
public sealed class TextBoxGestureTests : ConversionWindow
{
    private const int Heavy = 20_000;

    private static void Same(LivePage.Box expected, LivePage.Box actual)
    {
        Assert.Equal(expected.Text, actual.Text);
        Assert.Equal((expected.FontSize, expected.Rgb), (actual.FontSize, actual.Rgb));
        Assert.Equal(expected.X, actual.X, 0.002);
        Assert.Equal(expected.Y, actual.Y, 0.002);
        Assert.Equal(expected.W, actual.W, 0.002);
        Assert.Equal(expected.H, actual.H, 0.002);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)] // la mano sigue moviéndose al soltar, que es lo normal
    [InlineData(Heavy, true)]
    public void MovingABox_ManyTimes_LeavesNothingOnThePage(int shapes, bool stillMoving)
    {
        using var page = new LivePage(_dir, UndoSequenceTests.Page(shapes));
        var empty = page.Look();
        page.AddBox(0.2, 0.25, "Texto ficticio");
        page.AssertClean("Al crear el cuadro");
        foreach (var (u, v) in ((double, double)[])[(0.5, 0.4), (0.35, 0.6), (0.55, 0.3)])
        {
            var before = page.Boxes().Single();
            var (from, to) = (page.Middle(before), page.At(u, v));
            if (stillMoving) page.DragAndKeepMoving(from, to);
            else page.Drag(from, to);
            page.WaitFor(() => page.Doc.CanUndo && !page.Doc.IsChanging, "No se movió.");
            page.AssertClean("Al soltar");
            page.Settle();
            var after = page.Boxes().Single();
            Assert.Equal(u, after.X + after.W / 2, 0.06);
            Assert.Equal(v, after.Y + after.H / 2, 0.06);
        }
        for (int i = 0; i < 4; i++)
        {
            page.Undo();
            page.AssertClean($"Con Ctrl+Z número {i + 1}");
        }
        LivePage.AssertSame(empty, page.Look(), "Al deshacer todo"); // la página, idéntica a como se abrió
    }

    [Theory]
    [InlineData("Esc")]
    [InlineData("ratón perdido")]
    [InlineData("Ctrl+Z")]
    [InlineData("rueda con Ctrl")]
    [InlineData("zoom")]
    [InlineData("girar")]
    [InlineData("herramienta")]
    [InlineData("página")]
    [InlineData("pestaña")]
    [InlineData("cerrar")]
    public void AnInterruptedMove_LeavesNothing_AndChangesNothing(string how)
    {
        using var page = new LivePage(_dir, UndoSequenceTests.Page(0, pages: 3));
        DocumentViewModel first = page.Doc;
        if (how == "pestaña")
        {
            page.Open("Otro.pdf", UndoSequenceTests.Page(0));
            page.Ui(() => ((TabControl)page.Window.FindName("Tabs")).SelectedItem = first);
            page.Settle();
        }
        page.AddBox(0.2, 0.25, "Texto ficticio");
        var before = page.Boxes().Single();
        var from = page.Middle(before);
        var to = page.At(0.5, 0.45);
        RealInput.Hold(from);
        RealInput.Move(from, to);
        page.WaitFor(() => page.Field("_movePreview") is not null, "No empezó a moverse."); // si no se arrastra de verdad, esta prueba no diría nada

        Interrupt(page, how);
        RealInput.PutCursor(new Point(to.X + 30, to.Y + 20)); // el botón sigue apretado y la mano, en movimiento
        page.AssertClean($"Interrumpido con «{how}», todavía con el botón apretado");
        RealInput.Release();
        page.AssertClean($"Interrumpido con «{how}» y ya con el botón suelto");
        if (how == "cerrar") return;
        if (how == "pestaña") page.Ui(() => ((TabControl)page.Window.FindName("Tabs")).SelectedItem = first);
        if (how == "página") page.Ui(() => page.Window.GoToPage(1));
        if (how == "girar") page.Call("RotateView", -1);
        page.Settle();
        page.AssertClean("Al volver");
        if (how == "Ctrl+Z")
        {
            Assert.Empty(page.Boxes()); // deshizo lo último de verdad, que era crearlo
            page.Redo();
        }
        Same(before, page.Boxes().Single());

        // Y se puede mover otra vez.
        page.ChooseTool("None");
        page.DragAndKeepMoving(page.Middle(before), page.At(0.5, 0.4));
        page.WaitFor(() => !page.Doc.IsChanging, "No se movió.");
        page.Settle();
        page.AssertClean("Después de moverlo otra vez");
        Assert.NotEqual(before.X, page.Boxes().Single().X, 0.02);
    }

    [Theory]
    [InlineData("Rectangle", "Esc")]
    [InlineData("Rectangle", "ratón perdido")]
    [InlineData("Rectangle", "zoom")]
    [InlineData("Rectangle", "herramienta")]
    [InlineData("Rectangle", "página")]
    [InlineData("Ink", "ratón perdido")]
    [InlineData("Redact", "herramienta")]
    [InlineData("FormField", "zoom")]
    public void AnInterruptedDrawing_LeavesNothing_AndAddsNothing(string tool, string how)
    {
        using var page = new LivePage(_dir, UndoSequenceTests.Page(0, pages: 3));
        page.ChooseTool(tool);
        var (from, to) = (page.At(0.2, 0.3), page.At(0.5, 0.45));
        RealInput.Hold(from);
        RealInput.Move(from, to);
        page.WaitFor(() => page.Field("_drawPreview") is not null, "No empezó a dibujar.");
        Interrupt(page, how);
        RealInput.PutCursor(new Point(to.X + 30, to.Y + 20));
        page.AssertClean($"«{tool}» interrumpido con «{how}», todavía con el botón apretado");
        RealInput.Release();
        page.AssertClean($"«{tool}» interrumpido con «{how}»");
        Assert.Empty(page.Boxes());
        Assert.False(page.Ui(() => page.Doc.CanUndo));
        Assert.Equal(0, page.Ui(() => page.Doc.RedactionCount));
    }

    [Theory]
    [InlineData("Esc")]
    [InlineData("ratón perdido")]
    [InlineData("zoom")]
    [InlineData("herramienta")]
    public void AnInterruptedParagraph_GoesBack_AndChangesNothing(string how)
    {
        using var page = new LivePage(_dir, UndoSequenceTests.Page(0, pages: 3));
        page.Call("EditText_Click", page.Window, new RoutedEventArgs());
        page.WaitFor(() => page.Doc.Pages[0].TextBlocks.Count == 1, "No se marcó el párrafo.");
        page.Settle();
        var block = page.Ui(() => page.Doc.Pages[0].TextBlocks[0]);
        var info = block.Info;
        Point Grip() => page.Ui(() =>
        {
            var grip = Every<Border>(page.Window).Single(b => b.Name == "GripArea" && b.DataContext == page.Doc.Pages[0].TextBlocks[0]);
            return grip.PointToScreen(new Point(grip.ActualWidth / 2, grip.ActualHeight / 2));
        });
        var from = Grip();
        var to = new Point(from.X + 90, from.Y + 70);
        RealInput.Hold(from);
        RealInput.Move(from, to);
        page.WaitFor(() => block.IsDragging, "No empezó a moverse.");
        Interrupt(page, how);
        page.AssertClean($"El párrafo interrumpido con «{how}», todavía con el botón apretado");
        RealInput.Release();
        page.AssertClean($"El párrafo interrumpido con «{how}»");
        Assert.False(page.Ui(() => page.Doc.CanUndo));
        page.Settle();
        var back = Grip();
        if (how != "zoom") Assert.True((back - from).Length < 3, $"Quedó corrido: {from} → {back}");
        Assert.Equal((info.X, info.Y), page.Ui(() => (page.Doc.Pages[0].TextBlocks[0].Info.X, page.Doc.Pages[0].TextBlocks[0].Info.Y)));
    }

    private static void Interrupt(LivePage page, string how)
    {
        switch (how)
        {
            case "Esc": RealInput.Press(RealInput.Escape); break;
            case "ratón perdido": page.Ui(() => { Mouse.Capture(null); }); break; // como al aparecer otra ventana
            case "Ctrl+Z": RealInput.WithControl(RealInput.Z); break;
            case "rueda con Ctrl": RealInput.Wheel(up: true, control: true); break;
            case "zoom": page.Ui(() => NavigationCommands.IncreaseZoom.Execute(null, page.Window)); break;
            case "girar": page.Call("RotateView", 1); break;
            case "herramienta": page.ChooseTool("Note"); break;
            case "página": page.Ui(() => page.Window.GoToPage(3)); break;
            case "pestaña": page.Ui(() => { var tabs = (TabControl)page.Window.FindName("Tabs"); tabs.SelectedIndex = 1 - tabs.SelectedIndex; }); break;
            case "cerrar":
                page.Ui(() => AppCommands.CloseTab.Execute(null, page.Window));
                page.WaitFor(() => ((TabControl)page.Window.FindName("Tabs")).Items.Count == 0, "No se cerró.");
                break;
            default: throw new ArgumentException(how);
        }
        Thread.Sleep(100);
    }

    /// <summary>Todo lo que se hace con un cuadro de texto, un paso tras otro: cada uno se deshace y se rehace, y después todos juntos, de a uno y sin esperar.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(Heavy)]
    public void EveryStepOfABox_IsUndoneAndRedone_AloneAndInARow(int shapes)
    {
        using var page = new LivePage(_dir, UndoSequenceTests.Page(shapes));
        List<LivePage.State> states = [page.Look()];
        void Step(string what, Action act)
        {
            act();
            page.WaitFor(() => page.Doc.CanUndo && !page.Doc.IsChanging && !page.Doc.CanRedo, $"No se pudo {what}.");
            page.AssertClean($"Al {what}");
            var now = page.Look();
            Assert.NotNull(LivePage.Difference(states[^1], now));
            page.Undo();
            page.AssertClean($"Al deshacer {what}");
            LivePage.AssertSame(states[^1], page.Look(), $"Al deshacer {what}");
            page.Redo();
            page.AssertClean($"Al rehacer {what}");
            LivePage.AssertSame(now, page.Look(), $"Al rehacer {what}");
            states.Add(now);
        }
        LivePage.Box Only() => page.Boxes().Single();

        Step("crear", () => page.AddBox(0.2, 0.25, "Texto ficticio"));
        var created = Only();
        Step("cambiar el texto", () => page.EditBox(Only(), " y cambiado"));
        var edited = Only();
        Assert.Equal("Texto ficticio y cambiado", edited.Text.TrimEnd());
        Assert.Equal((created.X, created.Y, created.FontSize, created.Rgb), (edited.X, edited.Y, edited.FontSize, edited.Rgb));
        Step("mover", () => page.DragAndKeepMoving(page.Middle(Only()), page.At(0.5, 0.5)));
        var moved = Only();
        Assert.Equal(edited.Text, moved.Text);
        Assert.Equal((edited.W, edited.H), (moved.W, moved.H), new Close(0.002));
        Assert.True(moved.Y > edited.Y + 0.15, $"{edited} → {moved}");
        Step("cambiar el tamaño", () =>
        {
            var corner = page.Corner(Only());
            page.DragAndKeepMoving(corner, new Point(corner.X + 70, corner.Y + 10));
        });
        var sized = Only();
        Assert.Equal(moved.Text, sized.Text);
        Assert.Equal((moved.X, moved.Y), (sized.X, sized.Y), new Close(0.002));
        Assert.True(sized.W > moved.W + 0.03, $"{moved} → {sized}");
        Step("eliminar", () => WpfThread.Run(() => WpfThread.Wait(page.Doc.DeleteCommentAsync(page.Doc.PageAnnotations(page.Doc.Pages[0])!.Single()))));
        Assert.Empty(page.Boxes());
        LivePage.AssertSame(states[0], states[^1], "Al eliminarlo"); // sin el cuadro, la página se ve como al abrirla

        // Hacia atrás y hacia adelante, mirando cada estado. Dos veces con la página liviana; con la pesada, una, y otra más abajo sin esperar.
        for (int round = 0; round < (shapes == 0 ? 2 : 1); round++)
        {
            for (int i = states.Count - 2; i >= 0; i--)
            {
                page.Undo();
                LivePage.AssertSame(states[i], page.Look(), $"Vuelta {round + 1}, hacia atrás hasta {i}");
            }
            Assert.False(page.Ui(() => page.Doc.CanUndo));
            for (int i = 1; i < states.Count; i++)
            {
                page.Redo();
                LivePage.AssertSame(states[i], page.Look(), $"Vuelta {round + 1}, hacia adelante hasta {i}");
            }
            Assert.False(page.Ui(() => page.Doc.CanRedo));
            page.AssertClean("Después de recorrer todo");
        }

        // Y sin esperar a ver el efecto de cada una.
        for (int i = 0; i < 5; i++) RealInput.WithControl(RealInput.Z);
        page.WaitFor(() => !page.Doc.CanUndo && page.Doc.CanRedo && !page.Doc.IsChanging, "No se deshizo todo.");
        LivePage.AssertSame(states[0], page.Look(), "Al deshacer todo sin esperar");
        for (int i = 0; i < 4; i++) RealInput.WithControl(RealInput.Y);
        page.WaitFor(() => page.Doc.CanUndo && !page.Doc.IsChanging && page.Doc.PageAnnotations(page.Doc.Pages[0]) is [{ } box] && Math.Abs(box.Bounds.Width - sized.W) < 0.002, "No se rehízo todo menos eliminar.");
        LivePage.AssertSame(states[4], page.Look(), "Al rehacer sin esperar");
        page.AssertClean("Al terminar");

        // En el archivo, solo el cuadro: ni copias ni nada provisional.
        Same(sized, Assert.Single(page.SavedBoxes()));
        Assert.True(page.Slowest < TimeSpan.FromSeconds(3), $"La ventana estuvo {page.Slowest.TotalSeconds:0.0} s sin responder.");
        DocumentNoticesTests.Report($"Cuadro de texto, {(shapes == 0 ? "página liviana" : "página pesada")}: la ventana tardó como máximo {page.Slowest.TotalMilliseconds:0} ms en responder durante toda la secuencia");
    }

    private sealed class Close(double tolerance) : IEqualityComparer<(double, double)>
    {
        public bool Equals((double, double) a, (double, double) b) => Math.Abs(a.Item1 - b.Item1) <= tolerance && Math.Abs(a.Item2 - b.Item2) <= tolerance;
        public int GetHashCode((double, double) value) => 0;
    }
}
