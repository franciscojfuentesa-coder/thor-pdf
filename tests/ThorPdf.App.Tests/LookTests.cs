using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ThorPdf.App;
using ThorPdf.Core;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// Crea las ventanas de verdad en cada idioma y tema (sin mostrarlas) y las dibuja: comprueba que se arman sin errores,
/// que el tema y el color de acento cambian con la ventana abierta y que en inglés no quedan textos en español. En la
/// compilación deja además las imágenes en artifacts/mediciones/vistas.
/// </summary>
[Collection("Preferencias")]
public sealed class LookTests
{
    [Fact]
    public void Windows_InEveryLanguageAndTheme()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { Run(); }
            catch (Exception ex) { failure = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(2)), "Las ventanas no terminaron de dibujarse.");
        if (failure is not null) throw new InvalidOperationException(failure.ToString());
    }

    private static void Run()
    {
        string previousPreferences = Preferences.FilePath, previousRecent = RecentFiles.FilePath;
        string dir = Path.Combine(Path.GetTempPath(), $"thor-vistas-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            Preferences.FilePath = Path.Combine(dir, "preferencias.json");
            RecentFiles.FilePath = Path.Combine(dir, "recientes.json");
            Preferences.Reset();
            RecentFiles.Reset();
            RecentFiles.Add(@"C:\Ejemplos\Informe anual.pdf");
            RecentFiles.Add(@"C:\Ejemplos\Manual.pdf");

            var app = new App();
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // Español, claro, azul.
            Preferences.Language = AppLanguage.Spanish;
            Preferences.Theme = AppTheme.Light;
            Localization.Install();
            ThorTheme.Install(app);
            Assert.Equal(ThorTheme.ToColor(0x2457D6), Accent(app));
            Shot(new PreferencesWindow(), 640, 780, "preferencias-es-claro");
            Shot(new MainWindow(), 1200, 720, "inicio-es-claro");

            // El tema y el color cambian al elegirlos.
            Preferences.Theme = AppTheme.Dark;
            Preferences.Accent = "naranja";
            ThorTheme.Refresh(app);
            Assert.Equal(ThorTheme.ToColor(0xFFAB70), Accent(app));
            Assert.Equal(ThorTheme.ToColor(0x1D2027), ((SolidColorBrush)app.Resources["Thor.Surface"]).Color);

            // Inglés, oscuro, naranja.
            Preferences.Language = AppLanguage.English;
            Localization.Install();
            var english = Localization.LoadEnglish();
            var spanish = new List<string>();
            foreach (var (window, width, height, name) in new (Window, double, double, string)[]
            {
                (new PreferencesWindow(), 640, 780, "preferencias-en-oscuro"), (new MainWindow(), 1200, 720, "inicio-en-oscuro"),
                (new AboutWindow(), 520, 420, "acerca-en-oscuro"), (new SecurityWindow(), 760, 560, "seguridad-en-oscuro"),
                (new BatchWindow([]), 760, 700, "lote-en-oscuro"),
            })
            {
                foreach (string text in Shot(window, width, height, name))
                {
                    if (english.TryGetValue(text, out string? translated) && translated != text && text != "Español") spanish.Add($"{name}: {text}");
                    if (System.Text.RegularExpressions.Regex.IsMatch(text, "[áéíóúñ¿¡«»]") && !text.StartsWith("Según Windows", StringComparison.Ordinal) && text != "Español")
                    {
                        spanish.Add($"{name}: {text}");
                    }
                }
            }
            Assert.True(spanish.Count == 0, string.Join(Environment.NewLine, spanish));

            LiveChanges(app, dir, english);
        }
        finally
        {
            L.Use(null);
            Preferences.FilePath = previousPreferences;
            RecentFiles.FilePath = previousRecent;
            Preferences.Reset();
            RecentFiles.Reset();
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// Con un documento abierto y un cambio sin guardar: idioma, tema, color y modo de lectura cambian sin reiniciar el
    /// motor ni tocar la página, el zoom, el cambio pendiente o el deshacer.
    /// </summary>
    private static void LiveChanges(App app, string dir, Dictionary<string, string> english)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        string path = Path.Combine(dir, "Ejemplo.pdf");
        EngineMemoryExperiment.WriteIllustrated(path, 6, withText: true);
        Preferences.Language = AppLanguage.Spanish;
        Preferences.Theme = AppTheme.Light;
        Preferences.Accent = "azul";
        Localization.Install();
        ThorTheme.Refresh(app);

        var window = new MainWindow();
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        var host = new Border { Width = 1200, Height = 800, Child = content, Resources = window.Resources };
        host.SetResourceReference(Border.BackgroundProperty, "Thor.Base");
        host.SetResourceReference(TextElement.ForegroundProperty, "Thor.Text");
        host.CommandBindings.AddRange(window.CommandBindings);
        if (NameScope.GetNameScope(window) is { } scope) NameScope.SetNameScope(host, scope);
        // Una ventana de Windows que nunca se muestra: basta para que las páginas se carguen y se dibujen.
        using var source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("vista", 1200, 800) { WindowStyle = unchecked((int)0x80000000) }) { RootVisual = host };
        Wait(window.OpenFileAsync(path));
        var documents = (System.Collections.ObjectModel.ObservableCollection<ThorPdf.App.ViewModels.DocumentViewModel>)
            typeof(MainWindow).GetField("_documents", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
        var doc = Assert.Single(documents);
        Assert.True(doc.IsLoaded, doc.Error);
        PumpUntil(() => doc.Pages[0].Image is not null);
        Wait(doc.AddStampAsync(doc.Pages[0], ThorPdf.Core.Ipc.StampKind.Approved, 0.5, 0.2, 0xE0322D));
        Assert.True(doc.HasUnsavedChanges);
        Save(host, "documento-es-claro");
        foreach (var tab in Visuals(host).OfType<System.Windows.Controls.TabItem>())
        {
            var icon = Visuals(tab).OfType<TextBlock>().First();
            Console.WriteLine($"[RIEL] glifo={Ui.GetGlyph(tab).Length} texto={icon.Text.Length} ancho={icon.ActualWidth} color={icon.Foreground} fuente={icon.FontFamily} visible={icon.IsVisible} plantilla={tab.Template?.TargetType}");
            File.AppendAllText(Path.Combine(Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") ?? dir, "artifacts", "mediciones", "riel.txt"), $"glifo={Ui.GetGlyph(tab).Length} texto={icon.Text.Length} ancho={icon.ActualWidth} color={icon.Foreground} visible={icon.IsVisible}" + Environment.NewLine);
        }
        var before = (doc.CurrentPage, doc.Zoom, doc.HasUnsavedChanges, doc.CanUndoAnnotation, doc.EngineProcessId);

        Preferences.Language = AppLanguage.English;
        window.ApplyLanguage();
        Pump();
        var texts = new List<string>();
        Collect(host, texts);
        CollectVisual(host, texts);
        var left = texts.Where(t => english.TryGetValue(t, out string? translated) && translated != t).Distinct().ToList();
        Assert.True(left.Count == 0, "Quedó en español: " + string.Join(" | ", left));
        Assert.Contains("6 pages", doc.Status, StringComparison.Ordinal);
        Assert.Equal("Page 1 of 6", doc.Pages[0].AccessibleName);

        Preferences.Theme = AppTheme.Dark;
        Preferences.Accent = "turquesa";
        ThorTheme.Refresh(app);
        foreach (var mode in new[] { ThorPdf.Core.Ipc.ReadingMode.Dark, ThorPdf.Core.Ipc.ReadingMode.Sepia, ThorPdf.Core.Ipc.ReadingMode.Gray })
        {
            Preferences.Reading = mode;
            window.ApplyReading();
            PumpUntil(() => doc.Pages.Where(p => p.IsRealized).All(p => p.Image is not null && p.RenderedMode == mode && !p.IsRendering));
            Save(host, "documento-en-oscuro-" + mode.ToString().ToLowerInvariant());
        }
        Assert.Equal(before, (doc.CurrentPage, doc.Zoom, doc.HasUnsavedChanges, doc.CanUndoAnnotation, doc.EngineProcessId));

        // De vuelta al español, y el deshacer sigue funcionando.
        Preferences.Language = AppLanguage.Spanish;
        window.ApplyLanguage();
        Pump();
        texts.Clear();
        CollectVisual(host, texts);
        Assert.Contains("Guardar", texts);
        Wait(doc.UndoAnnotationAsync());
        Assert.False(doc.CanUndoAnnotation);
        Preferences.Reading = ThorPdf.Core.Ipc.ReadingMode.Original;
        window.ApplyReading();
        Wait(doc.DisposeAsync().AsTask());
    }

    private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(root); i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in Visuals(child)) yield return nested;
        }
    }

    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void PumpUntil(Func<bool> done)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), "La ventana no terminó de dibujar.");
            Pump();
            Thread.Sleep(10);
        }
        Pump();
    }

    private static void Wait(Task task)
    {
        PumpUntil(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private static void CollectVisual(DependencyObject element, List<string> texts)
    {
        if (element is TextBlock { Text.Length: > 0 } block) texts.Add(block.Text);
        if (element is FrameworkElement { ToolTip: string tip }) texts.Add(tip);
        if (System.Windows.Automation.AutomationProperties.GetName(element) is { Length: > 0 } name) texts.Add(name);
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(element); i < n; i++) CollectVisual(VisualTreeHelper.GetChild(element, i), texts);
    }

    private static Color Accent(Application app) => ((SolidColorBrush)app.Resources["Thor.Accent"]).Color;

    /// <summary>Dibuja el contenido de la ventana y devuelve todos sus textos.</summary>
    private static List<string> Shot(Window window, double width, double height, string name)
    {
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        var host = new Border { Width = width, Height = height, Child = content, Resources = window.Resources };
        host.SetResourceReference(Border.BackgroundProperty, "Thor.Base");
        host.SetResourceReference(TextElement.ForegroundProperty, "Thor.Text");
        if (NameScope.GetNameScope(window) is { } scope) NameScope.SetNameScope(host, scope);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        host.Measure(new Size(width, height));
        host.Arrange(new Rect(0, 0, width, height));
        host.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        host.UpdateLayout();

        Save(host, name);
        var texts = new List<string>();
        Collect(host, texts);
        return texts;
    }

    private static void Save(FrameworkElement host, string name)
    {
        var bitmap = new RenderTargetBitmap((int)host.Width, (int)host.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is { Length: > 0 } workspace)
        {
            string dir = Path.Combine(workspace, "artifacts", "mediciones", "vistas");
            Directory.CreateDirectory(dir);
            var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
            using var file = File.Create(Path.Combine(dir, name + ".png"));
            encoder.Save(file);
        }
    }

    private static void Collect(object element, List<string> texts)
    {
        if (element is TextBlock block) texts.Add(block.Text);
        if (element is TextBox box) texts.Add(box.Text);
        if (element is ContentControl { Content: string content }) texts.Add(content);
        if (element is HeaderedItemsControl { Header: string header }) texts.Add(header);
        if (element is FrameworkElement { ToolTip: string tip }) texts.Add(tip);
        if (element is not DependencyObject parent) return;
        foreach (object child in LogicalTreeHelper.GetChildren(parent)) Collect(child, texts);
    }
}
