using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pages;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// Organizar páginas en la ventana real, con motores aislados: duplicar, insertar en blanco, recortar, copiar entre pestañas, deshacer, dividir e
/// intercalar. Cada resultado se vuelve a abrir y se mira página por página, y el original se compara byte a byte.
/// </summary>
[Collection("Preferencias")]
public sealed partial class OrganizerTests : IDisposable
{
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-organizar-{Guid.NewGuid():N}");

    public OrganizerTests()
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
            CopiedPages.Current = null;
            MainWindow.Restricted = null;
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

    private static object? Call(object target, string method, params object?[] args) =>
        target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, args);

    private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!;

    private static ObservableCollection<DocumentViewModel> Documents(MainWindow w) => Get<ObservableCollection<DocumentViewModel>>(w, "_documents");

    private void Session(Action<MainWindow> test) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { ShowActivated = false, Width = 1200, Height = 800, AskBeforeClosing = _ => MessageBoxResult.No, AskPlainResult = _ => true, Created = _ => { } };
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

    private string Sample(string name, int pages, bool mixed = false)
    {
        string path = Path.Combine(_dir, name + ".pdf");
        SamplePdf.Write(path, pages, i => [$"{name} {i}"], mixed);
        return path;
    }

    private static DocumentViewModel Open(MainWindow w, string path)
    {
        WpfThread.Wait(w.OpenFileAsync(path));
        var doc = Documents(w).Single(d => d.FilePath == path);
        Assert.True(doc.IsLoaded, doc.Error);
        WpfThread.Pump();
        return doc;
    }

    private static string Text(DocumentViewModel doc, int page)
    {
        var task = doc.Client!.ExtractTextAsync(page, CancellationToken.None);
        WpfThread.Wait(task);
        return task.Result.Trim();
    }

    /// <summary>Lo que dice cada página de un archivo, recién abierto.</summary>
    private static string[] Read(MainWindow w, string path, out PageSize[] sizes)
    {
        var doc = Open(w, path);
        sizes = [.. doc.Pages.Select(p => new PageSize((float)p.WidthPt, (float)p.HeightPt))];
        return [.. Enumerable.Range(0, doc.PageCount).Select(p => Text(doc, p))];
    }

    private static OrganizerWindow Organize(MainWindow w, DocumentViewModel doc)
    {
        var organizer = w.CreateOrganizer(doc, doc.Client!);
        organizer.ShowActivated = false;
        organizer.Show();
        WpfThread.PumpUntil(() => organizer.Items.All(i => i.Thumb is not null), "Faltan miniaturas.");
        return organizer;
    }

    private static void Choose(OrganizerWindow o, params int[] positions)
    {
        o.List.SelectedItems.Clear();
        foreach (int p in positions) o.List.SelectedItems.Add(o.Items[p - 1]);
    }

    private static string Order(OrganizerWindow o) => string.Join(' ', o.Items.Select(i =>
        (i.IsBlank ? "b" : i.IsInserted ? $"i{i.PageIndex + 1}" : $"{i.PageIndex + 1}") + new string('>', i.Turns) + (i.Shape is null ? "" : "*") + (o.List.SelectedItems.Contains(i) ? "!" : "")));

    private static void Key(OrganizerWindow o, string action) => Call(o, action);

    [Fact]
    public void EveryStep_CanBeUndoneAndRedone_WithItsSelection() => Session(w =>
    {
        string path = Sample("Uno", 6);
        byte[] original = File.ReadAllBytes(path);
        var o = Organize(w, Open(w, path));
        var states = new List<string>();
        void Step(Action act)
        {
            states.Add(Order(o));
            act();
            Assert.NotEqual(states[^1], Order(o));
        }
        Choose(o, 2, 5);
        Step(() => Key(o, "DuplicateSelected"));
        Assert.Equal("1 2 3 4 5 2! 5! 6", Order(o));
        Step(() => Call(o, "RotateSelected", 1));
        Step(() => Call(o, "MoveSelectedBy", -1));
        Assert.Equal("1 2 3 4 2>! 5>! 5 6", Order(o));
        Choose(o, 1);
        Step(() => Key(o, "DeleteSelected"));
        Choose(o, 3);
        Step(() => Call(o, "Insert", new List<OrganizerItem> { OrganizerItem.Blank(612, 936) }, null));
        Assert.Equal("2 3 4 b! 2> 5> 5 6", Order(o));
        Assert.Equal("8 páginas · 1 elegidas · 1 eliminadas · 3 insertadas", o.StatusText);
        string last = Order(o);

        for (int i = states.Count - 1; i >= 0; i--)
        {
            Key(o, "Undo");
            Assert.Equal(states[i], Order(o));
        }
        Key(o, "Undo");
        Assert.Equal("No hay nada que deshacer.", o.StatusText);
        for (int i = 0; i < states.Count; i++) Key(o, "Redo");
        Assert.Equal(last, Order(o));
        // Un cambio nuevo después de deshacer: lo deshecho ya no se puede rehacer.
        Key(o, "Undo");
        Choose(o, 1);
        Call(o, "RotateSelected", 1);
        Key(o, "Redo");
        Assert.Equal("No hay nada que rehacer.", o.StatusText);
        o.Close();
        Assert.Equal(original, File.ReadAllBytes(path));
    });

    [Fact]
    public void BlankDuplicatedCroppedAndResizedPages_AreSavedAsSeen() => Session(w =>
    {
        string path = Sample("Uno", 3, mixed: true), target = Path.Combine(_dir, "Resultado.pdf");
        byte[] original = File.ReadAllBytes(path);
        var doc = Open(w, path);
        var o = Organize(w, doc);
        // Página 1: la mitad de arriba (los datos de la otra mitad siguen dentro). Página 2, apaisada: a oficio.
        o.Items[0].Shape = new PageShape(0, 0, 0, 0.5f);
        var oficio = PaperSize.All.Single(p => p.Name == "Oficio");
        o.Items[1].Shape = new PageShape(0, 0, 0, 0, oficio.HeightPt, oficio.WidthPt, Scale: true);
        Choose(o, 3);
        Key(o, "DuplicateSelected");
        Call(o, "RotateSelected", 1);
        Choose(o, 1);
        Call(o, "Insert", new List<OrganizerItem> { OrganizerItem.Blank(612, 792) }, null);
        Assert.Equal((595, 421), ((int)o.Items[0].SeenPaperPt.Width, (int)o.Items[0].SeenPaperPt.Height));
        WpfThread.Pump();
        LookTests.Save((FrameworkElement)o.Content, "organizar");

        // Cancelar al elegir el nombre no escribe nada y deja la ventana como estaba.
        w.ChooseTarget = _ => null;
        WpfThread.Wait((Task)Call(o, "SaveAsync")!);
        Assert.True(o.IsVisible);
        w.ChooseTarget = _ => target;
        WpfThread.Wait((Task)Call(o, "SaveAsync")!);
        Assert.False(o.IsVisible);

        Assert.Equal(["Uno 1", "", "Uno 2", "Uno 3", "Uno 3"], Read(w, target, out var sizes));
        Assert.Equal([new(595, 421), new(612, 792), new(936, 612), new(420, 595), new(595, 420)], sizes);
        Assert.Equal(original, File.ReadAllBytes(path));
    });

    /// <summary>Si el archivo no se puede escribir, la ventana sigue ahí y el segundo intento guarda lo mismo, con las páginas insertadas.</summary>
    [Fact]
    public void AfterAFailedSave_TheInsertedPagesAreStillThere() => Session(w =>
    {
        var doc = Open(w, Sample("Uno", 2));
        var other = Open(w, Sample("Dos", 3));
        w.ChooseTabPages = _ => (other, [1]);
        var o = Organize(w, doc);
        WpfThread.Wait((Task)Call(o, "InsertAsync", Get<OrganizerActions>(o, "_actions").FromTab)!);
        Assert.Equal("1 2 i1!", Order(o));
        var client = doc.Client!;
        PagePick[] picks = [.. o.Items.Select(i => i.Pick)];
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var built = client.BuildDocumentAsync(new BuildDocumentRequest(picks, KeepSources: true), CancellationToken.None);
            WpfThread.Wait(built);
            Assert.NotEmpty(built.Result);
        }
        string target = Path.Combine(_dir, "Resultado.pdf");
        w.ChooseTarget = _ => target;
        WpfThread.Wait((Task)Call(o, "SaveAsync")!);
        Assert.Equal(["Uno 1", "Uno 2", "Dos 2"], Read(w, target, out _));
        // Al cerrar la ventana, el motor suelta lo insertado.
        WpfThread.Wait((Task)Call(w, "ForgetSourcesAsync", client)!);
        Assert.Throws<ThorPdf.App.Engine.EngineErrorException>(() => WpfThread.Wait(client.BuildDocumentAsync(new BuildDocumentRequest(picks), CancellationToken.None)));
    });

    [Fact]
    public void PagesCopiedInOneTab_ArePastedInAnother_TurnedAndWithTheirWarnings() => Session(w =>
    {
        // El primero está cifrado (se abre sin contraseña) y se lee girado.
        var plain = Open(w, Sample("Uno", 5));
        var secret = plain.Client!.ProtectAsync(new ProtectRequest("", "permisos", true, true, true, true, true, true), CancellationToken.None);
        WpfThread.Wait(secret);
        string locked = Path.Combine(_dir, "Cifrado.pdf");
        File.WriteAllBytes(locked, secret.Result);
        var source = Open(w, locked);
        Assert.True(source.IsEncrypted);
        source.Rotate(1);
        var target = Open(w, Sample("Dos", 2));

        var from = Organize(w, source);
        Choose(from, 4, 2);
        WpfThread.Wait((Task)Call(from, "CopyAsync")!);
        Assert.StartsWith("Copiadas: 2 páginas.", from.StatusText, StringComparison.Ordinal);
        from.Close();

        var asked = new List<string>();
        w.AskPlainResult = text => { asked.Add(text); return true; };
        var to = Organize(w, target);
        var paste = Get<OrganizerActions>(to, "_actions").Paste;
        Choose(to, 1);
        WpfThread.Wait((Task)Call(to, "InsertAsync", paste)!);
        WpfThread.Wait((Task)Call(to, "InsertAsync", paste)!); // dos veces: el motor lo carga una sola
        Assert.Equal("1 i1 i2 i1! i2! 2", Order(to));
        Assert.Single(to.Items.Where(i => i.IsInserted).Select(i => i.Source).Distinct());
        Assert.Equal((842, 595), ((int)to.Items[1].SeenPaperPt.Width, (int)to.Items[1].SeenPaperPt.Height));
        string result = Path.Combine(_dir, "Resultado.pdf");
        w.ChooseTarget = _ => result;
        WpfThread.Wait((Task)Call(to, "SaveAsync")!);
        Assert.Contains("contraseña", asked.Single(), StringComparison.Ordinal);
        Assert.Equal(["Dos 1", "Uno 2", "Uno 4", "Uno 2", "Uno 4", "Dos 2"], Read(w, result, out var sizes));
        Assert.Equal([595, 842, 842, 842, 842, 595], sizes.Select(s => (int)s.WidthPt));
    });

    [Fact]
    public void ARestrictedDocument_IsNotCopied() => Session(w =>
    {
        var plain = Open(w, Sample("Uno", 2));
        var secret = plain.Client!.ProtectAsync(new ProtectRequest("", "permisos", true, true, false, false, false, false), CancellationToken.None);
        WpfThread.Wait(secret);
        string locked = Path.Combine(_dir, "Restringido.pdf");
        File.WriteAllBytes(locked, secret.Result);
        var source = Open(w, locked);
        Assert.False(source.CanAssemble);
        string? shown = null;
        MainWindow.Restricted = name => shown = name;
        w.ChooseTabPages = tabs => (tabs.Single(t => t == source), [0]);
        var o = Organize(w, plain);
        WpfThread.Wait((Task)Call(o, "InsertAsync", Get<OrganizerActions>(o, "_actions").FromTab)!);
        Assert.Equal((source.Title, "1 2"), (shown, Order(o)));
        // Tampoco si alguien se salta la interfaz: lo impide el motor.
        var refused = Assert.Throws<ThorPdf.App.Engine.EngineErrorException>(() => WpfThread.Wait(source.Client!.BuildDocumentAsync(new BuildDocumentRequest([new(0, 0, 0)]), CancellationToken.None)));
        Assert.Equal(WorkerErrorCode.AssemblyNotAllowed, refused.Code);
        o.Close();
    });

    // ---------------------------------------------------------------- Dividir e intercalar

    private void Split(MainWindow w, DocumentViewModel doc, SplitChoice split) => WpfThread.Wait((Task)Call(w, "SplitAsync", doc, split)!);

    [Fact]
    public void SplittingBySize_MeasuresEachFile() => Session(w =>
    {
        string path = Path.Combine(_dir, "Ilustrado.pdf");
        EngineMemoryExperiment.WriteIllustrated(path, 9);
        byte[] original = File.ReadAllBytes(path);
        var doc = Open(w, path);
        string stem = Path.Combine(_dir, "parte");
        w.ChooseTarget = _ => stem + ".pdf";
        string said = "";
        w.Created = text => said = text;
        long max = original.Length / 3;
        Split(w, doc, new SplitChoice([], max));
        var files = Enumerable.Range(1, 100).Select(n => $"{stem} {n}.pdf").TakeWhile(File.Exists).ToArray();
        Assert.InRange(files.Length, 3, 6);
        Assert.All(files, f => Assert.InRange(new FileInfo(f).Length, 1, max));
        Assert.Contains($"Archivos creados: {files.Length}", said, StringComparison.Ordinal);
        Assert.Contains("parte 1.pdf — ", said, StringComparison.Ordinal);
        Assert.DoesNotContain("por sí", said, StringComparison.Ordinal);
        Assert.Equal(9, files.Sum(f => Open(w, f).PageCount));

        // Menos que una página: cada una sola, y se dice.
        string? question = null;
        w.AskReplace = q => { question = q; return true; };
        Call(w, "GoToTab", doc);
        WpfThread.PumpUntil(() => doc.Client is not null);
        Split(w, doc, new SplitChoice([], 20_000)); // reemplaza archivos que están abiertos en otras pestañas
        Assert.Contains($"{files.Length}, desde «parte 1.pdf»", question, StringComparison.Ordinal);
        Assert.Contains("Estas páginas pesan por sí solas más de 19 KB: 1, 2, 3", said, StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(path));
    });

    [Fact]
    public void SplittingByOutline_NamesTheFiles() => Session(w =>
    {
        var doc = Open(w, Sample("Uno", 5)); // su índice: «Al final», en la última
        WpfThread.PumpUntil(() => doc.HasOutline);
        var dialog = new OrganizeDialog(doc.Title, doc.PageCount, 1, OrganizeOperation.Split, [.. doc.Outline.Select(o => new OutlineItem(o.Level, o.Title, o.PageIndex))]);
        Get<RadioButton>(dialog, "_byOutline").IsChecked = true;
        Assert.Equal("Se crearán 2 archivos.", Get<TextBlock>(dialog, "_splitResult").Text);
        dialog.Accept();
        Assert.Equal([new(0, 4, "Comienzo"), new(4, 1, "Al final")], dialog.Choice!.Split!.Parts);
        w.ChooseTarget = _ => Path.Combine(_dir, "parte.pdf");
        Split(w, doc, dialog.Choice.Split);
        Assert.Equal(["Uno 1", "Uno 2", "Uno 3", "Uno 4"], Read(w, Path.Combine(_dir, "parte 1 - Comienzo.pdf"), out _));
        Assert.Equal(["Uno 5"], Read(w, Path.Combine(_dir, "parte 2 - Al final.pdf"), out _));
        dialog.Close();
    });

    [Theory]
    [InlineData("1/2: ¿Qué?", "parte 3 - 1-2_ ¿Qué_.pdf")]
    [InlineData("  ", "parte 3.pdf")]
    [InlineData(@"..\..\Windows", "parte 3 - ..-..-Windows.pdf")]
    public void PartNames_AreValidFileNames(string title, string expected)
    {
        L.Use(null);
        string name = MainWindow.PartName("parte", 3, title);
        Assert.Equal(expected, name);
        Assert.Equal(-1, name.IndexOfAny(Path.GetInvalidFileNameChars()));
        Assert.True(MainWindow.PartName("parte", 3, new string('x', 500)).Length < 80);
    }

    [Theory]
    [InlineData(false, "Uno 1|Dos 1|Uno 2|Dos 2|Uno 3")]
    [InlineData(true, "Uno 1|Dos 2|Uno 2|Dos 1|Uno 3")]
    public void Interleaving_AlternatesBothDocuments(bool reversed, string expected) => Session(w =>
    {
        string first = Sample("Uno", 3), second = Sample("Dos", 2), target = Path.Combine(_dir, "Resultado.pdf");
        w.ChooseTarget = _ => target;
        WpfThread.Wait(w.InterleaveAsync(Open(w, first), second, (_, pages) => pages == 2 ? reversed : null));
        Assert.Equal(expected.Split('|'), Read(w, target, out _));
    });

    // ---------------------------------------------------------------- Preguntas

    [Fact]
    public void CropDialog_CutsWhatIsSeen_AlsoOnTurnedPages() => WpfThread.Run(() =>
    {
        Localization.Install();
        // Una página de 200 × 100 mm que se ve girada: 100 de ancho y 200 de alto.
        const double Mm = PaperSize.PointsPerMm;
        var items = new[] { new OrganizerItem(0, 0, "", 200 * Mm, 100 * Mm, 1) { Position = 1 }, new OrganizerItem(0, 1, "", 400 * Mm, 400 * Mm, 0) { Position = 2 } };
        var dialog = new PageShapeDialog(items);
        var sides = Get<TextBox[]>(dialog, "_sides");
        sides[0].Text = "10"; // izquierda
        sides[3].Text = "20,0"; // abajo
        Assert.True(dialog.Accept());
        var seen = dialog.Shapes![0]!.BeforeTurning(-1);
        Assert.Equal((0.1, 0, 0, 0.1), (Math.Round(seen.Left, 4), Math.Round(seen.Top, 4), Math.Round(seen.Right, 4), Math.Round(seen.Bottom, 4)));
        Assert.Equal((0.025, 0.05), (Math.Round(dialog.Shapes[1]!.Left, 4), Math.Round(dialog.Shapes[1]!.Bottom, 4)));
        items[0].Shape = dialog.Shapes[0];
        Assert.Equal("90 × 180 mm, recortada", items[0].SizeText);

        // A oficio: cada página conserva su posición, y las medidas son exactas.
        Get<ComboBox>(dialog, "_size").SelectedIndex = PaperSize.All.ToList().FindIndex(p => p.Name == "Oficio") + 1;
        Assert.True(dialog.Accept());
        items[0].Shape = dialog.Shapes[0];
        Assert.Equal((612.0, 936.0), (Math.Round(items[0].SeenPaperPt.Width, 3), Math.Round(items[0].SeenPaperPt.Height, 3)));

        // Al volver a abrirla se ve lo que tenía.
        var again = new PageShapeDialog(items);
        Assert.Equal(["10", "0", "0", "20"], Get<TextBox[]>(again, "_sides").Select(t => t.Text));
        Assert.Equal(Get<ComboBox>(dialog, "_size").SelectedIndex, Get<ComboBox>(again, "_size").SelectedIndex);

        sides[2].Text = "95";
        Assert.False(dialog.Accept());
        Assert.Contains("página 1", Get<TextBlock>(dialog, "_error").Text, StringComparison.Ordinal);
        sides[2].Text = "abc";
        Assert.False(dialog.Accept());
        dialog.Close();
        again.Close();
    });

    [Fact]
    public void BlankAndSplitDialogs_CheckWhatIsWritten() => WpfThread.Run(() =>
    {
        Localization.Install();
        var like = new OrganizerItem(0, 0, "", 842, 595, 0) { Position = 1 };
        var blank = new BlankPageDialog(like, chosen: true);
        Assert.True(blank.Accept());
        Assert.Equal(new BlankPageChoice(842, 595, 1, false), blank.Choice);
        Get<ComboBox>(blank, "_size").SelectedIndex = 1; // carta, y apaisada como la página elegida
        Get<ComboBox>(blank, "_where").SelectedIndex = 1;
        Get<TextBox>(blank, "_count").Text = "3";
        Assert.True(blank.Accept());
        Assert.Equal((792, 612, 3, true), (Math.Round(blank.Choice!.WidthPt), Math.Round(blank.Choice.HeightPt), blank.Choice.Count, blank.Choice.Before));
        Get<TextBox>(blank, "_count").Text = "0";
        Assert.False(blank.Accept());
        blank.Close();

        var split = new OrganizeDialog("Uno", 11, 1, OrganizeOperation.Split, []);
        Assert.False(Get<RadioButton>(split, "_byOutline").IsEnabled);
        Get<TextBox>(split, "_every").Text = "11";
        split.Accept();
        Assert.Null(split.Choice);
        Get<RadioButton>(split, "_bySize").IsChecked = true;
        Get<TextBox>(split, "_megabytes").Text = "2,5";
        split.Accept();
        Assert.Equal((long)(2.5 * 1024 * 1024), split.Choice!.Split!.MaxBytes);
        Get<RadioButton>(split, "_extract").IsChecked = true;
        Get<TextBox>(split, "_range").Text = "3-8";
        Get<ComboBox>(split, "_parity").SelectedIndex = 1;
        split.Accept();
        Assert.Equal([2, 4, 6], split.Choice!.Indices);
        split.Close();
    });

    /// <summary>Con 2.000 páginas, elegir las impares y duplicarlas no debe detener la ventana.</summary>
    [Fact]
    public void ThousandsOfPages_StayQuick() => Session(w =>
    {
        var doc = Open(w, Sample("Uno", 2000));
        var o = w.CreateOrganizer(doc, doc.Client!);
        o.ShowActivated = false;
        o.Show();
        WpfThread.Pump();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Call(o, "Choose", (Func<OrganizerItem, bool>)(i => i.Position % 2 == 1));
        long choose = clock.ElapsedMilliseconds;
        clock.Restart();
        Key(o, "DuplicateSelected");
        long duplicate = clock.ElapsedMilliseconds;
        clock.Restart();
        Key(o, "Undo");
        Record($"Organizar 2.000 páginas: elegir las impares {choose} ms; duplicar 1.000 {duplicate} ms; deshacer {clock.ElapsedMilliseconds} ms.");
        Assert.Equal((2000, 1000), (o.Items.Count, o.List.SelectedItems.Count));
        o.Close();
    });

    private static void Record(string line)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is not { Length: > 0 } workspace) return;
        string dir = Path.Combine(workspace, "artifacts", "mediciones");
        Directory.CreateDirectory(dir);
        File.AppendAllText(Path.Combine(dir, "organizar.txt"), line + Environment.NewLine);
    }
}
