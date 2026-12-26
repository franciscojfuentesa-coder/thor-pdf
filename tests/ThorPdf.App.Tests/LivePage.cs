using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Ipc;
using Xunit;
using Path = System.IO.Path;

namespace ThorPdf.App.Tests;

/// <summary>
/// La ventana de THOR abierta y activa, usada desde fuera de su hilo con el ratón y el teclado de verdad, y cómo mirar las tres cosas que importan: lo que tiene el PDF, lo que se ve
/// en la página y si quedó algún elemento provisional encima.
/// </summary>
internal sealed class LivePage : IDisposable
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

    private readonly string _dir;
    private ObservableCollection<DocumentViewModel> _open = null!;

    public MainWindow Window { get; private set; } = null!;
    public DocumentViewModel Doc { get; private set; } = null!;

    /// <summary>La espera más larga del hilo de la ventana: si se bloquea, aquí se nota.</summary>
    public TimeSpan Slowest { get; private set; }

    /// <summary>Un cuadro de texto como está en el PDF.</summary>
    public sealed record Box(string Text, double X, double Y, double W, double H, float FontSize, int Rgb);

    /// <summary>Los cuadros del PDF y los puntos de la página como se ve, con todo lo que tenga encima.</summary>
    public sealed record State(string Boxes, byte[] Seen, int Width);

    /// <summary>
    /// Deshacer un cambio de tamaño puede dejar el borde suavizado de alguna letra uno o dos niveles distinto, de 255: es redondeo, y no se ve. El rectángulo de arrastre tiñe la
    /// página en más de treinta.
    /// </summary>
    private const int Rounding = 8;

    /// <summary>Dónde y cuánto se diferencian dos estados de la página; null si se ven iguales.</summary>
    public static string? Difference(State a, State b)
    {
        if (a.Boxes != b.Boxes) return $"Cuadros: «{a.Boxes}» y «{b.Boxes}»";
        if (a.Width != b.Width || a.Seen.Length != b.Seen.Length) return $"Tamaño: {a.Width} y {b.Width}";
        int count = 0, most = 0, left = int.MaxValue, top = int.MaxValue, right = 0, bottom = 0;
        for (int i = 0; i < a.Seen.Length; i++)
        {
            int apart = Math.Abs(a.Seen[i] - b.Seen[i]);
            if (apart <= Rounding) continue;
            int x = i / 4 % a.Width, y = i / 4 / a.Width;
            (count, most) = (count + 1, Math.Max(most, apart));
            (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        }
        return count == 0 ? null : $"{count} valores distintos, hasta {most} de 255, entre ({left}, {top}) y ({right}, {bottom})";
    }

    public static void AssertSame(State expected, State actual, string when) => Assert.True(Difference(expected, actual) is null, $"{when}, la página no quedó igual. {Difference(expected, actual)}");

    public LivePage(string dir, byte[] pdf)
    {
        _dir = dir;
        WpfThread.Run(() =>
        {
            Localization.Install();
            ThorTheme.Refresh(Application.Current);
            Window = new MainWindow { AskBeforeExit = _ => MessageBoxResult.Yes, AskBeforeClosing = _ => MessageBoxResult.No, WindowState = WindowState.Maximized };
            _open = (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", Any)!.GetValue(Window)!;
            Window.Show();
            Window.Activate();
        });
        Doc = Open("Ficticio.pdf", pdf);
        Settle();
    }

    public DocumentViewModel Open(string name, byte[] pdf)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, pdf);
        WpfThread.Run(() => WpfThread.Wait(Window.OpenFileAsync(path)));
        return Ui(() => _open[^1]);
    }

    public T Ui<T>(Func<T> read)
    {
        var clock = Stopwatch.StartNew();
        var value = Application.Current.Dispatcher.Invoke(read);
        if (clock.Elapsed > Slowest) Slowest = clock.Elapsed;
        return value;
    }

    public void Ui(Action act) => Ui(() => { act(); return 0; });

    public void WaitFor(Func<bool> done, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!Ui(done))
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(40), $"{what} Estado: «{Ui(() => ((TextBlock)Window.FindName("StatusText")).Text)}»");
            Thread.Sleep(20);
        }
    }

    public object? Call(string method, params object?[] args) => Ui(() => typeof(MainWindow).GetMethod(method, Any)!.Invoke(Window, args));

    public object? Field(string name) => Ui(() => typeof(MainWindow).GetField(name, Any)!.GetValue(Window));

    public void ChooseTool(string tool)
    {
        var method = typeof(MainWindow).GetMethod("SetTool", Any)!;
        Ui(() => { method.Invoke(Window, [Enum.Parse(method.GetParameters()[0].ParameterType, tool)]); });
    }

    // ------------------------------------------------------------ La página

    private FrameworkElement? Shown(int page = 0) =>
        ((Dictionary<PageViewModel, FrameworkElement>)typeof(MainWindow).GetField("_pageElements", Any)!.GetValue(Window)!).GetValueOrDefault(Doc.Pages[page]);

    /// <summary>Espera a que la página esté dibujada y a que no quede ningún cambio en camino.</summary>
    public void Settle()
    {
        bool Still() => Doc.Pages[0] is { IsRendering: false, IsThumbRendering: false, Image: not null } && !Doc.IsDrawing && !Doc.IsChanging && Shown() is { IsVisible: true } &&
                        Doc.PageAnnotations(Doc.Pages[0]) is not null;
        for (int still = 0; still < 8; still = Ui(Still) ? still + 1 : 0)
        {
            WaitFor(Still, "La página no terminó de dibujarse.");
            Thread.Sleep(30);
        }
    }

    /// <summary>Un lugar de la página (en fracciones), en píxeles de la pantalla.</summary>
    public Point At(double u, double v) => Ui(() => Shown()!.PointToScreen(new Point(u * Shown()!.ActualWidth, v * Shown()!.ActualHeight)));

    public Box[] Boxes(DocumentViewModel? doc = null)
    {
        AnnotationInfo[] items = [];
        WpfThread.Run(() => items = WpfThread.Wait((doc ?? Doc).Client!.ListPageAnnotationsAsync(0, CancellationToken.None)).Items);
        Assert.All(items, i => Assert.Equal(3, i.Subtype)); // en el PDF solo hay cuadros de texto, nada provisional
        return [.. items.Select(i => new Box(i.Contents, i.Bounds.X, i.Bounds.Y, i.Bounds.Width, i.Bounds.Height, i.FontSize, i.Rgb))];
    }

    public Point Middle(Box box) => At(box.X + box.W / 2, box.Y + box.H / 2);

    /// <summary>Dentro de la esquina que cambia el tamaño.</summary>
    public Point Corner(Box box)
    {
        var at = At(box.X + box.W, box.Y + box.H);
        return new Point(at.X - 4, at.Y - 4);
    }

    public State Look()
    {
        RealInput.PutCursor(At(0.97, 0.97)); // lejos, para que el cursor no resalte nada
        Settle();
        string boxes = string.Join('\n', Boxes().Select(b => b.ToString()));
        return Ui(() =>
        {
            var element = Shown()!;
            var picture = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            var brush = new DrawingVisual();
            using (var dc = brush.RenderOpen()) dc.DrawRectangle(new VisualBrush(element), null, new Rect(0, 0, element.ActualWidth, element.ActualHeight));
            picture.Render(brush);
            byte[] pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
            picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
            return new State(boxes, pixels, picture.PixelWidth);
        });
    }

    // ------------------------------------------------------------ Lo provisional

    /// <summary>
    /// Todo lo que las herramientas dibujan encima mientras se arrastra: no pertenece a la plantilla de la página, así que se reconoce por ser una figura puesta directamente en ella.
    /// Se mira en todas las páginas que hay en pantalla, por el árbol lógico y por el visual, y también quién tiene tomado el ratón.
    /// </summary>
    public string[] Leftovers() => Ui(() =>
    {
        List<string> found = [];
        var pages = (Dictionary<FrameworkElement, PageViewModel>)typeof(MainWindow).GetField("_elementPage", Any)!.GetValue(Window)!;
        foreach (var (element, page) in pages)
        {
            if (((Border)element).Child is not Panel panel) continue;
            foreach (var shape in panel.Children.OfType<Shape>()) found.Add($"página {page.Index + 1}: {Describe(shape)}");
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(panel); i++)
            {
                if (VisualTreeHelper.GetChild(panel, i) is Shape shape && !panel.Children.Contains(shape)) found.Add($"página {page.Index + 1}, solo visual: {Describe(shape)}");
            }
            if (page.Guides.Count > 0) found.Add($"página {page.Index + 1}: {page.Guides.Count} guías");
        }
        foreach (string field in (string[])["_movePreview", "_drawPreview", "_moveBorder", "_drawBorder", "_dragBorder", "_dragImage", "_dragText"])
        {
            if (typeof(MainWindow).GetField(field, Any)!.GetValue(Window) is not null) found.Add(field);
        }
        if (Mouse.Captured is { } captured) found.Add($"ratón tomado por {captured.GetType().Name}");
        return found.ToArray();

        static string Describe(Shape s) => $"{s.GetType().Name} {s.Width:0}×{s.Height:0} en ({s.Margin.Left:0}, {s.Margin.Top:0})";
    });

    /// <summary>Que no quede nada provisional. Se da un momento, porque el último aviso del ratón puede venir en camino.</summary>
    public void AssertClean(string when)
    {
        Thread.Sleep(120);
        Ui(() => { });
        string[] left = Leftovers();
        Assert.True(left.Length == 0, $"{when}, quedó: {string.Join("; ", left)}");
    }

    // ------------------------------------------------------------ Lo que hace una persona

    private FreeTextDialog Dialog()
    {
        WaitFor(() => Window.OwnedWindows.OfType<FreeTextDialog>().Any(d => d.IsActive && d.IsLoaded), "No se abrió el cuadro de texto.");
        Thread.Sleep(100);
        return Ui(() => Window.OwnedWindows.OfType<FreeTextDialog>().Single());
    }

    private void Confirm(string button) => RealInput.Click(Ui(() =>
    {
        var b = ConversionWindow.Every<Button>(Dialog()).Single(b => Equals(b.Content, button));
        return b.PointToScreen(new Point(b.ActualWidth / 2, b.ActualHeight / 2));
    }));

    public void AddBox(double u, double v, string text)
    {
        ChooseTool("FreeText");
        RealInput.Click(At(u, v));
        _ = Dialog();
        RealInput.Write(text);
        int before = Boxes().Length;
        Confirm("Añadir texto");
        WaitFor(() => Window.OwnedWindows.Count == 0 && Doc.CanUndo && !Doc.IsChanging, "No se agregó el cuadro.");
        Settle();
        Assert.Equal(before + 1, Boxes().Length);
    }

    public void EditBox(Box box, string more)
    {
        RealInput.Click(Middle(box), 2);
        _ = Dialog();
        RealInput.Write(more);
        Confirm("Guardar cambios");
        WaitFor(() => Window.OwnedWindows.Count == 0 && !Doc.IsChanging && !Doc.CanRedo, "No se confirmó el cambio.");
        Settle();
    }

    public void Drag(Point from, Point to)
    {
        RealInput.Hold(from);
        RealInput.Move(from, to);
        Thread.Sleep(60);
        RealInput.Release();
    }

    /// <summary>
    /// Como se suelta de verdad: la mano sigue moviéndose. Con la ventana ocupada un instante, cuando atiende que se soltó el botón el cursor ya está en otra parte.
    /// </summary>
    public void DragAndKeepMoving(Point from, Point to)
    {
        RealInput.Hold(from);
        RealInput.Move(from, to);
        Thread.Sleep(60);
        Ui(() => { });
        _ = Application.Current.Dispatcher.BeginInvoke(() => Thread.Sleep(250));
        Thread.Sleep(60);
        RealInput.Release();
        RealInput.PutCursor(new Point(to.X + 25, to.Y + 18));
    }

    public void Undo()
    {
        int before = Ui(() => Doc.Client!.ChangeCount);
        RealInput.WithControl(RealInput.Z);
        WaitFor(() => Doc.Client!.ChangeCount != before && Doc.CanRedo && !Doc.IsChanging, "Ctrl+Z no dejó nada que rehacer.");
        Settle();
    }

    public void Redo()
    {
        int before = Ui(() => Doc.Client!.ChangeCount);
        RealInput.WithControl(RealInput.Y);
        WaitFor(() => Doc.Client!.ChangeCount != before && Doc.CanUndo && !Doc.IsChanging, "Ctrl+Y no hizo nada.");
        Settle();
    }

    /// <summary>Guarda en otro archivo y dice qué cuadros tiene, leídos por un motor nuevo.</summary>
    public Box[] SavedBoxes()
    {
        string target = Path.Combine(_dir, $"Guardado {Guid.NewGuid():N}.pdf");
        WpfThread.Run(() => WpfThread.Wait((Task)typeof(MainWindow).GetMethod("SaveToAsync", Any)!.Invoke(Window, [Doc, target, 0, false])!));
        Assert.True(File.Exists(target));
        DocumentViewModel saved = null!;
        WpfThread.Run(() =>
        {
            var before = Doc;
            WpfThread.Wait(Window.OpenFileAsync(target));
            saved = _open.Last(d => d != before);
        });
        return Boxes(saved);
    }

    public void Dispose()
    {
        RealInput.Release(); // por si algo falló con el botón apretado
        WpfThread.Run(() =>
        {
            foreach (var dialog in Window.OwnedWindows.OfType<Window>().ToList()) dialog.Close();
            foreach (var d in _open.ToList()) WpfThread.Wait(d.DisposeAsync().AsTask());
            _open.Clear();
            Window.Close();
            WpfThread.Pump();
        });
    }
}
