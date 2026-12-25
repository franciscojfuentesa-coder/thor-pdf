using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ThorPdf.App;
using ThorPdf.App.Printing;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Xunit;
using IOPath = System.IO.Path;

namespace ThorPdf.App.Tests;

/// <summary>
/// Editar → Imágenes en la ventana real: medidas en milímetros, proporciones, flechas, guías, giro, transparencia, recorte y copiar entre documentos. Lo
/// guardado se vuelve a abrir. También imprimir con y sin comentarios.
/// </summary>
[Collection("Preferencias")]
public sealed class ImageToolsTests : IDisposable
{
    private const double Mm = 72 / 25.4;

    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;
    private readonly string _dir = IOPath.Combine(IOPath.GetTempPath(), $"thor-imagenes-{Guid.NewGuid():N}");

    public ImageToolsTests()
    {
        Directory.CreateDirectory(_dir);
        Preferences.FilePath = IOPath.Combine(_dir, "preferencias.json");
        RecentFiles.FilePath = IOPath.Combine(_dir, "recientes.json");
        Preferences.Reset();
        RecentFiles.Reset();
        Preferences.Language = AppLanguage.Spanish;
        Preferences.Theme = AppTheme.Light;
    }

    public void Dispose()
    {
        WpfThread.Run(() =>
        {
            CopiedImage.Current = null;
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

    private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!;
    private static T Named<T>(MainWindow w, string name) => (T)w.FindName(name);
    private static ObservableCollection<DocumentViewModel> Documents(MainWindow w) => Get<ObservableCollection<DocumentViewModel>>(w, "_documents");
    private static ImageOverlay? Chosen(MainWindow w) => Get<ImageOverlay?>(w, "_selectedImage");

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(root); i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var nested in All<T>(child)) yield return nested;
        }
    }

