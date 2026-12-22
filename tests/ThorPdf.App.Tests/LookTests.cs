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
            Shot(new PreferencesWindow(), 560, 560, "preferencias-es-claro");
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
                (new PreferencesWindow(), 560, 560, "preferencias-en-oscuro"), (new MainWindow(), 1200, 720, "inicio-en-oscuro"),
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

        var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is { Length: > 0 } workspace)
        {
            string dir = Path.Combine(workspace, "artifacts", "mediciones", "vistas");
            Directory.CreateDirectory(dir);
            var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
            using var file = File.Create(Path.Combine(dir, name + ".png"));
            encoder.Save(file);
        }
        var texts = new List<string>();
        Collect(host, texts);
        return texts;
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
