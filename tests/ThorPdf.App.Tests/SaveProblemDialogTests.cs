using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ThorPdf.App;
using ThorPdf.App.Engine;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// El aviso de que no se pudo guardar, con la ventana de verdad: qué botones tiene, qué hace el teclado, que respeta el idioma y el
/// color elegidos y que una ruta larga no lo deforma. En la compilación deja las imágenes en artifacts/mediciones/vistas.
/// </summary>
[Collection("Preferencias")]
public sealed class SaveProblemDialogTests : IDisposable
{
    private const int Enter = 0x0D, Escape = 0x1B;

    private readonly string _previousPreferences = Preferences.FilePath;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-avisos-{Guid.NewGuid():N}");
    private readonly string _file;

    public SaveProblemDialogTests()
    {
        Directory.CreateDirectory(_dir);
        _file = Path.Combine(_dir, "Contrato de ejemplo.pdf");
        File.WriteAllText(_file, "ficticio");
        Preferences.FilePath = Path.Combine(_dir, "preferencias.json");
        Preferences.Reset();
    }

    public void Dispose()
    {
        WpfThread.Run(() =>
        {
            Preferences.FilePath = _previousPreferences;
            Preferences.Reset();
            ThorTheme.Refresh(Application.Current);
            L.Use(null);
            LiveText.Instance.Refresh();
        });
        Directory.Delete(_dir, recursive: true);
    }

    private static void Look(AppLanguage language, AppTheme theme, string accent = "azul")
    {
        Preferences.Language = language;
        Preferences.Theme = theme;
        Preferences.Accent = accent;
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
    }

    private static SaveProblem Full => SaveProblem.From(new DiskFullException(325_600_000, 125_900_000, new IOException("", unchecked((int)0x80070070))))!;
    private static SaveProblem Changed => SaveProblem.From(new ChangedOutsideException())!;
    private static SaveProblem Damaged => SaveProblem.From(new EngineErrorException(WorkerErrorCode.VerificationFailed,
        "La comprobación del archivo guardado falló: el texto de una página modificada no quedó igual."))!;
    private static SaveProblem Missing => SaveProblem.From(new OriginalMissingException())!;

