using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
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
/// Lo que oye un lector de pantalla, el recorrido con Tab y las ventanas en pantallas pequeñas. No reemplaza a oír el Narrador: comprueba
/// lo que Windows le entrega.
/// </summary>
[Collection("Preferencias")]
public sealed class AccessibilityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-acceso-{Guid.NewGuid():N}");
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;

    public AccessibilityTests()
    {
        Directory.CreateDirectory(_dir);
        Preferences.FilePath = Path.Combine(_dir, "preferencias.json");
        RecentFiles.FilePath = Path.Combine(_dir, "recientes.json");
        Preferences.Reset();
        RecentFiles.Reset();
        Preferences.Language = AppLanguage.Spanish; // no el del Windows donde se prueba
    }

    public void Dispose()
    {
        WpfThread.Run(() =>
        {
            Preferences.FilePath = _previousPreferences;
            RecentFiles.FilePath = _previousRecent;
            Preferences.Reset();
            RecentFiles.Reset();
            ThorTheme.Refresh(Application.Current);
            L.Use(null);
            LiveText.Instance.Refresh();
        });
        ResponsiveWindows.PretendArea = null;
        Directory.Delete(_dir, recursive: true);
    }

    private struct Corners
    {
        public int Left, Top, Right, Bottom;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint window, out Corners area);

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var deeper in All<T>(child)) yield return deeper;
        }
    }

    /// <summary>Controles a la vista cuyo nombre para el lector de pantalla está vacío, es solo un dibujo o es el de una clase del programa.</summary>
    private static List<string> Nameless(DependencyObject root, string where)
    {
        var bad = new List<string>();
        foreach (var control in All<Control>(root))
        {
            if (!control.IsVisible || !control.IsHitTestVisible || control.TemplatedParent is ScrollBar or ComboBox or Slider or TextBoxBase or PasswordBox) continue;
            if (control is not (ButtonBase or TextBoxBase or PasswordBox or ComboBox or ListBoxItem or TabItem or Slider or ListBox)) continue;
            if (control is RepeatButton || UIElementAutomationPeer.CreatePeerForElement(control) is not { } peer) continue;
            string name = peer.GetName();
            if (name.Any(char.IsLetterOrDigit) && !name.Contains("ThorPdf.", StringComparison.Ordinal)) continue;
            bad.Add($"{where}: {control.GetType().Name} «{control.Name}» {(control as ContentControl)?.Content} ayuda «{control.ToolTip}» nombre «{name}»");
        }
        return bad;
    }

    [Fact]
    public void EveryControl_HasANameForScreenReaders() => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { ShowActivated = false };
        var documents = (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        try
        {
            RecentFiles.Add(@"C:\Ejemplos\Contrato.pdf");
            w.Show();
            WpfThread.Pump();
            var bad = Nameless(w, "Inicio sin documento");
            string path = Path.Combine(_dir, "Ejemplo.pdf");
            EngineMemoryExperiment.WriteIllustrated(path, 3, withText: true);
            WpfThread.Wait(w.OpenFileAsync(path));
            var doc = documents.Single();
            WpfThread.Wait(doc.AddNoteAsync(doc.Pages[0], 0.5, 0.5, "Nota", 0xFFE600));
            foreach (var tab in All<RadioButton>(w).Where(r => r.Name.StartsWith("Ribbon", StringComparison.Ordinal)).ToList())
            {
                tab.IsChecked = true;
                WpfThread.Pump();
                bad.AddRange(Nameless(w, tab.Name));
            }
            foreach (var panel in All<TabItem>(w).ToList())
            {
                panel.IsSelected = true;
                WpfThread.Pump();
                bad.AddRange(Nameless(w, "Panel " + UIElementAutomationPeer.CreatePeerForElement(panel)?.GetName()));
            }
            Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad.Distinct()));
        }
        finally
        {
            foreach (var doc in documents.ToList()) WpfThread.Wait(doc.DisposeAsync().AsTask());
            documents.Clear();
            w.Close();
        }
    });

    /// <summary>Las ventanas secundarias, con el área útil de una pantalla Full HD al 200 % (960 × 500) y del tamaño que tienen normalmente.</summary>
    [Fact]
    public void Dialogs_FitSmallScreens_AndAreReachableWithTheKeyboard() => WpfThread.Run(() =>
    {
        foreach (var language in new[] { AppLanguage.Spanish, AppLanguage.English })
        {
            Preferences.Language = language;
            Localization.Install();
            ThorTheme.Refresh(Application.Current);
            var report = new ProcessedDocument([], [.. Enumerable.Range(0, 24).Select(_ => "No se revisa el contenido visible de las páginas (texto e imágenes). Para quitar datos que se ven, use Ocultar información.")])
            {
                Sections = [.. Enumerable.Range(0, 24).Select(i => (NoteSection)(i % 5))],
            };
            var windows = new (string Name, Func<Window> Create)[]
            {
                ("preferencias", () => new PreferencesWindow()), ("acerca", () => new AboutWindow()), ("seguridad", () => new SecurityWindow()), ("lote", () => new BatchWindow([])),
                ("atajos", () => new ShortcutsWindow()), ("informe", () => new ReportWindow("Informe", @"C:\Ejemplos\Copia.pdf", report)),
                ("contraseña", () => Private(typeof(PasswordDialog), "Contrato.pdf", false, false, null)), ("proteger", () => Private(typeof(ProtectDialog), "Contrato.pdf")),
                ("comprimir", () => new CompressDialog("Contrato.pdf", 18_400_000, _ => Task.FromResult(new CompressEstimate(11_000_000, 9)))),
                ("comparar", () => new CompareWindow("Tamaño: 17,5 MB → 4,8 MB (−73 %).\n9 imágenes recomprimidas.", 9, 2, _ => new Size(816, 1056), (_, _, _) => Task.FromResult<ImageSource>(new DrawingImage()))),
                ("organizar", () => new OrganizeDialog("Contrato", 48, 3, OrganizeOperation.Extract, [])),
                ("dividir", () => new OrganizeDialog("Contrato", 48, 3, OrganizeOperation.Split, [new(0, "Uno", 0), new(0, "Dos", 9), new(1, "Dos A", 12)])),
                ("en-blanco", () => new BlankPageDialog(new OrganizerItem(0, 0, "", 612, 792, 0) { Position = 1 }, true)),
                ("recortar", () => new PageShapeDialog([new OrganizerItem(0, 0, "", 612, 792, 0) { Position = 1 }])),
                ("intercalar", () => new InterleaveDialog("Anversos.pdf", 12, "Reversos.pdf", 11)),
                ("tamaño", () => new TargetMissedDialog(1_048_576, 11_102_282, 8_694_249, true)),
                ("imprimir", () =>
                {
                    var print = new Printing.PrintWindow((_, _) => Task.FromResult<ImageSource>(new DrawingImage()), c => c.Pages.Length, 3, 0, true);
                    print.ShowComments([0, 2]);
                    return print;
                }),
                ("limpiar", () => Private(typeof(SanitizeDialog), "Contrato.pdf", new HiddenDataReport(["Autor: Ejemplo"], 2, 1, 5, 3, true) { FilledFields = 4, Layers = 2, HiddenLayers = 1, LayerPages = [0], Signatures = 1 })),
                ("disco", () => new SaveProblemDialog(SaveProblem.From(new DiskFullException(325_600_000, 125_900_000, new IOException("", unchecked((int)0x80070070))))!, @"C:\Ejemplos\Contrato.pdf")),
            };
            var bad = new List<string>();
            foreach (var (name, create) in windows)
            {
                foreach (var area in new Rect?[] { new Rect(0, 0, 960, 500), null })
                {
                    ResponsiveWindows.PretendArea = area;
                    var window = create();
                    window.WindowStartupLocation = WindowStartupLocation.Manual;
                    (window.Left, window.Top) = (0, 0);
                    window.Show();
                    WpfThread.Pump();
                    Thread.Sleep(150);
                    WpfThread.Pump();
                    string where = $"{name}-{language}{(area is null ? "" : "-960x500")}";
                    if (area is { } small && (window.ActualWidth > small.Width || window.ActualHeight > small.Height)) bad.Add($"{where}: mide {window.ActualWidth:0}×{window.ActualHeight:0}");
                    // Lo que de verdad se ve: el interior de la ventana según Windows, no según WPF.
                    GetClientRect(new System.Windows.Interop.WindowInteropHelper(window).Handle, out var inside);
                    var toUnits = PresentationSource.FromVisual(window)!.CompositionTarget!.TransformFromDevice;
                    var client = toUnits.Transform(new Point(inside.Right, inside.Bottom));
                    if (area is { } limit && (client.X > limit.Width || client.Y > limit.Height)) bad.Add($"{where}: Windows la muestra de {client.X:0}×{client.Y:0}");
                    var buttons = All<Button>((FrameworkElement)window.Content).Where(b => b.IsVisible && !Scrolls(b, window)).ToList();
                    foreach (var button in buttons)
                    {
                        var at = button.TransformToAncestor(window).TransformBounds(new Rect(button.RenderSize));
                        if (at.Left < -0.5 || at.Top < -0.5 || at.Right > client.X + 0.5 || at.Bottom > client.Y + 0.5)
                        {
                            bad.Add($"{where}: el botón «{UIElementAutomationPeer.CreatePeerForElement(button)?.GetName()}» queda fuera ({at} de {client.X:0}×{client.Y:0})");
                        }
                    }
                    if (buttons.Count == 0) bad.Add($"{where}: sin botones siempre a la vista");
                    if (area is not null)
                    {
                        if (language == AppLanguage.Spanish) SaveProblemDialogTests.Picture(window, "pequena-" + name);
                        window.Close();
                        continue;
                    }
                    bad.AddRange(Nameless(window, name));
                    // Tab llega a cada botón y casilla activos, y da la vuelta sin quedarse atrapado.
                    window.Activate();
                    var seen = new HashSet<object>();
                    (Keyboard.FocusedElement as UIElement ?? window).MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                    for (int i = 0; i < 400 && Keyboard.FocusedElement is UIElement focused; i++)
                    {
                        if (!seen.Add(focused)) break;
                        focused.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                    }
                    if (window.IsActive)
                    {
                        foreach (var control in All<ButtonBase>(window).Where(b => b is Button or CheckBox && b.IsVisible && b.IsEnabled && b.Focusable && b.IsTabStop && KeyboardNavigation.GetTabNavigation(VisualTreeHelper.GetParent(b)) is not KeyboardNavigationMode.Once))
                        {
                            if (!seen.Contains(control)) bad.Add($"{name}: Tab no llega a «{UIElementAutomationPeer.CreatePeerForElement(control)?.GetName()}»");
                        }
                    }
                    window.Close();
                }
            }
            Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad.Distinct()));
        }

        ResponsiveWindows.PretendArea = null;

        static Window Private(Type type, params object?[] arguments) =>
            (Window)type.GetConstructors(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).Single().Invoke(arguments);
        static bool Scrolls(DependencyObject element, Window window)
        {
            for (var at = VisualTreeHelper.GetParent(element); at is not null && at != window; at = VisualTreeHelper.GetParent(at))
            {
                if (at is ScrollViewer { ComputedVerticalScrollBarVisibility: Visibility.Visible }) return true;
            }
            return false;
        }
    }, minutes: 4);

    /// <summary>Full HD al 150 % son 1280 × 680 útiles: la ventana de siempre no cabía y la barra de título quedaba por encima del borde.</summary>
    [Fact]
    public void MainWindow_StartsInsideTheScreen() => WpfThread.Run(() =>
    {
        var w = new MainWindow { ShowActivated = false };
        w.Show();
        WpfThread.Pump();
        var screen = SystemParameters.WorkArea;
        DocumentNoticesTests.Report($"Ventana principal en un área de {screen.Width:0}×{screen.Height:0}: {w.Left:0},{w.Top:0} de {w.ActualWidth:0}×{w.ActualHeight:0}");
        Assert.True(w.Top >= screen.Top - 0.5 && w.Left >= screen.Left - 0.5, $"{w.Left}, {w.Top}");
        Assert.True(w.ActualWidth <= Math.Max(screen.Width, w.MinWidth) + 0.5 && w.ActualHeight <= Math.Max(screen.Height, w.MinHeight) + 0.5);
        // Los monitores que no hay aquí, con el mismo cálculo.
        Size usual = new(1280, 840), min = new(w.MinWidth, w.MinHeight);
        foreach (var (area, expected) in new (Rect, Rect?)[]
        {
            (new Rect(0, 0, 1280, 672), new Rect(0, 0, 1280, 672)),        // Full HD al 150 %
            (new Rect(0, 0, 960, 492), new Rect(0, 0, 960, 492)),          // Full HD al 200 %
            (new Rect(0, 0, 1536, 816), new Rect(128, 0, 1280, 816)),      // Full HD al 125 %
            (new Rect(-1280, 0, 1280, 672), new Rect(-1280, 0, 1280, 672)), // segundo monitor a la izquierda
            (new Rect(0, 0, 640, 400), new Rect(0, 0, 720, 480)),          // más chico que el mínimo: al menos la barra de título queda a la vista
            (new Rect(1920, 0, 2560, 1392), null),
        })
        {
            Assert.Equal(expected, ResponsiveWindows.Fit(usual, min, area));
        }
        w.Close();
    });
}
