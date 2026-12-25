using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using ThorPdf.App.Engine;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

public enum BatchOperation
{
    Rotate,
    Extract,
    Delete,
    Split,
    Merge,
    Copy,
    Compress,
}

/// <summary>
/// Procesa varios PDF con la misma operación. Cada archivo se abre en su propio motor aislado, que se
/// cierra al terminar; un archivo dañado o protegido no detiene el lote y queda en el informe.
/// Los originales nunca se modifican: los resultados van a la carpeta elegida, con nombre nuevo y sin
/// reemplazar archivos existentes.
/// </summary>
public sealed class BatchWindow : Window
{
    private static (BatchOperation Op, string Label, string Suffix)[] Operations =>
    [
        (BatchOperation.Rotate, L.T("Girar todas las páginas"), L.T(" - girado")),
        (BatchOperation.Extract, L.T("Extraer páginas"), L.T(" - extracto")),
        (BatchOperation.Delete, L.T("Eliminar páginas"), L.T(" - sin páginas")),
        (BatchOperation.Split, L.T("Dividir cada N páginas"), L.T(" - parte")),
        (BatchOperation.Merge, L.T("Combinar todos en un solo PDF (en el orden de la lista)"), L.T(" - combinado")),
        (BatchOperation.Copy, L.T("Guardar una copia limpia (reconstruida por el motor)"), L.T(" - copia")),
        (BatchOperation.Compress, L.T("Comprimir (equilibrada: imágenes hasta 150 ppp)"), L.T(" - comprimido")),
    ];

    private readonly ObservableCollection<string> _files = [];
    private readonly ObservableCollection<string> _report = [];
    private readonly ListBox _fileList;
    private readonly ComboBox _operation = new() { MinWidth = 380 };
    private readonly ComboBox _turns = new() { MinWidth = 180 };
    private readonly TextBox _range = new() { MinWidth = 180, Text = "1" };
    private readonly TextBox _every = PageDialogParts.Number("1", 5, 6);
    private readonly TextBox _output = new() { MinWidth = 380, IsReadOnly = true };
    private readonly StackPanel _turnsRow, _rangeRow, _everyRow;
    private readonly WorkIndicator _work = new(inline: false) { Margin = new Thickness(0, 10, 0, 0) };
    private WorkReport? _show;
    private int _finished;
    private readonly Button _run = new() { Content = L.T("Procesar"), MinWidth = 110, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
    private readonly Button _close = new() { Content = L.T("Cerrar"), MinWidth = 90 };
    private CancellationTokenSource? _cts;

    public BatchWindow(IEnumerable<string> initialFiles)
    {
        Title = L.T("Procesar varios archivos");
        Width = 760;
        Height = 720;
        MinWidth = 620;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        foreach (var f in initialFiles) _files.Add(f);

        _fileList = new ListBox { ItemsSource = _files, Height = 170, SelectionMode = SelectionMode.Extended };
        System.Windows.Automation.AutomationProperties.SetName(_fileList, L.T("Archivos del lote"));

        var add = Small(L.T("Agregar PDF…"), AddFiles);
        var remove = Small(L.T("Quitar"), (_, _) => { foreach (var f in _fileList.SelectedItems.Cast<string>().ToList()) _files.Remove(f); });
        var up = Small(L.T("Subir"), (_, _) => MoveSelected(-1));
        var down = Small(L.T("Bajar"), (_, _) => MoveSelected(1));
        var clear = Small(L.T("Vaciar"), (_, _) => _files.Clear());
        var fileButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { add, remove, up, down, clear } };

        foreach (var (_, label, _) in Operations) _operation.Items.Add(label);
        _operation.SelectedIndex = 0;
        _operation.SelectionChanged += (_, _) => UpdateRows();
        _turns.Items.Add(L.T("90° a la derecha"));
        _turns.Items.Add(L.T("90° a la izquierda"));
        _turns.Items.Add("180°");
        _turns.SelectedIndex = 0;

        _turnsRow = Row(L.T("Giro:"), _turns, null);
        _rangeRow = Row(L.T("Páginas:"), _range, L.T("Se aplica a cada archivo. Ejemplos: 1-3, 5, 8-  ·  «todas»"));
        _everyRow = Row(L.T("Páginas por archivo:"), _every, null);

        var choose = Small(L.T("Elegir…"), ChooseOutput);
        var outputRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { _output, choose } };
        if (_files.Count > 0) _output.Text = Path.GetDirectoryName(_files[0]) ?? "";