    /// <summary>Muestra el aviso, espera a que esté dibujado, hace algo con él y devuelve lo que se eligió. Si no se cierra, falla.</summary>
    private static SaveChoice Ask(SaveProblem problem, string file, Action<SaveProblemDialog> act)
    {
        var owner = new Window { Width = 900, Height = 600 };
        owner.Show();
        Exception? failed = null;
        int turns = 0;
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.ApplicationIdle, (_, _) =>
        {
            if (Application.Current.Windows.OfType<SaveProblemDialog>().FirstOrDefault(d => d.IsLoaded) is not { } dialog || ++turns < 3) return;
            try
            {
                if (turns == 3) act(dialog);
                else if (turns > 40) Assert.Fail("El aviso no se cerró.");
            }
            catch (Exception ex)
            {
                failed ??= ex;
                dialog.Close();
            }
        }, Dispatcher.CurrentDispatcher);
        try
        {
            var choice = SaveProblemDialog.Ask(owner, problem, file);
            if (failed is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
            return choice;
        }
        finally
        {
            timer.Stop();
            owner.Close();
        }
    }

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var deeper in All<T>(child)) yield return deeper;
        }
    }

    private static Button[] Buttons(Window dialog) => [.. All<Button>(dialog)];

    private static void Press(Window dialog, int key) => PostMessage(new WindowInteropHelper(dialog).Handle, 0x0100, key, 0);

    [Fact]
    public void EachProblem_OffersWhatHelps_InBothLanguages() => WpfThread.Run(() =>
    {
        foreach (var (language, theme) in new[] { (AppLanguage.Spanish, AppTheme.Light), (AppLanguage.English, AppTheme.Dark) })
        {
            bool spanish = language == AppLanguage.Spanish;
            Look(language, theme);
            string look = (spanish ? "es" : "en") + (SystemParameters.HighContrast ? "-contraste" : spanish ? "-claro" : "-oscuro");
            foreach (var (problem, name, labels, title, says) in new[]
            {
                (Full, "disco-lleno", spanish ? "Reintentar|Guardar como…|Cancelar" : "Retry|Save as…|Cancel",
                    spanish ? "No hay espacio suficiente en el disco" : "There is not enough disk space", spanish ? "Falta liberar: " : "Still to free up: "),
                (Changed, "cambio-externo", spanish ? "Guardar como…|Cancelar" : "Save as…|Cancel",
                    spanish ? "Otro programa cambió este archivo" : "Another program changed this file", spanish ? "No se reemplazó" : "It was not replaced"),
                (Damaged, "comprobacion", spanish ? "Guardar copia para revisión…|Cancelar" : "Save a copy for review…|Cancel",
                    spanish ? "El archivo guardado no pasó la comprobación" : "The saved file did not pass the check",
                    spanish ? "El texto de una página modificada no quedó igual. Puede guardar una copia" : "The text of a modified page is not the same. You can save a separate copy"),
                (Missing, "original-eliminado", spanish ? "Guardar como…|Volver a crearlo|Cancelar" : "Save as…|Create it again|Cancel",
                    spanish ? "El archivo original ya no está en su carpeta" : "The original file is no longer in its folder", spanish ? "Se eliminó, se movió" : "It was deleted, moved"),
            })
            {
                string file = problem.CanRecreate ? Path.Combine(_dir, "Ya no está.pdf") : _file;
                Assert.Equal(SaveChoice.Cancel, Ask(problem, file, dialog =>
                {
                    Picture(dialog, $"aviso-{name}-{look}");
                    var buttons = Buttons(dialog);
                    Assert.Equal(labels, string.Join('|', buttons.Select(AutomationProperties.GetName)));
                    Assert.True(buttons[0].IsDefault && buttons[0].IsKeyboardFocused);
                    Assert.True(buttons[^1].IsCancel);
                    var texts = All<TextBlock>(dialog).Select(t => t.Text).ToList();
                    Assert.Contains(title, texts);
                    Assert.Contains(texts, t => t.Contains(says, StringComparison.Ordinal));
                    Assert.Contains(texts, t => t.StartsWith(problem.CanRecreate ? (spanish ? "Sus cambios siguen" : "Your changes") : spanish ? "El archivo anterior sigue" : "The previous file", StringComparison.Ordinal));
                    Assert.Contains(title, AutomationProperties.GetHelpText(buttons[0]), StringComparison.Ordinal); // lo que anuncia el lector de pantalla
                    Assert.Equal(file, All<TextBox>(dialog).Single().Text);
                    // Ningún botón queda cortado.
                    Assert.All(buttons, b => Assert.True(b.TranslatePoint(new Point(b.ActualWidth, 0), dialog).X <= dialog.ActualWidth && b.TranslatePoint(new Point(0, 0), dialog).X >= 0));
                    dialog.Close();
                }));
            }
        }
    }, minutes: 5);

    [Fact]
    public void TheButtons_AndTheKeyboard_DoWhatTheySay() => WpfThread.Run(() =>
    {
        Look(AppLanguage.Spanish, AppTheme.Light);
        SaveChoice Click(SaveProblem problem, int button) => Ask(problem, _file, d => Buttons(d)[button].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)));
        SaveChoice Key(SaveProblem problem, int key) => Ask(problem, _file, d => Press(d, key));
        Assert.Equal([SaveChoice.Retry, SaveChoice.Elsewhere, SaveChoice.Cancel], new[] { Click(Full, 0), Click(Full, 1), Click(Full, 2) });
        Assert.Equal([SaveChoice.Elsewhere, SaveChoice.Recreate, SaveChoice.Cancel], new[] { Click(Missing, 0), Click(Missing, 1), Click(Missing, 2) });

        Assert.Equal(SaveChoice.Retry, Key(Full, Enter));
        Assert.Equal(SaveChoice.Elsewhere, Key(Missing, Enter));
        Assert.All(new[] { Full, Changed, Damaged, Missing }, p => Assert.Equal(SaveChoice.Cancel, Key(p, Escape)));
        Assert.Equal([SaveChoice.Retry, SaveChoice.Elsewhere, SaveChoice.Recreate], new[] { Key(Full, 'R'), Key(Full, 'G'), Key(Missing, 'V') });
        Look(AppLanguage.English, AppTheme.Light);
        Assert.Equal([SaveChoice.Retry, SaveChoice.Elsewhere, SaveChoice.Recreate], new[] { Key(Full, 'R'), Key(Full, 'S'), Key(Missing, 'C') });
    }, minutes: 5);

    [Fact]
    public void ALongPath_CanBeRead_WithoutDeformingTheWindow() => WpfThread.Run(() =>
    {
        Look(AppLanguage.Spanish, AppTheme.Light);
        Size Measure(string file, string? picture = null, Action<SaveProblemDialog>? check = null)
        {
            Size size = default;
            Ask(Full, file, d =>
            {
                size = new Size(d.ActualWidth, d.ActualHeight);
                if (picture is not null) Picture(d, picture);
                check?.Invoke(d);
                d.Close();
            });
            return size;
        }
        var normal = Measure(@"C:\Documentos\Contrato.pdf");
        string folders = string.Concat(Enumerable.Range(1, 12).Select(i => $@"\Carpeta de ejemplo con un nombre extenso número {i}"));
        foreach (var (file, name) in new[]
        {
            (@"C:" + folders + @"\Informe.pdf", "aviso-ruta-larga"),
            (@"C:\Documentos\" + string.Concat(Enumerable.Repeat("NombreSinNingunEspacio", 11)) + ".pdf", "aviso-nombre-largo"),
            (@"\\servidor" + string.Concat(Enumerable.Repeat(folders, 50)) + @"\Informe.pdf", "aviso-ruta-extrema"), // cerca de 32.000 letras, el máximo de Windows
        })
        {
            var size = Measure(file, name, d =>
            {
                var path = All<TextBox>(d).Single();
                Assert.Equal(file, path.Text);
                Assert.True(path.ExtentWidth <= path.ViewportWidth + 1, "La ruta se sale por el costado.");
                if (file.Length > 250) Assert.True(path.LineCount > 3 && path.ExtentHeight > path.ViewportHeight);
                Assert.Equal(path.LineCount - 1, path.GetLastVisibleLineIndex()); // se ve el nombre del archivo
                path.ScrollToHome();
                path.UpdateLayout();
                Assert.Equal(0, path.GetFirstVisibleLineIndex()); // y se puede llegar hasta el principio
                path.SelectAll();
                Assert.Equal(file, path.SelectedText);
            });
            Assert.Equal(normal.Width, size.Width, 1.0);
            Assert.InRange(size.Height, normal.Height, normal.Height + 45); // dos líneas más, como mucho
        }
    }, minutes: 5);

    /// <summary>El botón destacado se dibuja con el acento elegido. Con el alto contraste de Windows, Thor.Accent es el color de Windows.</summary>
    [Fact]
    public void TheMainButton_UsesTheChosenAccent() => WpfThread.Run(() =>
    {
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            foreach (var tone in ThorTheme.Accents)
            {
                Look(AppLanguage.Spanish, theme, tone.Id);
                var expected = SystemParameters.HighContrast ? SystemColors.HighlightColor : ThorTheme.ToColor(theme == AppTheme.Dark ? tone.Dark : tone.Light);
                Ask(Full, _file, d =>
                {
                    if (tone.Id == "naranja") Picture(d, "aviso-acento-naranja-" + (theme == AppTheme.Dark ? "oscuro" : "claro") + (SystemParameters.HighContrast ? "-contraste" : ""));
                    var buttons = Buttons(d);
                    Assert.Equal(expected, Fill(d, buttons[0]));
                    Assert.NotEqual(expected, Fill(d, buttons[1]));
                    d.Close();
                });
            }
        }
    }, minutes: 5);

    /// <summary>El color con que se dibujó el fondo del botón, junto a su borde izquierdo.</summary>
    private static Color Fill(Window dialog, Button button)
    {
        var bitmap = new RenderTargetBitmap((int)dialog.ActualWidth, (int)dialog.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(dialog);
        var at = button.TranslatePoint(new Point(6, button.ActualHeight / 2), dialog);
        byte[] pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect((int)at.X, (int)at.Y, 1, 1), pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }

    [DllImport("user32.dll")]
    private static extern bool PostMessage(nint window, uint message, nint w, nint l);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Int32Rect corners);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint item);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(nint window, nint dc, uint how);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);

    /// <summary>La ventana tal como la dibuja Windows, aunque otra la tape.</summary>
    internal static void Picture(Window shown, string name)
    {
        WpfThread.Pump(); // lo último que cambió tiene que estar dibujado
        nint window = new WindowInteropHelper(shown).Handle;
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is not { Length: > 0 } workspace || !GetWindowRect(window, out var c)) return;
        int width = c.Width - c.X, height = c.Height - c.Y; // GetWindowRect entrega las cuatro esquinas, no el tamaño
        nint screen = GetDC(0), memory = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, width, height), old = SelectObject(memory, bitmap);
        PrintWindow(window, memory, 2);
        SelectObject(memory, old);
        var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        string dir = Directory.CreateDirectory(Path.Combine(workspace, "artifacts", "mediciones", "vistas")).FullName;
        using (var file = File.Create(Path.Combine(dir, name + ".png"))) new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } }.Save(file);
        DeleteObject(bitmap);
        DeleteDC(memory);
        _ = ReleaseDC(0, screen);
    }

}
