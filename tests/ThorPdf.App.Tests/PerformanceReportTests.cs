using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Pdf;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>«Medir rendimiento» dice qué proceso es el motor de cada documento y cómo está, preguntándoselo al documento.</summary>
[Collection("Preferencias")]
public sealed class PerformanceReportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-informe-{Guid.NewGuid():N}");
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;

    public PerformanceReportTests()
    {
        Directory.CreateDirectory(_dir);
        Preferences.FilePath = Path.Combine(_dir, "preferencias.json");
        RecentFiles.FilePath = Path.Combine(_dir, "recientes.json");
        Preferences.Reset();
        RecentFiles.Reset();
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
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void EachDocument_IsShownWithItsOwnEngine_AndItsState() => WpfThread.Run(() =>
    {
        Localization.Install();
        var w = new MainWindow { ShowActivated = false };
        var documents = (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        try
        {
            w.Show();
            foreach (string name in new[] { "Contrato", "Informe", "Plano", "Acta" })
            {
                string path = Path.Combine(_dir, name + ".pdf");
                File.WriteAllBytes(path, TestDocument.Build(4));
                WpfThread.Wait(w.OpenFileAsync(path));
                WpfThread.PumpUntil(() => documents[^1].Pages[0].Image is not null);
            }
            WpfThread.PumpUntil(() => documents[1].CanHibernate);
            WpfThread.Wait(documents[1].HibernateAsync());
            using (var engine = Process.GetProcessById(documents[2].EngineProcessId!.Value)) { engine.Kill(); engine.WaitForExit(); }
            Assert.Equal([DocumentEngine.Active, DocumentEngine.Resting, DocumentEngine.Active], new[] { 0, 1, 3 }.Select(i => documents[i].EngineState));

            foreach (var (language, theme) in new[] { (AppLanguage.Spanish, AppTheme.Light), (AppLanguage.English, AppTheme.Dark) })
            {
                Preferences.Language = language;
                Preferences.Theme = theme;
                Localization.Install();
                ThorTheme.Refresh(Application.Current);
                bool spanish = language == AppLanguage.Spanish;
                var window = new PerformanceWindow([.. documents]) { ShowActivated = false };
                window.Show();
                WpfThread.PumpUntil(() => window.Report.Contains("docs/pruebas", StringComparison.Ordinal));
                string report = window.Report;
                foreach (int i in new[] { 0, 3 })
                {
                    // El número de proceso de la línea es el del motor de ese documento, con su memoria.
                    var line = Regex.Match(report, $@".{documents[i].Title}. · (motor|engine) PID (\d+) · (activo|active): (\d+) MB .*, (\d+) MB .*CPU");
                    Assert.True(line.Success, report);
                    Assert.Equal(documents[i].EngineProcessId, int.Parse(line.Groups[2].Value));
                    Assert.True(int.Parse(line.Groups[4].Value) > 1);
                }
                Assert.Contains(spanish ? "«Informe.pdf» · sin motor · en reposo" : "“Informe.pdf” · no engine · resting", report, StringComparison.Ordinal);
                Assert.Matches(spanish ? "«Plano.pdf» · .*detenido" : "“Plano.pdf” · .*stopped", report);
                Assert.Matches(spanish ? @"apertura \d+ ms \(archivo \d+, espera de la ventana \d+, motor \d+, análisis \d+\)" : @"opened in \d+ ms \(file \d+, waiting for the window \d+, engine", report);
                Assert.DoesNotContain(_dir, report, StringComparison.OrdinalIgnoreCase); // nombres sí, rutas no
                SaveProblemDialogTests.Picture(window, $"rendimiento-{(spanish ? "es-claro" : "en-oscuro")}{(SystemParameters.HighContrast ? "-contraste" : "")}");
                window.Close();
                if (!spanish) continue;
                WpfThread.Wait(documents[2].LoadCommentsAsync()); // cualquier pedido descubre la caída; el informe ya lo decía antes
                WpfThread.PumpUntil(() => documents[2].EngineStopped);
                Assert.Equal(DocumentEngine.Stopped, documents[2].EngineState);
            }
        }
        finally
        {
            foreach (var doc in documents.ToList())
            {
                documents.Remove(doc);
                WpfThread.Wait(doc.DisposeAsync().AsTask());
            }
            w.Close();
        }
    }, minutes: 4);

    /// <summary>Leer el archivo no ocupa la ventana, y al abrir varios juntos las pestañas quedan en el orden pedido.</summary>
    [Fact]
    public void SeveralFilesAtOnce_KeepTheirOrder() => WpfThread.Run(() =>
    {
        Localization.Install();
        var w = new MainWindow { ShowActivated = false };
        var documents = (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;
        try
        {
            w.Show();
            string[] paths = [.. Enumerable.Range(1, 8).Select(i => Path.Combine(_dir, $"{i}.pdf"))];
            for (int i = 0; i < paths.Length; i++) File.WriteAllBytes(paths[i], TestDocument.Build(i == 0 ? 900 : 1)); // el primero, el más pesado
            WpfThread.Wait(Task.WhenAll(paths.Select(w.OpenFileAsync)));
            Assert.Equal(paths, documents.Select(d => d.FilePath));
            Assert.All(documents, d => Assert.True(d.IsLoaded, d.Error));
        }
        finally
        {
            foreach (var doc in documents.ToList())
            {
                documents.Remove(doc);
                WpfThread.Wait(doc.DisposeAsync().AsTask());
            }
            w.Close();
        }
    }, minutes: 3);
}