    /// <summary>Página de 600 × 800 puntos: una imagen de 200 × 100 en (100, 100) y otra de 100 × 100 en (400, 400), desde arriba a la izquierda.</summary>
    private string Pdf(string name, bool images = true, int rotate = 0)
    {
        string path = IOPath.Combine(_dir, name + ".pdf");
        using var file = File.Create(path);
        var offsets = new List<long>();
        void W(string s) => file.Write(Encoding.Latin1.GetBytes(s));
        void Obj(string s) { offsets.Add(file.Position); W($"{offsets.Count} 0 obj\n{s}\nendobj\n"); }
        W("%PDF-1.7\n");
        Obj("<< /Type /Catalog /Pages 2 0 R >>");
        Obj("<< /Type /Pages /Count 1 /Kids [3 0 R] >>");
        Obj($"<< /Type /Page /Parent 2 0 R /Rotate {rotate} /MediaBox [0 0 600 800] /Resources << /Font << /F1 5 0 R >> /XObject << /A 6 0 R /B 7 0 R >> >> /Contents 4 0 R >>");
        string content = "BT /F1 14 Tf 60 740 Td (Texto de ejemplo) Tj ET" + (images ? " q 200 0 0 100 100 600 cm /A Do Q q 100 0 0 100 400 300 cm /B Do Q" : "");
        Obj($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        // Cuatro por dos: rojo y verde arriba, azul y amarillo abajo.
        Obj("<< /Type /XObject /Subtype /Image /Width 4 /Height 2 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /ASCIIHexDecode /Length 49 >>\nstream\nFF0000FF000000FF0000FF000000FF0000FFFFFF00FFFF00>\nendstream");
        Obj("<< /Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /ASCIIHexDecode /Length 7 >>\nstream\n808080>\nendstream");
        long xref = file.Position;
        W($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (long o in offsets) W($"{o:D10} 00000 n \n");
        W($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return path;
    }

    private void Session(Action<MainWindow> test) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { ShowActivated = false, Width = 1200, Height = 860, AskBeforeClosing = _ => MessageBoxResult.No };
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
    });

    /// <summary>Abre el documento y entra en Editar → Imágenes.</summary>
    private static DocumentViewModel Edit(MainWindow w, string path, int images = 2)
    {
        WpfThread.Wait(w.OpenFileAsync(path));
        var doc = Documents(w).Single(d => d.FilePath == path);
        Assert.True(doc.IsLoaded, doc.Error);
        WpfThread.PumpUntil(() => doc.Pages[0].Image is not null);
        typeof(MainWindow).GetMethod("EditImages_Click", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, [w, new RoutedEventArgs()]);
        WpfThread.PumpUntil(() => doc.Pages[0].ImageOverlays.Count == images, "No aparecieron las imágenes.");
        WpfThread.Pump();
        return doc;
    }

    /// <summary>Aprieta el mouse sobre el marco de una imagen («move») o sobre una de sus esquinas.</summary>
    private static ImageOverlay Press(MainWindow w, DocumentViewModel doc, int image, string part = "move")
    {
        var overlay = doc.Pages[0].ImageOverlays[image];
        var handle = All<Rectangle>(w).Single(r => r.DataContext == overlay && r.Tag as string == part);
        handle.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        handle.ReleaseMouseCapture();
        Assert.Same(overlay, Chosen(w));
        return overlay;
    }

    private static void Choose(MainWindow w, DocumentViewModel doc, int image)
    {
        Press(w, doc, image);
        WpfThread.Wait(w.DropImageAsync());
        Idle(w);
    }

    private static void Idle(MainWindow w) =>
        WpfThread.PumpUntil(() => !Get<bool>(w, "_movingImage") && !Get<bool>(w, "_nudging"), "La imagen no terminó de cambiar.");

    private static void Type(MainWindow w, string box, string text)
    {
        var input = Named<TextBox>(w, box);
        input.Text = text;
        WpfThread.Wait(w.ApplyImageBoxAsync(input));
        Idle(w);
    }

    /// <summary>Recuadro de una imagen en puntos, desde arriba a la izquierda.</summary>
    private static (double X, double Y, double W, double H) Box(PageImageInfo i) =>
        (Math.Round(i.X * 600, 1), Math.Round(i.Y * 800, 1), Math.Round(i.W * 600, 1), Math.Round(i.H * 800, 1));

    private static PageImageInfo[] Images(DocumentViewModel doc)
    {
        var task = doc.GetImagesAsync(doc.Pages[0]);
        WpfThread.Wait(task);
        return task.Result;
    }

    private PageImageInfo[] Saved(MainWindow w, DocumentViewModel doc)
    {
        var save = doc.SaveWithChangesAsync();
        WpfThread.Wait(save);
        string path = IOPath.Combine(_dir, $"copia-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, save.Result);
        WpfThread.Wait(w.OpenFileAsync(path));
        return Images(Documents(w).Single(d => d.FilePath == path));
    }

    private static void Near(double expected, double actual, double tolerance = 0.5) => Assert.True(Math.Abs(expected - actual) <= tolerance, $"{actual} en vez de {expected}");

    [Fact]
    public void Measures_AreInMillimeters_AndKeepTheRatioUnlessUnlocked() => Session(w =>
    {
        string path = Pdf("Medidas");
        byte[] original = File.ReadAllBytes(path);
        var doc = Edit(w, path);
        Assert.False(Named<TextBox>(w, "ImageWidthBox").IsEnabled);
        Choose(w, doc, 0);
        Assert.False(doc.HasUnsavedChanges); // elegirla no la cambia
        Assert.Equal((200 / Mm).ToString("0.#", CultureInfo.CurrentCulture), Named<TextBox>(w, "ImageWidthBox").Text);
        Assert.Equal((100 / Mm).ToString("0.#", CultureInfo.CurrentCulture), Named<TextBox>(w, "ImageHeightBox").Text);
        SaveProblemDialogTests.Picture(w, "imagenes-elegida");

        Type(w, "ImageWidthBox", "50"); // 50 mm; el alto sigue a la proporción
        var box = Box(Images(doc)[0]);
        Near(100, box.X); Near(100, box.Y); Near(50 * Mm, box.W); Near(25 * Mm, box.H);
        Assert.Equal(0, Chosen(w)!.Info.Id); // sigue elegida

        Named<ToggleButton>(w, "ImageLockRatio").IsChecked = false;
        Type(w, "ImageHeightBox", "50,5");
        box = Box(Images(doc)[0]);
        Near(50 * Mm, box.W); Near(50.5 * Mm, box.H);

        foreach (string bad in new[] { "", "ancho", "0", "9000", "-5" })
        {
            Type(w, "ImageWidthBox", bad);
            Assert.Equal(box, Box(Images(doc)[0]));
            Assert.Equal("50", Named<TextBox>(w, "ImageWidthBox").Text);
        }
        Assert.Equal(box, Box(Saved(w, doc)[0]));
        Assert.Equal(original, File.ReadAllBytes(path));
    });

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public void Corners_KeepTheRatio_AndShiftFreesThem(int rotate) => Session(w =>
    {
        var doc = Edit(w, Pdf("Esquinas", rotate: rotate));
        var page = doc.Pages[0];
        var before = Images(doc)[0];
        var overlay = Press(w, doc, 0, "se");
        double width = overlay.Width, height = overlay.Height;
        w.DragImageTo(width / 2, 0, ModifierKeys.None);
        Near(width * 1.5, overlay.Width, 0.01); Near(height * 1.5, overlay.Height, 0.01);
        w.DragImageTo(width / 2, 0, ModifierKeys.Shift);
        Near(width * 1.5, overlay.Width, 0.01); Near(height, overlay.Height, 0.01);
        w.DragImageTo(width / 2, 0, ModifierKeys.None);
        WpfThread.Wait(w.DropImageAsync());
        Idle(w);
        var after = Images(doc)[0];
        Near(before.X, after.X, 0.002); Near(before.Y, after.Y, 0.002); Near(before.W * 1.5, after.W, 0.002); Near(before.H * 1.5, after.H, 0.002);
        Assert.Equal(Images(doc)[1], Saved(w, doc)[1]); // la otra no se movió
    });

    [Fact]
    public void Guides_AlignWithOtherImages_AndCanBeTurnedOff() => Session(w =>
    {
        var doc = Edit(w, Pdf("Guias"));
        var page = doc.Pages[0];
        foreach (double zoom in new[] { 0.6, 1.0, 1.7 })
        {
            doc.SetZoom(zoom);
            WpfThread.Pump();
            WpfThread.PumpUntil(() => page.ImageOverlays.Count == 2 && All<Rectangle>(w).Count(r => r.DataContext is ImageOverlay && r.Tag as string == "move") == 2);
            double target = page.ImageOverlays[0].Left;
            var moving = Press(w, doc, 1);
            double start = moving.Left, off = target - start + 4; // a 4 puntos de pantalla del borde izquierdo de la otra
            w.DragImageTo(off, 40, ModifierKeys.None);
            Near(target, moving.Left, 0.01);
            // Si miden lo mismo, también coinciden los centros y los bordes derechos: la línea puede marcar cualquiera de los tres.
            var other = page.ImageOverlays[0];
            Assert.Contains(page.Guides, g => g.X1 == g.X2 && new[] { other.Left, other.Left + other.Width / 2, other.Left + other.Width }.Any(x => Math.Abs(g.X1 - x) < 0.01));
            WpfThread.Pump();
            Assert.Contains(All<System.Windows.Shapes.Line>(w), l => l.DataContext is SnapGuide && l.IsVisible); // y se ve en la página
            if (zoom == 1.0) SaveProblemDialogTests.Picture(w, "imagenes-guias");
            w.DragImageTo(off, 40, ModifierKeys.Alt);
            Near(start + off, moving.Left, 0.01);
            Assert.Empty(page.Guides);
            Named<CheckBox>(w, "ImageGuidesCheck").IsChecked = false;
            Assert.False(Preferences.ImageGuides);
            w.DragImageTo(off, 40, ModifierKeys.None);
            Near(start + off, moving.Left, 0.01);
            Named<CheckBox>(w, "ImageGuidesCheck").IsChecked = true;

            // Esc a mitad de camino: vuelve a donde estaba y el documento no cambia.
            Assert.True(w.HandleImageKey(Key.Escape, ModifierKeys.None, null));
            Near(start, moving.Left, 0.01);
            Assert.False(doc.HasUnsavedChanges);
        }
    });

    [Fact]
    public void Arrows_MoveInMillimeters_InOneUndoStep() => Session(w =>
    {
        var doc = Edit(w, Pdf("Flechas"));
        Assert.False(w.HandleImageKey(Key.Right, ModifierKeys.None, null)); // sin imagen elegida, las flechas siguen pasando las páginas
        Choose(w, doc, 0);
        for (int i = 0; i < 4; i++) Assert.True(w.HandleImageKey(Key.Right, ModifierKeys.None, null));
        Assert.True(w.HandleImageKey(Key.Down, ModifierKeys.Shift, null));
        Assert.False(doc.HasUnsavedChanges); // con la tecla apretada solo se mueve el marco
        w.ReleaseArrow();
        Idle(w);
        var box = Box(Images(doc)[0]);
        Near(100 + 2 * Mm, box.X, 0.11); Near(100 + 5 * Mm, box.Y, 0.11); Assert.Equal((200d, 100d), (box.W, box.H));
        Assert.Equal((400d, 400d, 100d, 100d), Box(Images(doc)[1]));

        // Otra tecla mientras el motor trabaja no se pierde.
        w.HandleImageKey(Key.Left, ModifierKeys.None, null);
        w.ReleaseArrow();
        w.HandleImageKey(Key.Left, ModifierKeys.None, null);
        w.ReleaseArrow();
        Idle(w);
        Near(100 + Mm, Box(Images(doc)[0]).X, 0.11);

        while (doc.CanUndoTextEdit) WpfThread.Wait(doc.UndoTextEditAsync());
        Assert.Equal((100d, 100d, 200d, 100d), Box(Images(doc)[0]));
        Assert.False(w.HandleImageKey(Key.Right, ModifierKeys.None, Named<TextBox>(w, "ImageWidthBox"))); // dentro de un cuadro, mueven el cursor
    });

    [Fact]
    public void TurnTransparencyAndCrop_AreSaved_AndUndone() => Session(w =>
    {
        string path = Pdf("Cambios");
        byte[] original = File.ReadAllBytes(path);
        var doc = Edit(w, path);
        Choose(w, doc, 0);

        // Recortar: Esc no cambia nada; Enter deja la mitad izquierda en su lugar.
        WpfThread.Wait(w.CropImageAsync());
        Press(w, doc, 0, "se");
        w.DragImageTo(-Chosen(w)!.Width / 2, 0, ModifierKeys.None);
        SaveProblemDialogTests.Picture(w, "imagenes-recorte");
        WpfThread.Wait(w.DropImageAsync());
        Assert.True(w.HandleImageKey(Key.Escape, ModifierKeys.None, null));
        Assert.False(doc.HasUnsavedChanges);
        Assert.Equal((100d, 100d, 200d, 100d), Box(Images(doc)[0]));
        WpfThread.Wait(w.CropImageAsync());
        Press(w, doc, 0, "se");
        w.DragImageTo(-Chosen(w)!.Width / 2, 0, ModifierKeys.None);
        WpfThread.Wait(w.DropImageAsync());
        Assert.True(w.HandleImageKey(Key.Enter, ModifierKeys.None, null));
        Idle(w);
        Assert.Equal((100d, 100d, 100d, 100d), Box(Images(doc)[0]));
        Assert.Contains("Marcar zonas", Named<TextBlock>(w, "StatusText").Text, StringComparison.Ordinal);

        WpfThread.Wait(w.TurnImageAsync(90));
        Idle(w);
        Near(90, Images(doc)[0].Angle, 0.01);
        Type(w, "ImageTransparencyBox", "40");
        Near(0.6, Images(doc)[0].Opacity, 0.01);
        Type(w, "ImageAngleBox", "30");
        Near(30, Images(doc)[0].Angle, 0.02);
        WpfThread.Wait(w.CropImageAsync()); // inclinada no se recorta: lo dice
        Assert.False(Get<bool>(w, "_cropping"));
        Type(w, "ImageAngleBox", "0");

        var saved = Saved(w, doc);
        Assert.Equal((100d, 100d, 100d, 100d), Box(saved[0]));
        Near(0.6, saved[0].Opacity, 0.01); Near(0, saved[0].Angle, 0.02);
        Assert.Equal((400d, 400d, 100d, 100d), Box(saved[1]));

        while (doc.CanUndoTextEdit) WpfThread.Wait(doc.UndoTextEditAsync());
        Assert.Equal((100d, 100d, 200d, 100d), Box(Images(doc)[0]));
        Near(1, Images(doc)[0].Opacity, 0.001);
        Assert.Equal(original, File.ReadAllBytes(path));
    });

    [Fact]
    public void Copy_PastesIntoAnotherDocument_InTheSamePlace() => Session(w =>
    {
        string from = Pdf("Origen"), to = Pdf("Destino", images: false);
        byte[] original = File.ReadAllBytes(from);
        var source = Edit(w, from);
        Choose(w, source, 0);
        Assert.True(w.HandleImageKey(Key.C, ModifierKeys.Control, null));
        WpfThread.PumpUntil(() => CopiedImage.Current is not null, "No se copió.");
        Assert.False(source.HasUnsavedChanges);

        var target = Edit(w, to, images: 0);
        Assert.True(Named<Button>(w, "ImagePasteButton").IsEnabled);
        Assert.True(w.HandleImageKey(Key.V, ModifierKeys.Control, null));
        WpfThread.PumpUntil(() => target.Pages[0].ImageOverlays.Count == 1, "No se pegó.");
        Idle(w);
        Assert.Equal((100d, 100d, 200d, 100d), Box(Images(target)[0]));
        Assert.Same(target.Pages[0].ImageOverlays[0], Chosen(w));

        // Con el origen cerrado, la copia sigue entera.
        WpfThread.Wait(w.CloseDocumentAsync(source));
        WpfThread.Wait(w.PasteImageAsync());
        Idle(w);
        Assert.Equal(2, Images(target).Length);
        Assert.Equal((100d, 100d, 200d, 100d), Box(Saved(w, target)[0]));
        Assert.Equal(original, File.ReadAllBytes(from));
    });

    /// <summary>La segunda fila cabe en una ventana chica, en los dos idiomas.</summary>
    [Theory]
    [InlineData(AppLanguage.Spanish)]
    [InlineData(AppLanguage.English)]
    public void Tools_FitASmallWindow(AppLanguage language)
    {
        Preferences.Language = language;
        Session(w =>
        {
            (w.Width, w.Height) = (960, 640);
            var doc = Edit(w, Pdf("Chica"));
            Choose(w, doc, 0);
            var row = Named<WrapPanel>(w, "ImageToolsRow");
            SaveProblemDialogTests.Picture(w, $"imagenes-960-{language}");
            foreach (var control in All<Control>(row).Where(c => c.IsVisible && c is ButtonBase or TextBox))
            {
                var at = control.TransformToAncestor(w).TransformBounds(new Rect(control.RenderSize));
                Assert.True(at.Left >= 0 && at.Right <= w.ActualWidth && at.Width > 0, $"{control.Name}: {at}");
                Assert.True(control.ActualWidth + 0.5 >= control.DesiredSize.Width - control.Margin.Left - control.Margin.Right, control.Name);
            }
            Assert.True(row.ActualHeight < 80, $"Ocupa {row.ActualHeight:0} de alto.");
        });
    }

    // ---------------------------------------------------------------- Imprimir

    private static byte[] Pixels(BitmapSource image, out int stride)
    {
        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    private static (byte R, byte G, byte B) At(BitmapSource image, double x, double y)
    {
        var pixels = Pixels(image, out int stride);
        int at = (int)(y * image.PixelHeight) * stride + (int)(x * image.PixelWidth) * 4;
        return (pixels[at + 2], pixels[at + 1], pixels[at]);
    }

    private static BitmapSource Draw(Action<DrawingContext> paint, Size size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) paint(dc);
        var target = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return target;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Printing_WithAndWithoutComments_MatchesThePreview(bool hiddenOnScreen) => Session(w =>
    {
        string path = Pdf("Imprimir");
        WpfThread.Wait(w.OpenFileAsync(path));
        var doc = Documents(w).Single();
        var empty = doc.MayHaveCommentsAsync();
        WpfThread.Wait(empty);
        Assert.False(empty.Result);
        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[0], 0.5, 0.8, "Una nota de ejemplo", 0xFF0000));
        var some = doc.MayHaveCommentsAsync();
        WpfThread.Wait(some);
        Assert.True(some.Result);
        doc.HideComments = hiddenOnScreen; // lo de la pantalla no decide lo que se imprime

        var paper = new Size(600, 800);
        var sheets = new Dictionary<bool, BitmapSource>();
        PdfPaginator Paginator(bool comments) => new(doc.Client!, doc.Pages, [0], paper, null, comments);
        foreach (bool comments in new[] { true, false })
        {
            var page = Paginator(comments).GetPage(0);
            var printed = Draw(dc =>
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(paper)); // el papel
                dc.DrawDrawing(VisualTreeHelper.GetDrawing(page.Visual));
            }, paper);
            var ask = new PrintWindow((choice, n) => Paginator(choice.Comments).PreviewAsync(n, PrintWindow.PreviewDpi), c => c.Pages.Length, 1, 0, hiddenOnScreen) { ShowActivated = false };
            ask.Show();
            ask.ShowComments([0]);
            ask.Choose(null, comments: comments);
            WpfThread.Wait(ask.Shown);
            Assert.Equal(comments, ask.Choice!.Comments);
            WpfThread.Pump();
            if (!hiddenOnScreen) SaveProblemDialogTests.Picture(ask, comments ? "imprimir-con-comentarios" : "imprimir-sin-comentarios");
            var preview = Draw(dc => dc.DrawImage(ask.Sheet, new Rect(paper)), paper);
            ask.Close();

            // La hoja impresa y la vista previa son la misma, salvo la nitidez.
            byte[] a = Pixels(printed, out _), b = Pixels(preview, out _);
            double difference = a.Zip(b, (x, y) => Math.Abs(x - y)).Average();
            Assert.True(difference < 3, $"La vista previa se aparta {difference:0.0} de la hoja.");
            sheets[comments] = printed;
        }
        byte[] with = Pixels(sheets[true], out int stride), without = Pixels(sheets[false], out _);
        var changed = Enumerable.Range(0, with.Length / 4).Where(i => with[i * 4] != without[i * 4] || with[i * 4 + 1] != without[i * 4 + 1] || with[i * 4 + 2] != without[i * 4 + 2]).ToList();
        Assert.True(changed.Count > 50, "La nota no se imprimió.");
        Assert.All(changed, i => Assert.True(i * 4 / stride > 500, "Cambió algo más que la nota.")); // está abajo; lo demás es idéntico
        Assert.Equal((byte)255, At(sheets[true], 0.25, 0.17).R); // la imagen roja sigue ahí
    });
}
