using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// La beta 3 de la 1.3.1: siempre una fila de herramientas, menú «Más», motivos de lo desactivado, herramienta en uso y nombres
/// de pestañas que se distinguen. En la compilación deja imágenes de las siete categorías.
/// </summary>
[Collection("Preferencias")]
public sealed class ToolBarTests : IDisposable
{
    private static readonly string[] Categories = ["Home", "Edit", "Comment", "Organize", "Protect", "Convert", "Tools"];

    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-barra-{Guid.NewGuid():N}");

    public ToolBarTests()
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
            L.Use(null);
            LiveText.Instance.Refresh();
        });
        Directory.Delete(_dir, recursive: true);
    }

    private static T Named<T>(MainWindow w, string name) where T : class => (T)w.FindName(name);

    private static List<ToolRow> Rows(MainWindow w) => [.. Named<StackPanel>(w, "ToolBars").Children.OfType<ToolRow>()];

    private static ObservableCollection<DocumentViewModel> Documents(MainWindow w) =>
        (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;

    private DocumentViewModel Open(MainWindow w, string name)
    {
        string path = Path.Combine(_dir, name);
        if (!File.Exists(path)) EngineMemoryExperiment.WriteIllustrated(path, 1, withText: true);
        WpfThread.Wait(w.OpenFileAsync(path));
        return Documents(w).Single(d => d.FilePath == path);
    }

    private static void Refresh(MainWindow w)
    {
        typeof(MainWindow).GetMethod("UpdateTools", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, null);
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        WpfThread.Pump();
    }

    private static void WithWindow(Action<MainWindow> test) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { ShowActivated = false };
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

    /// <summary>Sin documento solo se ofrece lo que funciona sin él, y lo demás explica qué falta.</summary>
    [Fact]
    public void WithoutADocument_OnlyWhatWorksIsEnabled() => WithWindow(w =>
    {
        Refresh(w);
        var tools = Rows(w).SelectMany(r => r.Buttons).ToList();
        string[] enabled = [.. tools.Where(b => b.IsEnabled).Select(ToolRow.Label)];
        Assert.Equal(["Abrir", "Pantalla completa", "Seguridad y autoprueba", "Desde imágenes", "Desde Office", "Procesar varios archivos",
            "Medir rendimiento", "Preferencias", "Atajos de teclado", "Acerca de THOR PDF"], enabled);
        Assert.All(tools.Where(b => !b.IsEnabled), b =>
        {
            Assert.Contains("abra primero un PDF", (string)b.ToolTip, StringComparison.Ordinal);
            Assert.True(ToolTipService.GetShowOnDisabled(b));
        });
        Assert.All(tools, b => Assert.False(string.IsNullOrWhiteSpace(b.ToolTip as string), ToolRow.Label(b) + " no tiene ayuda."));

        // Con un documento, todo menos lo que necesita algo más; y de vuelta en Inicio, otra vez apagado.
        var doc = Open(w, "Ejemplo.pdf");
        Refresh(w);
        var off = tools.Where(b => !b.IsEnabled).ToDictionary(b => ToolRow.Label(b) + Rows(w).FindIndex(r => r.Buttons.Contains(b)), b => (string)b.ToolTip);
        Assert.Equal(["Aplicar ocultación…4", "Deshacer1", "Deshacer2", "Marcar texto4", "Quitar contraseña4", "Quitar marcado2", "Quitar todas4",
            "Quitar última4", "Rehacer1", "Rehacer2", "Resaltar2", "Subrayar2", "Tachar2"], off.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("seleccione primero texto", off["Resaltar2"], StringComparison.Ordinal);
        Assert.Contains("no tiene contraseña", off["Quitar contraseña4"], StringComparison.Ordinal);
        Assert.Contains("no hay zonas marcadas", off["Quitar todas4"], StringComparison.Ordinal);
        WpfThread.Wait(doc.AddNoteAsync(doc.Pages[0], 0.5, 0.5, "Nota", 0xFFE600));
        Refresh(w);
        Assert.All(tools.Where(b => ToolRow.Label(b) == "Deshacer"), b => Assert.True(b.IsEnabled));
        AppCommands.CloseTab.CanExecute(null, w);
        Named<TabControl>(w, "Tabs").SelectedItem = null;
        Refresh(w);
        Assert.Contains("elija la pestaña de un documento", (string)tools.First(b => !b.IsEnabled).ToolTip, StringComparison.Ordinal);
    });

    [Fact]
    public void TheToolInUse_IsMarked() => WithWindow(w =>
    {
        Open(w, "Ejemplo.pdf");
        Refresh(w);
        string[] Active() => [.. Rows(w).SelectMany(r => r.Buttons).Where(Tool.GetIsActive).Select(ToolRow.Label)];
        Assert.Empty(Active());
        foreach (var (row, label) in new[] { (2, "Nota"), (2, "Dibujo"), (4, "Marcar zonas"), (1, "Editar texto"), (1, "Imágenes") })
        {
            var button = Rows(w)[row].Buttons.Single(b => ToolRow.Label(b) == label);
            void Press()
            {
                if (button.Command is System.Windows.Input.RoutedCommand command) command.Execute(null, w);
                else button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
                Refresh(w);
            }
            Press();
            Assert.Equal([label], Active());
            Assert.Equal("En uso", AutomationProperties.GetItemStatus(button));
            if (label == "Dibujo")
            {
                Named<RadioButton>(w, "RibbonComment").IsChecked = true;
                WpfThread.Pump();
                LookTests.Save(w, "beta3-herramienta-en-uso");
            }
            Press(); // el mismo botón la termina
            Assert.Empty(Active());
        }
    });

    /// <summary>Guardar guarda; la flecha ofrece las otras formas.</summary>
    [Fact]
    public void Save_HasItsOtherWaysInTheArrow() => WithWindow(w =>
    {
        var save = Named<Button>(w, "SaveButton");
        var more = Named<Button>(w, "SaveMoreButton");
        Assert.Same(System.Windows.Input.ApplicationCommands.Save, save.Command);
        Assert.Equal(["_Guardar", "Guardar _como…", "Guardar una co_pia…", "Guardar una copia más _liviana…"], more.ContextMenu!.Items.OfType<MenuItem>().Select(i => i.Header));
        Assert.False(save.IsEnabled || more.IsEnabled);
        Assert.InRange(more.TranslatePoint(new Point(), w).X - save.TranslatePoint(new Point(save.ActualWidth, 0), w).X, -0.5, 0.5);
    });

    [Theory]
    [InlineData("Informe de ventas 2026 región norte.pdf", "Informe de ventas 2026 región sur.pdf", 24, "Informe de ventas…norte")]
    [InlineData("Informe de ventas 2026 región norte.pdf", "Informe de ventas 2026 región sur.pdf", 14, "Informe…norte")]
    [InlineData("Informe de ventas 2026 región norte.pdf", "Informe de ventas 2026 región sur.pdf", 40, null)]  // cabe entero
    [InlineData("Informe de ventas 2026 región norte.pdf", "Manual de usuario.pdf", 14, null)]                   // no se parecen: basta el principio
    [InlineData("Acta 12 de la reunión de directorio.pdf", "Acta 13 de la reunión de directorio.pdf", 16, null)] // la diferencia ya se ve
    [InlineData("Contrato_2026_v1_final.pdf", "Contrato_2026_v2_final.pdf", 16, "Contrat…v1_final")]
    [InlineData("Informe de ventas 2026 región norte.pdf", "Informe de ventas 2026 región sur.pdf", 6, "…norte")]    // muy angosta
    [InlineData("Contrato de arriendo - anexo firmado por ambas partes.pdf", "Contrato de arriendo.pdf", 22, null)]
    public void TabNames_KeepWhatTellsThemApart(string name, string other, int width, string? expected)
    {
        int shared = TabName.SharedStart(name, other);
        string shown = TabName.Shorten(name, shared, t => t.Length <= width);
        if (expected is null)
        {
            // Se corta por el final (lo hace el control) o termina distinguiéndose.
            Assert.True(shown == name || shown.Contains('…'));
            if (shown == name && name.Length > width && shared >= 6) Assert.True(shared + 4 <= width);
            return;
        }
        Assert.Equal(expected, shown);
        Assert.True(shown.Length <= width);
    }

    [Fact]
    public void Tabs_WithSimilarNames_AreToldApart() => WithWindow(w =>
    {
        w.Width = 1100;
        for (int i = 1; i <= 6; i++) Open(w, $"Informe mensual de ventas y cobranzas 2026 - {(i == 6 ? "resumen" : "región " + i)}.pdf");
        Open(w, "Notas.pdf");
        WpfThread.Pump();
        var strip = Named<ListBox>(w, "DocTabStrip");
        var names = Visuals(strip).OfType<TabName>().Select(n => n.Shown).ToList();
        Assert.Equal(7, names.Count);
        Assert.Equal(7, names.Distinct().Count());
        Assert.All(names.Take(5), n => Assert.StartsWith("Info", n, StringComparison.Ordinal));
        Assert.Contains(names, n => n.Contains("…res", StringComparison.Ordinal));
        Assert.Equal("Notas.pdf", names[6]);
        LookTests.Save(w, "beta3-pestanas-parecidas");
    });

    private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(root); i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in Visuals(child)) yield return nested;
        }
    }

    /// <summary>En cada tamaño, idioma y categoría: una sola fila del mismo alto, nada cortado y lo que no cabe, en «Más».</summary>
    [Theory]
    [InlineData(720, false, false)]
    [InlineData(1024, true, true)]
    [InlineData(1280, false, false)]
    [InlineData(1280, true, true)]
    [InlineData(1920, false, true)]
    public void EveryCategory_FitsInOneRow(int width, bool english, bool dark) => WpfThread.Run(() =>
    {
        Preferences.Language = english ? AppLanguage.English : AppLanguage.Spanish;
        Preferences.Theme = dark ? AppTheme.Dark : AppTheme.Light;
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var window = new MainWindow();
        var content = (FrameworkElement)window.Content;
        window.Content = null;
        var host = new Border { Width = width, Height = 720, Child = content, Resources = window.Resources };
        host.SetResourceReference(Border.BackgroundProperty, "Thor.Base");
        host.SetResourceReference(TextElement.ForegroundProperty, "Thor.Text");
        host.CommandBindings.AddRange(window.CommandBindings);
        if (NameScope.GetNameScope(window) is { } scope) NameScope.SetNameScope(host, scope);
        using var source = new HwndSource(new HwndSourceParameters("vista", width, 720) { WindowStyle = unchecked((int)0x80000000) }) { RootVisual = host };
        WpfThread.Pump();
        var doc = Open(window, "Ejemplo.pdf");
        WpfThread.PumpUntil(() => doc.Pages[0].Image is not null);
        var bars = Named<StackPanel>(window, "ToolBars");
        double height = bars.ActualHeight;
        for (int i = 0; i < Categories.Length; i++)
        {
            Named<RadioButton>(window, "Ribbon" + Categories[i]).IsChecked = true;
            Refresh(window);
            var row = Rows(window)[i];
            Assert.True(row.IsVisible);
            Assert.Equal(height, bars.ActualHeight, 1);
            double right = 0;
            foreach (var button in row.Buttons.Append(row.More).Where(b => b.IsVisible))
            {
                var area = button.TransformToAncestor(host).TransformBounds(new Rect(button.RenderSize));
                Assert.True(area.Left >= right - 0.5 && area.Right <= width + 0.5, $"{Categories[i]}: «{ToolRow.Label(button)}» queda en {area} ({width})");
                right = area.Right;
            }
            // Todo lo que no se ve está en el menú, y nada más.
            var hidden = row.Buttons.Where(b => !b.IsVisible).ToList();
            Assert.Equal(hidden, row.Overflow);
            Assert.Equal(hidden.Count > 0, row.More.IsVisible);
            var items = row.BuildMenu().Items.OfType<MenuItem>().ToList();
            Assert.Equal(hidden, items.Select(m => (Button)m.Tag));
            Assert.All(items, m => Assert.False(string.IsNullOrEmpty(((TextBlock)m.Header).Text)));
            if (width >= 1900) Assert.Empty(hidden);
            if (width is 1280 or 720) LookTests.Save(host, $"beta3-{width}-{(english ? "en" : "es")}-{i + 1}-{Categories[i].ToLowerInvariant()}");
        }
        // Las categorías y el buscador también comparten una fila.
        var tabs = Named<StackPanel>(window, "RibbonTabs");
        var last = tabs.Children.OfType<FrameworkElement>().Last();
        double tabsRight = last.TranslatePoint(new Point(last.ActualWidth, 0), host).X;
        Assert.True(tabsRight <= Named<Button>(window, "FindButton").TranslatePoint(new Point(), host).X + 0.5, "El buscador tapa las categorías.");
        WpfThread.Wait(doc.DisposeAsync().AsTask());
    });

    /// <summary>Una herramienta elegida en «Más» hace lo mismo que su botón.</summary>
    [Fact]
    public void TheMoreMenu_RunsTheTool() => WithWindow(w =>
    {
        w.Width = 720;
        Open(w, "Ejemplo.pdf");
        Named<RadioButton>(w, "RibbonProtect").IsChecked = true;
        Refresh(w);
        var row = Rows(w)[4];
        var item = row.BuildMenu().Items.OfType<MenuItem>().Single(m => ToolRow.Label((Button)m.Tag) == "Quitar todas");
        Assert.False(item.IsEnabled);
        Assert.Contains("no hay zonas marcadas", (string)item.ToolTip, StringComparison.Ordinal);
        Named<RadioButton>(w, "RibbonComment").IsChecked = true;
        Refresh(w);
        row = Rows(w)[2];
        item = row.BuildMenu().Items.OfType<MenuItem>().First(m => ToolRow.Label((Button)m.Tag) == "Dibujo" || ToolRow.Label((Button)m.Tag) == "Texto");
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        Refresh(w);
        Assert.True(Tool.GetIsActive((Button)item.Tag));
        Named<RadioButton>(w, "RibbonProtect").IsChecked = true;
        Refresh(w);
        var menu = Rows(w)[4].BuildMenu();
        menu.PlacementTarget = Rows(w)[4].More;
        menu.IsOpen = true;
        WpfThread.PumpUntil(() => menu.IsLoaded && menu.ActualHeight > 50);
        LookTests.Save(menu, "beta3-menu-mas");
        menu.IsOpen = false;
    });
}
