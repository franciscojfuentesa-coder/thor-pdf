using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// La ventana real de Preferencias, abierta sobre la ventana principal: se cambia cada opción, muchas veces seguidas y sin
/// cerrarla, procesando todo lo pendiente del Dispatcher. Cualquier excepción hace fallar la prueba.
/// </summary>
[Collection("Preferencias")]
public sealed class PreferencesWindowTests : IDisposable
{
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-preferencias-{Guid.NewGuid():N}");

    public PreferencesWindowTests()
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
            DocumentViewModel.Reading = ReadingMode.Original;
            L.Use(null);
            LiveText.Instance.Refresh();
        });
        Directory.Delete(_dir, recursive: true);
    }

    private static void Prepare()
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        DocumentViewModel.Reading = Preferences.Reading;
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

    private static T ById<T>(DependencyObject root, string id) where T : FrameworkElement => All<T>(root).Single(e => AutomationProperties.GetAutomationId(e) == id);

    private static void ChooseLanguage(Window w, AppLanguage value) => ById<ComboBox>(w, "idioma").SelectedIndex = (int)value;

    private static void ChooseTheme(Window w, AppTheme value) => ById<ComboBox>(w, "tema").SelectedIndex = (int)value;

    private static void ChooseReading(Window w, ReadingMode value) => ById<RadioButton>(w, "lectura-" + value).IsChecked = true;

    private static void ChooseAccent(Window w, int index) => All<RadioButton>(w).Where(r => r.GroupName == "accent").ElementAt(index).IsChecked = true;

    private static void ChooseRecent(Window w, int count) => ById<ComboBox>(w, "recientes").SelectedItem = count;

    /// <summary>Lo elegido se ve en la ventana, quedó guardado en el disco y se está usando.</summary>
    private static void AssertInSync(Window w)
    {
        Preferences.Reset(); // como al volver a abrir THOR: se lee del archivo
        Assert.Equal((int)Preferences.Language, ById<ComboBox>(w, "idioma").SelectedIndex);
        Assert.Equal((int)Preferences.Theme, ById<ComboBox>(w, "tema").SelectedIndex);
        Assert.Equal("lectura-" + Preferences.Reading, AutomationProperties.GetAutomationId(All<RadioButton>(w).Single(r => r.GroupName == "reading" && r.IsChecked == true)));
        int accent = All<RadioButton>(w).Where(r => r.GroupName == "accent").ToList().FindIndex(r => r.IsChecked == true);
        Assert.Equal(Preferences.Accent, ThorTheme.Accents[accent].Id);
        Assert.Equal(Preferences.RecentCount, ById<ComboBox>(w, "recientes").SelectedItem);
        Assert.Equal(Preferences.UseEnglish, L.IsTranslated);
        Assert.Equal(L.T("Preferencias"), w.Title);
        var tone = ThorTheme.Accents[accent];
        Assert.Equal(ThorTheme.ToColor(ThemeBrushes.IsDark ? tone.Dark : tone.Light), ((SolidColorBrush)Application.Current.Resources["Thor.Accent"]).Color);

        // Ningún texto en el otro idioma, ni dos vistas previas, ni restos de un contenido anterior.
        var texts = All<TextBlock>(w).Select(t => t.Text).Where(t => t.Length > 0).ToList();
        Assert.Contains(L.F($"Vista previa: {L.T(tone.Name)}"), texts);
        Assert.Single(texts, t => t == L.T("Color de acento"));
        Assert.Equal(2, All<ComboBox>(w).Count(c => AutomationProperties.GetAutomationId(c) is "idioma" or "tema"));
        if (L.IsTranslated)
        {
            var english = Localization.LoadEnglish();
            Assert.DoesNotContain(texts, t => t != "Español" && english.TryGetValue(t, out string? translated) && translated != t);
        }
        else
        {
            Assert.Contains("Lectura del documento", texts);
        }
    }

    /// <summary>
    /// El recorrido del informe de la beta 8, por el camino real: documento abierto con un cambio sin guardar, Ctrl+, (cuadro
    /// modal), y todas las transiciones con la misma ventana.
    /// </summary>
    [Fact]
    public void EveryChange_WithTheSameWindowOpen_AndADocumentWithPendingChanges() => WpfThread.Run(() =>
    {
        Prepare();
        string path = Path.Combine(_dir, "Ejemplo.pdf");
        EngineMemoryExperiment.WriteIllustrated(path, 6, withText: true);
        var main = new MainWindow { ShowActivated = false };
        var documents = (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main)!;
        try
        {
            main.Show();
            WpfThread.Wait(main.OpenFileAsync(path));
            var doc = Assert.Single(documents);
            WpfThread.PumpUntil(() => doc.Pages[0].Image is not null);
            WpfThread.Wait(doc.AddStampAsync(doc.Pages[2], StampKind.Approved, 0.5, 0.2, 0xE0322D));
            doc.SetZoom(1.25);
            main.GoToPage(3);
            WpfThread.PumpUntil(() => doc.CurrentPage == 3);
            var before = (doc.CurrentPage, doc.Zoom, doc.HasUnsavedChanges, doc.CanUndoAnnotation, doc.EngineProcessId);
            Assert.True(doc.HasUnsavedChanges && doc.CanUndoAnnotation);

            Exception? failure = null;
            bool ran = false;
            main.Dispatcher.BeginInvoke(() =>
            {
                var preferences = Application.Current.Windows.OfType<PreferencesWindow>().Single();
                try
                {
                    WpfThread.Pump();
                    void Step(Action change)
                    {
                        change();
                        WpfThread.Pump();
                        AssertInSync(preferences);
                        Assert.True(preferences.IsVisible);
                        Assert.Equal(before, (doc.CurrentPage, doc.Zoom, doc.HasUnsavedChanges, doc.CanUndoAnnotation, doc.EngineProcessId));
                    }

                    for (int round = 0; round < 5; round++)
                    {
                        Step(() => ChooseLanguage(preferences, AppLanguage.English));
                        Step(() => ChooseReading(preferences, ReadingMode.Sepia));
                        Step(() => ChooseReading(preferences, ReadingMode.Dark));
                        Step(() => ChooseReading(preferences, ReadingMode.Gray));
                        Step(() => ChooseReading(preferences, ReadingMode.Original));
                        Step(() => ChooseTheme(preferences, AppTheme.Dark));
                        Step(() => ChooseTheme(preferences, AppTheme.Light));
                        Step(() => ChooseTheme(preferences, AppTheme.System));
                        Step(() => ChooseLanguage(preferences, AppLanguage.Spanish));
                        for (int a = ThorTheme.Accents.Length - 1; a >= 0; a--) Step(() => ChooseAccent(preferences, a));
                        foreach (int count in new[] { 5, 20, 15, 10 }) Step(() => ChooseRecent(preferences, count));
                    }

                    // Muchos cambios sin dejar que la ventana termine ninguno.
                    for (int i = 0; i < 30; i++)
                    {
                        ChooseLanguage(preferences, i % 2 == 0 ? AppLanguage.English : AppLanguage.Spanish);
                        ChooseTheme(preferences, i % 2 == 0 ? AppTheme.Dark : AppTheme.Light);
                        ChooseReading(preferences, (ReadingMode)(i % 4));
                        ChooseAccent(preferences, i % ThorTheme.Accents.Length);
                        ChooseRecent(preferences, Preferences.RecentChoices[i % 4]);
                    }
                    Step(() => { });
                    Assert.Equal((AppLanguage.Spanish, AppTheme.Light, (ReadingMode)(29 % 4)), (Preferences.Language, Preferences.Theme, Preferences.Reading));

                    Step(() => ((PreferencesWindow)preferences).RestoreDefaults());
                    Assert.True(Preferences.AreDefaults);
                    Step(() => ((PreferencesWindow)preferences).RestoreDefaults());
                    Step(() => ChooseLanguage(preferences, AppLanguage.Spanish)); // y después de restablecer se sigue usando
                    Step(() => ChooseReading(preferences, ReadingMode.Dark));
                    ran = true;
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
                finally
                {
                    preferences.Close();
                }
            }, System.Windows.Threading.DispatcherPriority.Background);
            AppCommands.Preferences.Execute(null, main); // como Ctrl+, : no vuelve hasta que se cierra
            if (failure is not null) throw new InvalidOperationException(failure.ToString());
            Assert.True(ran);

            // El documento quedó en el último modo elegido y el deshacer funciona.
            WpfThread.PumpUntil(() => doc.Pages.Where(p => p.IsRealized).All(p => p.Image is not null && p.RenderedMode == ReadingMode.Dark));
            Assert.Equal(before, (doc.CurrentPage, doc.Zoom, doc.HasUnsavedChanges, doc.CanUndoAnnotation, doc.EngineProcessId));
            WpfThread.Wait(doc.UndoAnnotationAsync());
            Assert.False(doc.CanUndoAnnotation);

            // Al volver a abrir THOR, la ventana muestra lo guardado.
            Preferences.Reset();
            var again = new PreferencesWindow { ShowActivated = false };
            again.Show();
            WpfThread.Pump();
            AssertInSync(again);
            Assert.True(ById<RadioButton>(again, "lectura-Dark").IsChecked);
            again.Close();
        }
        finally
        {
            foreach (var doc in documents.ToList()) WpfThread.Wait(doc.DisposeAsync().AsTask());
            documents.Clear();
            main.Close();
            WpfThread.Pump();
        }
    });
}