        var reportList = new ListBox { ItemsSource = _report, MinHeight = 120 };
        System.Windows.Automation.AutomationProperties.SetName(reportList, L.T("Informe del lote"));
        foreach (var (control, name) in new (Control, string)[]
        {
            (_operation, L.T("Operación")), (_turns, L.T("Giro")), (_range, L.T("Páginas")), (_every, L.T("Páginas por archivo")), (_output, L.T("Carpeta de destino")),
        })
        {
            System.Windows.Automation.AutomationProperties.SetName(control, name);
        }

        _run.Click += async (_, _) => await RunAsync();
        _close.Click += (_, _) =>
        {
            if (_cts is not null) _cts.Cancel();
            else Close();
        };

        var root = new DockPanel { Margin = new Thickness(16) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { _run, _close } };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var top = new StackPanel
        {
            Children =
            {
                Heading(L.T("1. Archivos")),
                _fileList,
                fileButtons,
                Heading(L.T("2. Operación")),
                _operation,
                _turnsRow, _rangeRow, _everyRow,
                Heading(L.T("3. Carpeta de destino")),
                outputRow,
                new TextBlock
                {
                    Text = L.T("Los originales no se modifican. Los resultados se guardan con un nombre nuevo y nunca reemplazan archivos existentes. " +
                           "Los PDF con contraseña o protegidos por su autor se omiten y quedan en el informe."),
                    TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 8, 0, 0),
                },
                _work,
                Heading(L.T("Informe")),
            },
        };
        DockPanel.SetDock(top, Dock.Top);
        var middle = new DockPanel { Children = { top, reportList } };
        // En una pantalla pequeña se desplaza todo menos los botones; si cabe, el informe ocupa lo que sobra y se desplaza solo.
        var scroller = new ScrollViewer { Content = middle, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        void Fit(object sender, SizeChangedEventArgs e) => middle.Height = Math.Max(scroller.ActualHeight, top.ActualHeight + reportList.MinHeight);
        scroller.SizeChanged += Fit;
        top.SizeChanged += Fit;
        root.Children.Add(scroller);
        Content = root;
        UpdateRows();

        // Cerrar durante el proceso primero lo detiene (entre archivos), para no dejar trabajos a medias.
        Closing += (_, e) =>
        {
            if (_cts is null) return;
            _cts.Cancel();
            e.Cancel = true;
            Report(L.T("Deteniendo… la ventana se podrá cerrar al terminar el archivo en curso."));
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape) Close();
        };
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) };

    private static Button Small(string text, RoutedEventHandler click)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(10, 3, 10, 3) };
        b.Click += click;
        return b;
    }

    private static StackPanel Row(string label, FrameworkElement input, string? hint)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { new TextBlock { Text = label, MinWidth = 150, VerticalAlignment = VerticalAlignment.Center }, input },
        });
        if (hint is not null) panel.Children.Add(new TextBlock { Text = hint, Opacity = 0.7, Margin = new Thickness(150, 2, 0, 0) });
        return panel;
    }

    private BatchOperation SelectedOperation => Operations[Math.Max(0, _operation.SelectedIndex)].Op;

    private void UpdateRows()
    {
        if (_turnsRow is null) return;
        var op = SelectedOperation;
        _turnsRow.Visibility = op == BatchOperation.Rotate ? Visibility.Visible : Visibility.Collapsed;
        _rangeRow.Visibility = op is BatchOperation.Extract or BatchOperation.Delete ? Visibility.Visible : Visibility.Collapsed;
        _everyRow.Visibility = op == BatchOperation.Split ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddFiles(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = L.T("Documentos PDF (*.pdf)|*.pdf"), Multiselect = true, Title = L.T("Agregar PDF al lote") };
        if (dialog.ShowDialog(this) != true) return;
        foreach (var f in dialog.FileNames)
        {
            if (!_files.Contains(f, StringComparer.OrdinalIgnoreCase)) _files.Add(f);
        }
        if (_output.Text.Length == 0 && _files.Count > 0) _output.Text = Path.GetDirectoryName(_files[0]) ?? "";
    }

    private void ChooseOutput(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = L.T("Carpeta donde se guardarán los resultados") };
        if (_output.Text.Length > 0) dialog.InitialDirectory = _output.Text;
        if (dialog.ShowDialog(this) == true) _output.Text = dialog.FolderName;
    }

    private void MoveSelected(int delta)
    {
        var selected = _fileList.SelectedItems.Cast<string>().ToList();
        if (selected.Count != 1) return;
        int i = _files.IndexOf(selected[0]);
        int j = i + delta;
        if (j < 0 || j >= _files.Count) return;
        _files.Move(i, j);
        _fileList.SelectedItem = selected[0];
    }

    // ---------------------------------------------------------------- Ejecución

    private async Task RunAsync()
    {
        if (_cts is not null) return;
        var op = SelectedOperation;
        string suffix = Operations.First(o => o.Op == op).Suffix;
        if (_files.Count == 0 || (op == BatchOperation.Merge && _files.Count < 2))
        {
            Report(op == BatchOperation.Merge ? L.T("Agregue al menos dos archivos para combinar.") : L.T("Agregue al menos un archivo."));
            return;
        }
        string outDir = _output.Text;
        if (outDir.Length == 0 || !Directory.Exists(outDir))
        {
            Report(L.T("Elija una carpeta de destino que exista."));
            return;
        }
        int every = 0;
        if (op == BatchOperation.Split && (!int.TryParse(_every.Text.Trim(), out every) || every < 1))
        {
            Report(L.T("Escriba cuántas páginas debe tener cada parte (1 o más)."));
            return;
        }
        int turns = _turns.SelectedIndex switch { 1 => 3, 2 => 2, _ => 1 };
        string range = _range.Text;

        _cts = new CancellationTokenSource();
        _run.IsEnabled = false;
        _close.Content = L.T("Detener");
        _report.Clear();
        _acceptedLosses.Clear();
        var files = _files.ToList();
        _finished = 0;
        int ok = 0, failed = 0;
        try
        {
            await _work.RunAsync(L.T("Procesar varios archivos"), L.T("Preparando…"), async (show, _) =>
            {
                _show = show;
                await AllAsync(_cts.Token);
                return true;
            }, canCancel: false);
            Report(L.F($"Terminado: {ok} correctos, {failed} con problemas. Resultados en {outDir}"));
        }
        finally
        {
            _show = null;
            _cts.Dispose();
            _cts = null;
            _run.IsEnabled = true;
            _close.Content = L.T("Cerrar");
        }

        async Task AllAsync(CancellationToken ct)
        {
            if (op == BatchOperation.Merge)
            {
                if (await MergeAsync(files, outDir, suffix, ct)) ok++;
                else failed++;
            }
            else
            {
                foreach (string file in files)
                {
                    if (ct.IsCancellationRequested)
                    {
                        Report(L.T("Detenido por el usuario."));
                        break;
                    }
                    Advance(file, files.Count, 0);
                    string? error = await ProcessOneAsync(file, op, turns, range, every, outDir, suffix, ct);
                    if (error is null) ok++;
                    else
                    {
                        failed++;
                        Report($"✗ {Path.GetFileName(file)}: {error}");
                    }
                    Advance(file, files.Count, 1);
                }
            }
        }
    }

    /// <summary>Se cuentan archivos terminados; los que faltan pueden ser mucho más grandes, así que no se promete cuánto queda.</summary>
    private void Advance(string file, int total, int finished)
    {
        _finished += finished;
        _show?.Say(L.F($"{Path.GetFileName(file)} ({Math.Min(_finished + 1, total)} de {total})"), _finished, total, last: false);
    }

    /// <summary>Pregunta si seguir aunque el resultado pierda algo; recibe qué (las pruebas la reemplazan).</summary>
    internal Func<string, bool>? AskLosses { get; set; }

    // Se pregunta una vez por cada combinación de pérdidas, no por cada archivo.
    private readonly Dictionary<string, bool> _acceptedLosses = [];

    private bool AcceptLosses(string text)
    {
        if (_acceptedLosses.TryGetValue(text, out bool known)) return known;
        return _acceptedLosses[text] = AskLosses?.Invoke(text) ?? MessageBox.Show(this,
            text + (SelectedOperation == BatchOperation.Merge ? "" : "\n\n" + L.T("La respuesta vale para los demás archivos de esta lista a los que les pase lo mismo.")),
            L.T("Procesar varios archivos"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private void Report(string line)
    {
        _report.Add(line);
    }

    private static async Task<(byte[]? Data, string? Error)> ReadPdfAsync(string file)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists) return (null, L.T("ya no existe."));
            if (info.Length == 0) return (null, L.T("está vacío."));
            if (info.Length > Limits.MaxDocumentBytes) return (null, L.T("supera el tamaño máximo admitido."));
            byte[] data = await File.ReadAllBytesAsync(file);
            return MainWindow.LooksLikePdf(data) ? (data, null) : (null, L.T("no tiene la firma de un PDF."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, L.T("no se pudo leer: ") + ex.Message);
        }
    }

    private static string Describe(EngineErrorException ex) => ex.Code switch
    {
        WorkerErrorCode.PasswordRequired => L.T("tiene contraseña: ábralo en THOR PDF para trabajar con él."),
        WorkerErrorCode.AssemblyNotAllowed => L.T("su autor no permite modificarlo ni reorganizar sus páginas."),
        WorkerErrorCode.FileCorrupt => L.T("está dañado o no es un PDF válido."),
        _ => ex.Message,
    };

    /// <summary>Procesa un archivo. Devuelve null si salió bien, o el motivo del fallo.</summary>
    private async Task<string?> ProcessOneAsync(string file, BatchOperation op, int turns, string range, int every,
        string outDir, string suffix, CancellationToken ct)
    {
        var (data, readError) = await ReadPdfAsync(file);
        if (data is null) return readError;

        try
        {
            await using var client = await RenderClient.StartAsync(probeDirectory: null, ct);
            DocumentInfo info;
            try
            {
                info = await client.OpenAsync(data, null, CancellationToken.None);
            }
            finally
            {
                Array.Clear(data);
            }
            if (!info.CanAssemble) return L.T("su autor no permite modificarlo ni reorganizar sus páginas.");
            int count = info.PageCount;
            string stem = Path.GetFileNameWithoutExtension(file);

            if (op == BatchOperation.Rotate)
            {
                // Girar todas las páginas no necesita un documento nuevo: conserva contraseña, formulario y todo lo demás.
                if (info.IsSigned && !AcceptLosses(MainWindow.PlainResultText(false, true, false, several: false))) return L.T("se omitió: perdería su firma digital.");
                string turned = UniquePath(outDir, MainWindow.SafeFileName(stem + suffix));
                await MainWindow.WriteAtomicAsync(turned, await client.SaveWithChangesAsync(new SaveDocumentRequest(AllowSignatureLoss: true, turns), CancellationToken.None), client);
                Report($"✓ {Path.GetFileName(file)} → {Path.GetFileName(turned)}");
                return null;
            }
            PagePick[] All(int t) => [.. Enumerable.Range(0, count).Select(i => new PagePick(0, i, t))];
            var used = All(0);
            if (op is BatchOperation.Extract or BatchOperation.Delete && PageRanges.TryParse(range, count, out int[] chosen, out _))
            {
                used = [.. used.Where(p => chosen.Contains(p.PageIndex) == (op == BatchOperation.Extract))];
            }
            var inside = used.Length == 0 ? null : await client.InspectLossesAsync(used, CancellationToken.None);
            string losses = MainWindow.PlainResultText(info.IsEncrypted, info.IsSigned, info.Form != FormKind.None, several: false, inside, counted: false);
            if (losses.Length > 0 && !AcceptLosses(losses)) return L.T("se omitió: prefirió no perder lo que indicaba el aviso.");

            switch (op)
            {
                case BatchOperation.Compress:
                {
                    long before = new FileInfo(file).Length;
                    var result = await client.CompressAsync(CompressLevels.Balanced, ct);
                    if (result.Pdf.Length >= before * 0.97)
                    {
                        Report(L.F($"– {Path.GetFileName(file)}: no se puede reducir de forma útil; no se guardó copia."));
                        return null;
                    }
                    string target = UniquePath(outDir, MainWindow.SafeFileName(stem + suffix));
                    await MainWindow.WriteAtomicAsync(target, result.Pdf, client);
                    Report($"✓ {Path.GetFileName(file)} → {Path.GetFileName(target)} ({before / 1024:N0} KB → {result.Pdf.Length / 1024:N0} KB)");
                    return null;
                }
                case BatchOperation.Split:
                {
                    if (every >= count) return L.F($"tiene {count} páginas; no hay nada que dividir cada {every}.");
                    int parts = (count + every - 1) / every;
                    for (int n = 0; n < parts; n++)
                    {
                        ct.ThrowIfCancellationRequested();
                        int from = n * every, to = Math.Min(count, from + every);
                        var picks = Enumerable.Range(from, to - from).Select(i => new PagePick(0, i, 0)).ToArray();
                        await SaveAsync(client, picks, outDir, $"{stem}{suffix} {n + 1}");
                    }
                    Report(L.F($"✓ {Path.GetFileName(file)} → {parts} partes"));
                    return null;
                }
                case BatchOperation.Extract:
                case BatchOperation.Delete:
                {
                    if (!PageRanges.TryParse(range, count, out int[] indices, out string error)) return error;
                    PagePick[] picks;
                    if (op == BatchOperation.Extract)
                    {
                        picks = [.. indices.Select(i => new PagePick(0, i, 0))];
                    }
                    else
                    {
                        var removed = indices.ToHashSet();
                        if (removed.Count >= count) return L.T("se eliminarían todas sus páginas.");
                        picks = [.. Enumerable.Range(0, count).Where(i => !removed.Contains(i)).Select(i => new PagePick(0, i, 0))];
                    }
                    string target = await SaveAsync(client, picks, outDir, stem + suffix);
                    Report(L.F($"✓ {Path.GetFileName(file)} → {Path.GetFileName(target)} ({picks.Length} páginas)"));
                    return null;
                }
                default:
                {
                    string target = await SaveAsync(client, All(op == BatchOperation.Rotate ? turns : 0), outDir, stem + suffix);
                    Report($"✓ {Path.GetFileName(file)} → {Path.GetFileName(target)}");
                    return null;
                }
            }
        }
        catch (EngineErrorException ex)
        {
            return Describe(ex);
        }
        catch (OperationCanceledException)
        {
            return L.T("detenido.");
        }
        catch (Exception ex) when (ex is EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return SaveProblem.Describe(ex) ?? ex.Message;
        }
    }

    private async Task<bool> MergeAsync(List<string> files, string outDir, string suffix, CancellationToken ct)
    {
        try
        {
            var (first, firstError) = await ReadPdfAsync(files[0]);
            if (first is null)
            {
                Report(L.F($"✗ {Path.GetFileName(files[0])}: {firstError} No se puede combinar sin el primer archivo."));
                return false;
            }
            await using var client = await RenderClient.StartAsync(probeDirectory: null, ct);
            DocumentInfo info;
            try
            {
                info = await client.OpenAsync(first, null, CancellationToken.None);
            }
            catch (EngineErrorException ex)
            {
                Report(L.F($"✗ {Path.GetFileName(files[0])}: {Describe(ex)} No se puede combinar sin el primer archivo."));
                return false;
            }
            finally
            {
                Array.Clear(first);
            }
            if (!info.CanAssemble)
            {
                Report(L.F($"✗ {Path.GetFileName(files[0])}: su autor no permite reorganizarlo. No se puede combinar sin el primer archivo."));
                return false;
            }

            bool encrypted = info.IsEncrypted, signed = info.IsSigned, form = info.Form != FormKind.None;
            var picks = Enumerable.Range(0, info.PageCount).Select(i => new PagePick(0, i, 0)).ToList();
            Report(L.F($"✓ {Path.GetFileName(files[0])} ({info.PageCount} páginas)"));
            Advance(files[0], files.Count, 1);
            foreach (string file in files.Skip(1))
            {
                Advance(file, files.Count, 0);
                if (ct.IsCancellationRequested)
                {
                    Report(L.T("Detenido por el usuario: no se generó el archivo combinado."));
                    return false;
                }
                var (data, error) = await ReadPdfAsync(file);
                if (data is null)
                {
                    Report(L.F($"✗ {Path.GetFileName(file)}: {error} Se omite."));
                }
                else
                {
                    try
                    {
                        var source = await client.LoadSourceAsync(data, null, CancellationToken.None);
                        (encrypted, signed, form) = (encrypted | source.IsEncrypted, signed | source.IsSigned, form | source.HasForm);
                        picks.AddRange(Enumerable.Range(0, source.PageCount).Select(i => new PagePick(source.SourceId, i, 0)));
                        Report(L.F($"✓ {Path.GetFileName(file)} ({source.PageCount} páginas)"));
                    }
                    catch (EngineErrorException ex)
                    {
                        Report(L.F($"✗ {Path.GetFileName(file)}: {Describe(ex)} Se omite."));
                    }
                    finally
                    {
                        Array.Clear(data);
                    }
                }
                Advance(file, files.Count, 1);
            }

            string losses = MainWindow.PlainResultText(encrypted, signed, form, several: true, await client.InspectLossesAsync([.. picks], CancellationToken.None));
            if (losses.Length > 0 && !AcceptLosses(losses))
            {
                Report(L.T("No se combinó: prefirió no perder lo que indicaba el aviso."));
                return false;
            }
            string target = await SaveAsync(client, [.. picks], outDir, Path.GetFileNameWithoutExtension(files[0]) + suffix);
            Report(L.F($"→ {Path.GetFileName(target)} ({picks.Count} páginas)"));
            return true;
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
        {
            Report(L.T("✗ No se pudo combinar: ") + ex.Message);
            return false;
        }
    }

    /// <summary>Genera el PDF y lo guarda con un nombre que no existe todavía. Devuelve la ruta final.</summary>
    private static async Task<string> SaveAsync(RenderClient client, PagePick[] picks, string outDir, string baseName)
    {
        byte[] pdf = await client.BuildDocumentAsync(new BuildDocumentRequest(picks), CancellationToken.None);
        string target = UniquePath(outDir, MainWindow.SafeFileName(baseName));
        await MainWindow.WriteAtomicAsync(target, pdf, client);
        return target;
    }

    private static string UniquePath(string dir, string stem)
    {
        string path = Path.Combine(dir, stem + ".pdf");
        for (int n = 2; File.Exists(path); n++) path = Path.Combine(dir, $"{stem} {n}.pdf");
        return path;
    }
}
