using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Conversion;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Translation;

namespace ThorPdf.App;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<DocumentViewModel> _documents = [];

    public MainWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) => ReleaseArrow();
        Tabs.ItemsSource = _documents;
        DocTabStrip.ItemsSource = _documents; // pestañas en la barra de título, misma selección que Tabs
        DocTabStrip.AddHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(DocTabStrip_MouseLeftButtonDown), handledEventsToo: true);
        SourceInitialized += (_, _) =>
        {
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(TitleBarHook);
            ResponsiveWindows.KeepOnScreen(this);
        };
        _documents.CollectionChanged += (_, _) =>
        {
            UpdateTabNames();
            UpdateHomeVisibility();
            UpdateToolbar();
        };
        InitTools();
        InitRecent();
        InitPageBar();
        InitWork();
        StartMemoryCare();
        WatchTheme();
        // Tiempo de inicio: desde que arrancó el proceso hasta que la ventana ya está dibujada.
        ContentRendered += (_, _) =>
        {
            if (PerformanceWindow.StartupMilliseconds >= 0) return;
            using var self = Process.GetCurrentProcess();
            PerformanceWindow.StartupMilliseconds = (long)(DateTime.Now - self.StartTime).TotalMilliseconds;
        };
        if (Environment.GetEnvironmentVariable("THORPDF_UNSAFE_NO_APPCONTAINER") == "1")
        {
            IsolationText.Text = L.T("⚠ MODO DE DESARROLLO SIN AISLAMIENTO");
            IsolationText.Foreground = Brushes.Red;
        }
    }

    // Tabs puede ser null mientras InitializeComponent conecta comandos y eventos.
    private DocumentViewModel? Current => Tabs?.SelectedItem as DocumentViewModel;

    private double DpiScale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    // ---------------------------------------------------------------- Apertura

    public Task OpenFileAsync(string path) => OpenFileAsync(path, tab: null);

    /// <param name="tab">El lugar que tenía entre las pestañas; si no se da, va al final.</param>
    private async Task OpenFileAsync(string path, int? tab)
    {
        try
        {
            await OpenFileCoreAsync(path, tab);
        }
        catch (Exception ex)
        {
            ErrorDialog.Show(this, L.T("No se pudo abrir el documento."), ex);
        }
    }

    /// <summary>Prueba de memoria: abre el archivo aunque ya esté abierto y sin anotarlo en los recientes.</summary>
    private bool _memoryTestOpen;

    /// <summary>Se completa cuando le toca agregar su pestaña al siguiente archivo que se esté abriendo.</summary>
    private Task _lastOpening = Task.CompletedTask;

    private async Task OpenFileCoreAsync(string path, int? tab = null)
    {
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            ShowError(L.F($"La ruta no es válida: {path}"));
            return;
        }

        var existing = _memoryTestOpen ? null : _documents.FirstOrDefault(d => string.Equals(d.FilePath, fullPath, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            GoToTab(existing);
            return;
        }

        var openTimer = Stopwatch.StartNew();
        byte[] data = [];
        long fileSize, diskMs;
        // El archivo queda abierto (solo lectura) mientras esté la pestaña: el motor lo lee del disco por partes, así
        // un PDF grande no ocupa su tamaño en memoria. Otros programas pueden leerlo, pero no modificarlo mientras
        // tanto; sí se puede reemplazar o renombrar (THOR guarda así sobre el mismo archivo).
        FileStream? file = null;
        FileStamp stamp;
        try
        {
            // Fuera del hilo de la ventana: con un antivirus que revisa el archivo, un disco dormido o una unidad de red, solo abrirlo puede tardar
            // segundos, y la ventana quedaba congelada.
            var reading = Task.Run(() =>
            {
                var disk = Stopwatch.StartNew();
                var (error, opened) = OpenPdfFile(fullPath);
                return (error, opened, opened is null ? default : FileStamp.Of(opened.SafeFileHandle), disk.ElapsedMilliseconds);
            });
            // Al abrir varios a la vez, las pestañas quedan en el orden en que se pidieron y no en el que respondió el disco.
            var before = _lastOpening;
            var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _lastOpening = turn.Task;
            await Task.WhenAny(reading); // si falló, se ve abajo
            await before;
            turn.SetResult();
            (var problem, file, stamp, diskMs) = await reading;
            if (file is null) { ShowError(problem!()); return; }
            fileSize = file.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            file?.Dispose();
            ShowError(L.F($"No se pudo leer el archivo: {ex.Message}"));
            return;
        }

        long readMs = openTimer.ElapsedMilliseconds;
        var doc = new DocumentViewModel(fullPath, fileSize) { DpiScale = DpiScale, Nearness = Nearness };
        doc.Remember(fullPath, stamp);
        if (!_memoryTestOpen) doc.Place = RecentFiles.PlaceOf(fullPath, stamp);
        _documents.Insert(Math.Clamp(tab ?? _documents.Count, 0, _documents.Count), doc);
        GoToTab(doc);
        StatusText.Text = L.F($"Abriendo {doc.Title}…");

        RenderClient? client = null;
        try
        {
            long beforeEngine = openTimer.ElapsedMilliseconds;
            Stopwatch starting = new(), parsing = new(), typing = new();
            client = await ClockAsync(starting, () => RenderClient.StartAsync(probeDirectory: null, CancellationToken.None));
            long engineMs = openTimer.ElapsedMilliseconds - beforeEngine;
            long beforeParse = openTimer.ElapsedMilliseconds;
            IsolationText.Text = client.IsAppContainer ? L.T("Motor aislado · sin red") : L.T("⚠ Motor SIN aislamiento");
            if (!client.IsAppContainer) IsolationText.Foreground = ThemeBrushes.Danger;

            string? password = null;
            DocumentInfo? opened = null;
            for (int attempt = 0; attempt < 5 && opened is null; attempt++)
            {
                try
                {
                    if (file is not null)
                    {
                        try
                        {
                            var (engine, handle, typed) = (client, file.SafeFileHandle, password);
                            opened = await ClockAsync(parsing, () => engine.OpenFileAsync(handle, fileSize, typed, CancellationToken.None));
                        }
                        catch (Win32Exception)
                        {
                            // Si no se pudo entregar el archivo al motor, se usa el camino de siempre: leerlo y enviarlo.
                            data = await File.ReadAllBytesAsync(fullPath);
                            file.Dispose();
                            file = null;
                        }
                    }
                    if (file is null)
                    {
                        var (engine, content, typed) = (client, data, password);
                        opened = await ClockAsync(parsing, () => engine.OpenAsync(content, typed, CancellationToken.None));
                    }
                }
                catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.PasswordRequired)
                {
                    typing.Start();
                    password = PasswordDialog.Ask(this, doc.Title, wrongPassword: password is not null);
                    typing.Stop();
                    if (password is null) break;
                }
            }

            if (opened is null)
            {
                await client.DisposeAsync();
                await CloseDocumentAsync(doc);
                StatusText.Text = L.T("Apertura cancelada.");
                return;
            }

            long parseMs = Math.Max(0, openTimer.ElapsedMilliseconds - beforeParse - typing.ElapsedMilliseconds);
            string openSummary = L.F($"{doc.Title}: {opened.PageCount} páginas") +
                                 opened.Form switch
                                 {
                                     FormKind.AcroForm => L.T(" · tiene formulario: rellénelo en la pestaña «Formulario»"),
                                     FormKind.Xfa => L.T(" · formulario dinámico (XFA): no se puede rellenar"),
                                     _ => "",
                                 };
            // Los tiempos, en Herramientas → Medir rendimiento.
            doc.OpenDetail = (readMs, engineMs, parseMs);
            doc.OpenDiskMilliseconds = diskMs;
            doc.EngineReply = (starting.ElapsedMilliseconds, parsing.ElapsedMilliseconds);
            doc.PasswordMilliseconds = typing.ElapsedMilliseconds;
            if (parsing.ElapsedMilliseconds >= SlowParseMilliseconds) doc.ParseCpuMilliseconds = EngineCpu(client.ProcessId);
            doc.OpenMilliseconds = openTimer.ElapsedMilliseconds - typing.ElapsedMilliseconds;
            doc.FirstPageRendered += (ms, w, h) =>
            {
                doc.FirstPageMilliseconds = ms;
                doc.FirstPagePixels = (w, h);
            };
            doc.Load(client, opened);
            ShowCommentsPanel(); // si el panel Comentarios ya estaba a la vista
            if (file is not null)
            {
                doc.KeepSource(file); // para dormir y despertar su motor, y para que nadie lo cambie si el motor se detiene
                file = null;
            }
            if (!_memoryTestOpen) RecentFiles.Add(fullPath);
            _ = doc.LoadOutlineAsync();
            _ = doc.LoadAttachmentsAsync();
            client = null; // ahora pertenece al documento
            StatusText.Text = openSummary;
            await Dispatcher.InvokeAsync(() => ShowLastPlace(doc), DispatcherPriority.Loaded);
            UpdateToolbar();
        }
        catch (EngineErrorException ex)
        {
            doc.Error = ex.Message;
            doc.Status = L.T("No se pudo abrir el documento.");
            StatusText.Text = ex.Message;
        }
        catch (Exception ex) when (ex is EngineFaultedException or Win32Exception or FileNotFoundException or UnauthorizedAccessException)
        {
            doc.Error = L.T("No se pudo iniciar el motor aislado: ") + L.M(ex.Message);
            doc.Status = L.T("Error del motor.");
            StatusText.Text = doc.Error;
        }
        finally
        {
            if (client is not null) await client.DisposeAsync();
            // La ventana no conserva el archivo abierto ni una copia del contenido: el motor tiene su propio
            // identificador (de solo lectura) y se cierra con él.
            file?.Dispose();
            // Solo si hubo que leer entero un PDF muy grande (lo normal es que el motor lo lea del disco por partes, y
            // entonces no hay nada que recoger): esa memoria vuelve a Windows.
            bool largeRead = data.LongLength > LargeBufferBytes;
            Array.Clear(data);
            data = [];
            if (largeRead) ScheduleCollect(returnToWindows: true);
        }
    }

    /// <summary>Desde aquí, «Medir rendimiento» dice también cuánto calculó el motor durante el análisis.</summary>
    private const long SlowParseMilliseconds = 1000;

    /// <summary>
    /// Mide un trabajo del motor hasta que responde, y no hasta que la ventana se entera: si está ocupada con otras pestañas, eso es
    /// espera de la ventana y no demora del motor.
    /// </summary>
    private static async Task<T> ClockAsync<T>(Stopwatch clock, Func<Task<T>> work)
    {
        clock.Start();
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            clock.Stop();
        }
    }

    private static long EngineCpu(int processId)
    {
        try
        {
            using var engine = Process.GetProcessById(processId);
            return (long)engine.TotalProcessorTime.TotalMilliseconds;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return -1;
        }
    }

    /// <summary>Abre el archivo para leerlo y mira que sea un PDF que se pueda abrir. Si no, por qué.</summary>
    private static (Func<string>? Problem, FileStream? File) OpenPdfFile(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) return (() => L.F($"No se encontró el archivo:\n{path}"), null);
        if (info.Length == 0) return (() => L.T("El archivo está vacío."), null);
        if (info.Length > Limits.MaxDocumentBytes) return (() => L.F($"El archivo supera el tamaño máximo admitido ({Limits.MaxDocumentBytes / (1024 * 1024)} MB)."), null);
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.None);
        try
        {
            byte[] header = new byte[(int)Math.Min(1024, file.Length)];
            int read = RandomAccess.Read(file.SafeFileHandle, header, 0);
            if (LooksLikePdf(header[..read])) return (null, file);
        }
        catch
        {
            file.Dispose();
            throw;
        }
        file.Dispose();
        return (() => L.T("El archivo no tiene la firma de un documento PDF (%PDF-) y no se abrirá."), null);
    }

    internal static bool LooksLikePdf(byte[] data)
    {
        // La especificación permite basura antes de la cabecera; se busca en el primer KiB.
        ReadOnlySpan<byte> header = "%PDF-"u8;
        int limit = Math.Min(data.Length, 1024);
        return data.AsSpan(0, limit).IndexOf(header) >= 0;
    }

    private void Open_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = L.T("Documentos PDF (*.pdf)|*.pdf"),
            Multiselect = true,
            Title = L.T("Abrir PDF"),
        };
        if (dialog.ShowDialog(this) == true)
        {
            foreach (string file in dialog.FileNames) _ = OpenFileAsync(file);
        }
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private static readonly HashSet<string> ImageExtensions = [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic"];

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (string f in files.Where(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)))
            {
                _ = OpenFileAsync(f);
            }
            // Documentos de Office arrastrados: se ofrece convertirlos a PDF (uno por vez).
            if (files.FirstOrDefault(f => OfficeConverter.AppFor(f) is not null && !f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) is { } office)
            {
                Dispatcher.BeginInvoke(async () => await OfficeToPdfAsync(office));
            }
            // Imágenes arrastradas: se ofrece crear un PDF con ellas.
            string[] images = [.. files.Where(f => ImageExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))];
            if (images.Length > 0)
            {
                Dispatcher.BeginInvoke(() => new ImagesToPdfWindow(images.Select(i => i), path => _ = OpenFileAsync(path)) { Owner = this }.ShowDialog());
            }
        }
    }

    // ---------------------------------------------------------------- Pestañas

    /// <returns>Falso si el usuario prefirió no cerrar.</returns>
    internal async Task<bool> CloseDocumentAsync(DocumentViewModel doc)
    {
        // Lo escrito se conserva hasta que de verdad se cierre: todavía se puede cancelar en la pregunta de guardar.
        if (_textDoc == doc && !await FinishParagraphAsync(discard: false)) return false;
        if (_noteDoc == doc && !await FinishNoteAsync()) return false;
        if (!await SendPanelReplyAsync(doc)) return false;
        if (_reviewDoc == doc) ExitFormReview();
        if (_imageDoc == doc) EndImageEdit();
        if (doc.HasUnsavedChanges)
        {
            if (!ParagraphPending) Tabs.SelectedItem = doc; // que se vea de cuál se pregunta (salvo si se está escribiendo en otro)
            var answer = AskBeforeClosing?.Invoke(doc) ??
                MessageBox.Show(this, L.F($"«{doc.Title}» tiene cambios sin guardar.\n\n¿Desea guardarlos antes de cerrar?"),
                    L.T("Cambios sin guardar"), MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Yes);
            if (answer == MessageBoxResult.Cancel) return false;
            if (answer == MessageBoxResult.Yes && !await SaveAnnotatedAsync(doc)) return false;
        }
        if (_textDoc == doc) EndTextEdit(askToApply: false);
        RememberPlaces(doc);
        RememberClosed(doc);
        await RemoveDocumentAsync(doc);
        // Sin documentos abiertos no se dibujan páginas: la reserva de búferes vuelve a Windows.
        if (_documents.Count == 0) ThorPdf.Core.Ipc.PayloadPool.Clear();
        ScheduleCollect(returnToWindows: _documents.Count == 0);
        return true;
    }

    /// <summary>Quita la pestaña y cierra su motor y su archivo, sin preguntar.</summary>
    private async Task RemoveDocumentAsync(DocumentViewModel doc)
    {
        _documents.Remove(doc);
        foreach (var element in _elementPage.Where(kv => kv.Value.Owner == doc).Select(kv => kv.Key).ToList()) _elementPage.Remove(element);
        foreach (var element in _thumbPage.Where(kv => kv.Value.Owner == doc).Select(kv => kv.Key).ToList()) _thumbPage.Remove(element);
        foreach (var page in _pageElements.Keys.Where(p => p.Owner == doc).ToList()) _pageElements.Remove(page);
        await doc.DisposeAsync();
    }

    private void CloseTab_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Current is { } doc) _ = CloseDocumentAsync(doc);
    }

    private void TabCloseButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is DocumentViewModel doc) _ = CloseDocumentAsync(doc);
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Tabs is not null && e.OriginalSource == Tabs)
        {
            if (_returningToParagraph) return;
            if (ParagraphPending && _textDoc is { } editing && Current != editing && _documents.Contains(editing))
            {
                ReturnToParagraph(editing);
                return;
            }
            StopGlide();
            if (_lastCurrent is { } left && left != Current) LeavePlace(left);
            if (Current is { IsLoaded: true } arrived && arrived != _lastCurrent) Dispatcher.InvokeAsync(() => ShowLastPlace(arrived), DispatcherPriority.DataBind);
            // Cambiar de documento cierra la revisión de campos (no se crea nada).
            if (NoteOpen && Current != _noteDoc) _ = FinishNoteAsync();
            HideNoteTip();
            if (_reviewDoc is not null && Current != _reviewDoc) ExitFormReview();
            if (_textDoc is not null && Current != _textDoc) EndTextEdit(askToApply: false);
            if (_imageDoc is not null && Current != _imageDoc) EndImageEdit();
            UpdateHomeVisibility();
            UpdateToolbar();
            UpdateContextStatus();
            FocusViewerAfterSwitch();
            if (Current is not null) ShowPageBar();
            // Las pestañas que no se miran guardan pocas páginas dibujadas (cuando ya se descargaron de pantalla).
            if (_lastCurrent is { } previous && previous != Current)
            {
                previous.InactiveSince = DateTime.UtcNow;
                previous.OnScreen = false;
            }
            if (Current is { } shown) shown.OnScreen = true;
            _lastCurrent = Current;
            RenderCache.ActiveOwner = Current;
            ShowCommentsPanel();
            PlacePageBar();
            if (Current is { IsHibernated: true } sleeping) _ = WakeAsync(sleeping);
            Dispatcher.InvokeAsync(() => RenderCache.TrimInactive(8L << 20), DispatcherPriority.Background);
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_exitConfirmed)
        {
            if (_working)
            {
                e.Cancel = true;
                MessageBox.Show(this, L.T("Hay un trabajo en curso. Espere a que termine o cancélelo abajo a la izquierda; después podrá cerrar THOR PDF."), "THOR PDF", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (_exiting || _askingParagraph)
            {
                e.Cancel = true; // ya hay una pregunta en pantalla
                return;
            }
            if (ParagraphPending || NotePending || _documents.Any(d => d.HasPendingReply))
            {
                // Aplicar el párrafo o la nota lleva un momento: la ventana espera y se cierra después.
                e.Cancel = true;
                _ = ExitAfterParagraphAsync();
                return;
            }
            if (!ConfirmExit())
            {
                e.Cancel = true;
                return;
            }
        }
        RememberPlaces(_documents);
        // Los Job Objects terminan los motores aunque esto no llegue a completarse.
        foreach (var d in _documents.ToList()) _ = d.DisposeAsync().AsTask();
    }

    private void Window_DpiChanged(object sender, DpiChangedEventArgs e)
    {
        foreach (var d in _documents)
        {
            d.DpiScale = e.NewDpi.DpiScaleX;
            foreach (var p in d.Pages) p.RenderedZoom = 0; // forzar nueva imagen nítida
            foreach (var p in d.Pages.Where(p => p.IsRealized)) d.RequestRender(p);
        }
    }

    private void HasDocument_CanExecute(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = Current is { IsLoaded: true };

    // ---------------------------------------------------------------- Páginas visibles

    /// <summary>Borde visible de cada página realizada: sirve para saber su posición en cualquier modo de vista.</summary>
    private readonly Dictionary<PageViewModel, FrameworkElement> _pageElements = [];

    /// <summary>
    /// Qué página muestra cada elemento en pantalla. Al salir de pantalla (virtualización), WPF le quita el DataContext
    /// ANTES de avisar Unloaded, así que la página se busca aquí y no en el DataContext: antes, por eso, ninguna página
    /// soltaba nunca su imagen (cientos de MB por pestaña).
    /// </summary>
    private readonly Dictionary<FrameworkElement, PageViewModel> _elementPage = [];
    private readonly Dictionary<FrameworkElement, PageViewModel> _thumbPage = [];

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PageViewModel { Owner: { } doc } page } element)
        {
            if (_elementPage.TryGetValue(element, out var previous) && previous != page) ReleasePage(element, previous);
            _elementPage[element] = page;
            _pageElements[page] = element;
            page.IsRealized = true;
            doc.RequestRender(page);
            doc.RequestLinks(page);
            doc.ShowHighlights(page);
            if (_textDoc == doc && page.TextBlocks.Count == 0) _ = LoadTextBlocksAsync(doc, page);
            if (_imageDoc == doc && page.ImageOverlays.Count == 0) _ = LoadImagesAsync(doc, page);
        }
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && _elementPage.Remove(element, out var page)) ReleasePage(element, page);
    }

    private void ReleasePage(FrameworkElement element, PageViewModel page)
    {
        if (_pageElements.TryGetValue(page, out var known) && known == element) _pageElements.Remove(page);
        if (_pageElements.ContainsKey(page)) return; // otro elemento la sigue mostrando
        page.IsRealized = false;
        if (page.Highlights.Count > 0) page.Highlights.Clear(); // se vuelven a dibujar al volver
        // La imagen pasa a una caché limitada; si se vuelve a la página no hay que dibujarla otra vez.
        if (page.Owner is { } doc) doc.ReleaseImage(page);
        else page.Image = null;
    }

    private void Pages_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (Current is not { IsLoaded: true } doc || GetScroller() is not { } scroller) return;
        HideNoteTip();
        PlaceNoteCard();
        // Cambió el área visible (ventana, panel lateral): en «Una página» y «Dos páginas» se vuelve a encajar.
        // Se mira el tamaño del visor (no el área útil), para no oscilar cuando aparecen o desaparecen las barras.
        var size = new Size(Math.Round(scroller.ActualWidth), Math.Round(scroller.ActualHeight));
        if (size != _lastViewerSize)
        {
            _lastViewerSize = size;
            if (doc.AutoFitView && doc.Mode != ViewMode.Continuous) ScheduleRefit(doc);
        }
        if (doc.Mode == ViewMode.SinglePage)
        {
            KeepPlace(doc);
            UpdatePageBox();
            return;
        }

        if (GetPagesHost() is { } host && PageInView(doc, host, scroller) is { } reading) doc.CurrentPage = reading;
        KeepPlace(doc);
        // El número de página queda al día en el acto; lo que lo muestra, una vez y después de dibujar. Escribirlo aquí, a mitad de la distribución de
        // la ventana, obligaba a repetirla: al arrastrar la barra, las pausas largas casi se duplicaban (docs/pruebas/resultados-1.3.9.md).
        if (_pageBoxQueued) return;
        _pageBoxQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            _pageBoxQueued = false;
            UpdatePageBox();
        }, DispatcherPriority.Background);
    }

    private bool _pageBoxQueued;

    private void Pages_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        _move++; // se mueve la persona: el salto anterior ya no corrige nada
        if (Keyboard.Modifiers == ModifierKeys.Control && Current is { IsLoaded: true } doc)
        {
            doc.SetZoom(doc.NextZoomStep(e.Delta > 0));
            doc.AutoFitView = false; // zoom elegido a mano: ya no se reencaja solo
            UpdateToolbar();
            e.Handled = true;
            return;
        }

        // Página individual: la rueda al llegar al borde pasa a la página siguiente o anterior.
        if (Current is { IsLoaded: true, Mode: ViewMode.SinglePage } single && GetScroller() is { } scroller)
        {
            if (e.Delta < 0 && scroller.VerticalOffset >= scroller.ScrollableHeight - 1 && single.CurrentPage < single.PageCount)
            {
                GoToPage(single.CurrentPage + 1);
                e.Handled = true;
            }
            else if (e.Delta > 0 && scroller.VerticalOffset <= 1 && single.CurrentPage > 1)
            {
                GoToPage(single.CurrentPage - 1);
                e.Handled = true;
            }
        }
        if (!e.Handled && Current is { IsLoaded: true } && (_glideScroller ?? GetScroller()) is { } glided && GlideByWheel(glided, e)) e.Handled = true;
    }

    private bool _syncingMode;

    private void ViewModeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        e.Handled = true;
        if (_syncingMode || ViewModeBox is null || Current is not { IsLoaded: true } doc) return;
        int page = doc.CurrentPage;
        doc.SetMode((ViewMode)Math.Clamp(ViewModeBox.SelectedIndex, 0, 3));
        StatusText.Text = doc.Mode switch
        {
            ViewMode.SinglePage => L.T("Vista de una página: cambie de página con la rueda del ratón al llegar al borde, con ◀ ▶ o con las flechas ← →."),
            ViewMode.TwoPage => L.T("Vista de dos páginas."),
            ViewMode.Book => L.T("Vista de libro: la portada sola y después las páginas de a dos, como un libro abierto (2-3, 4-5…)."),
            _ => L.T("Vista continua."),
        };
        // Al cambiar de vista se encaja: «Continua» al ancho; «Una página» y «Dos páginas» con la página o el par
        // completo a la vista (ancho y alto), y se mantiene encajado al cambiar el tamaño de la ventana.
        Dispatcher.InvokeAsync(() =>
        {
            doc.CurrentPage = page;
            if (doc.Mode == ViewMode.Continuous) FitWidth(doc);
            else FitWhole(doc);
        }, DispatcherPriority.Loaded);
    }

    private DispatcherTimer? _refitTimer;
    private Size _lastViewerSize;

    private void ScheduleRefit(DocumentViewModel doc)
    {
        _refitTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _refitTimer.Stop();
        _refitTimer.Tick -= RefitTick;
        _refitTimer.Tick += RefitTick;
        _refitTimer.Start();
    }

    private void RefitTick(object? sender, EventArgs e)
    {
        _refitTimer?.Stop();
        if (Current is { IsLoaded: true, AutoFitView: true } doc && doc.Mode != ViewMode.Continuous) FitWhole(doc);
    }

    /// <summary>
    /// Encaja la vista para que se vea completa cualquier página (o par de páginas en «Dos páginas»): el zoom es el
    /// mayor que deja caber la fila más ancha y la más alta del documento.
    /// </summary>
    private void FitWhole(DocumentViewModel doc)
    {
        if (WholeZoom(doc) is not { } zoom) return;
        int current = doc.CurrentPage;
        doc.SetZoom(zoom);
        doc.AutoFitView = true;
        UpdateToolbar();
        GoToPage(current);
    }

    private double? WholeZoom(DocumentViewModel doc)
    {
        if (!doc.IsLoaded || doc.PageCount == 0 || GetScroller() is not { } scroller || scroller.ViewportWidth <= 0) return null;
        IEnumerable<IReadOnlyList<PageViewModel>> rows = doc.IsSpread
            ? doc.Rows.Select(r => (IReadOnlyList<PageViewModel>)r.Pages)
            : doc.Pages.Select(p => (IReadOnlyList<PageViewModel>)[p]);
        var list = rows.ToList();
        double width1 = list.Max(r => r.Sum(p => p.DisplayWidth)) / doc.Zoom;
        double height1 = list.Max(r => r.Max(p => p.DisplayHeight)) / doc.Zoom;
        int perRow = list.Max(r => r.Count);
        // Se descuenta el ancho de una barra de desplazamiento para que, encajado, no aparezcan barras.
        double bar = SystemParameters.VerticalScrollBarWidth;
        double byWidth = (scroller.ActualWidth - bar - 16 - PageRow.PageMargin * perRow) / width1;
        double byHeight = (scroller.ActualHeight - bar - 24) / height1;
        return Math.Max(0.05, Math.Min(byWidth, byHeight));
    }

    // ---------------------------------------------------------------- Navegación

    /// <param name="top">Posición vertical relativa dentro de la página (0 = borde superior). Si es mayor que 0, se deja a un tercio de la vista.</param>
    internal void GoToPage(int pageNumber, double top = 0)
    {
        if (Current is not { IsLoaded: true } doc || GetPagesHost() is not { } host || GetScroller() is not { } scroller) return;
        StopGlide();
        int move = ++_move;
        int index = Math.Clamp(pageNumber, 1, doc.PageCount) - 1;
        doc.CurrentPage = index + 1;
        double inside = top * doc.Pages[index].DisplayHeight - (top > 0 ? scroller.ViewportHeight / 3 : 0);

        if (doc.Mode == ViewMode.SinglePage)
        {
            doc.ShowSinglePage(index);
            scroller.ScrollToVerticalOffset(Math.Max(0, inside));
            Dispatcher.InvokeAsync(UpdatePageBox, DispatcherPriority.Loaded);
            return;
        }

        // Posición estimada a partir de los tamaños conocidos de las filas (márgenes de 6 + 6 DIP y 8 arriba).
        int row = doc.RowIndexOf(index);
        doc.Place = PlaceAt(doc, scroller, row, (inside - 8) / doc.Rows[row].Height); // si se cambia de pestaña antes de terminar, se vuelve aquí
        _settling = (doc, move);
        double offset = 8 + 6;
        for (int i = 0; i < row && i < doc.Rows.Count; i++) offset += doc.Rows[i].Height + PageViewModel.Gap;
        scroller.ScrollToVerticalOffset(Math.Max(0, offset + inside - 8));

        // Tras el diseño, alinear con precisión con la posición real de la página.
        Dispatcher.InvokeAsync(() =>
        {
            if (move != _move || doc != Current) return; // entre medio se pidió otro lugar
            // Con páginas de varios tamaños, o después de cambiar el zoom, WPF calcula mal lo que no ha armado y se queda corto.
            double Inside(double height) => PageInset(doc, host, scroller, row, index) + inside - 8;
            ScrollToRow(doc, host, scroller, row, Inside);
            UpdatePageBox();
            Settle(doc, move, row, Inside);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>En «Dos páginas», la más baja del par no empieza donde empieza la fila.</summary>
    private double PageInset(DocumentViewModel doc, ItemsControl host, ScrollViewer scroller, int row, int index) =>
        doc.Rows[row].Pages.Count > 1 && RowArea(host, scroller, row) is { } area && _pageElements.TryGetValue(doc.Pages[index], out var element) &&
        TopWithin(element, scroller) is { } top ? top - area.Top : 0;

    /// <summary>Orden para dibujar una página que está en pantalla o cerca: menos es antes. Null si su elemento no está a la vista del visor.</summary>
    internal int? Nearness(PageViewModel page)
    {
        const int Outside = 1_000_000; // más que cualquier posición dentro del visor
        if (!CheckAccess() || !_pageElements.TryGetValue(page, out var element) || GetScroller() is not { } scroller || TopWithin(element, scroller) is not { } top) return null;
        double height = scroller.ViewportHeight, bottom = top + element.ActualHeight;
        if (top >= height) return Outside + (int)Math.Min(top - height, Outside);
        if (bottom <= 0) return Outside + (int)Math.Min(-bottom, Outside) + 1;
        return bottom > height / 3 ? (int)Math.Max(top, 0) : (int)height; // de la que ya se fue casi entera solo queda un borde: al final de las visibles
    }

    private static double? TopWithin(FrameworkElement element, ScrollViewer scroller)
    {
        try
        {
            return element.IsVisible && scroller.IsAncestorOf(element)
                ? element.TransformToAncestor(scroller).Transform(new Point(0, 0)).Y
                : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private void NextPage_Executed(object sender, ExecutedRoutedEventArgs e) => GoToPage(StepTarget(1));
    private void PreviousPage_Executed(object sender, ExecutedRoutedEventArgs e) => GoToPage(StepTarget(-1));

    /// <summary>Página destino al avanzar o retroceder: en «Dos páginas» se avanza de par en par.</summary>
    private int StepTarget(int direction)
    {
        if (Current is not { } d) return 1;
        if (!d.IsSpread) return d.CurrentPage + direction;
        int row = d.RowIndexOf(d.CurrentPage - 1) + direction;
        // Primera página de la fila: en «Dos», 1, 3, 5…; en «Libro», la portada y después 2, 4, 6…
        int first = d.Mode == ViewMode.Book ? (row <= 0 ? 1 : row * 2) : row * 2 + 1;
        return Math.Clamp(first, 1, d.PageCount);
    }

    // ---------------------------------------------------------------- Menú

    private void Exit_Click(object sender, RoutedEventArgs e) => Close();
    private void ViewContinuous_Click(object sender, RoutedEventArgs e) => ViewModeBox.SelectedIndex = (int)ViewMode.Continuous;
    private void ViewSingle_Click(object sender, RoutedEventArgs e) => ViewModeBox.SelectedIndex = (int)ViewMode.SinglePage;
    private void ViewTwo_Click(object sender, RoutedEventArgs e) => ViewModeBox.SelectedIndex = (int)ViewMode.TwoPage;
    private void FirstPage_Executed(object sender, ExecutedRoutedEventArgs e) => JumpTo(1);
    private void LastPage_Executed(object sender, ExecutedRoutedEventArgs e) => JumpTo(Current?.PageCount ?? 1);

    // ---------------------------------------------------------------- Zoom

    private void ZoomIn_Executed(object sender, ExecutedRoutedEventArgs e) => SetZoom(d => d.NextZoomStep(true));
    private void ZoomOut_Executed(object sender, ExecutedRoutedEventArgs e) => SetZoom(d => d.NextZoomStep(false));
    private void ActualSize_Executed(object sender, ExecutedRoutedEventArgs e) => SetZoom(_ => 1.0);
    private void FitWidth_Executed(object sender, ExecutedRoutedEventArgs e) { if (Current is { } d) FitWidth(d); }

    private void FitPage_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true } doc || GetScroller() is not { } scroller || doc.PageCount == 0) return;
        // Fila de la página actual (una o dos páginas), con tamaños a zoom 1 y la rotación actual.
        var rowPages = doc.IsSpread
            ? doc.Rows[Math.Clamp(doc.RowIndexOf(doc.CurrentPage - 1), 0, doc.Rows.Count - 1)].Pages
            : [doc.Pages[doc.CurrentPage - 1]];
        double width1 = rowPages.Sum(p => p.DisplayWidth) / doc.Zoom;
        double height1 = rowPages.Max(p => p.DisplayHeight) / doc.Zoom;
        double byWidth = (scroller.ViewportWidth - 16 - PageRow.PageMargin * rowPages.Count) / width1;
        double byHeight = (scroller.ViewportHeight - 32) / height1;
        int current = doc.CurrentPage;
        SetZoom(_ => Math.Min(byWidth, byHeight));
        GoToPage(current);
    }

    private void FitWidth(DocumentViewModel doc)
    {
        if (doc != Current || WidthZoom(doc) is not { } zoom) return;
        int current = doc.CurrentPage;
        SetZoom(_ => zoom);
        doc.FitsWidth = true;
        GoToPage(current);
    }

    private double? WidthZoom(DocumentViewModel doc)
    {
        if (!doc.IsLoaded || doc.PageCount == 0 || GetScroller() is not { } scroller || scroller.ViewportWidth <= 0) return null;
        // Fila más ancha a zoom 1: en doble página, la suma de las dos páginas más sus márgenes.
        int perRow = doc.IsSpread ? 2 : 1;
        double widest = doc.IsSpread
            ? doc.Rows.Max(r => r.Pages.Sum(p => p.DisplayWidth)) / doc.Zoom
            : doc.Pages.Max(p => p.DisplayWidth) / doc.Zoom;
        return (scroller.ViewportWidth - 16 - PageRow.PageMargin * perRow) / widest;
    }

    private void SetZoom(Func<DocumentViewModel, double> zoom)
    {
        if (Current is not { IsLoaded: true } doc) return;
        doc.SetZoom(zoom(doc));
        doc.AutoFitView = false; // zoom manual o «ajustar al ancho»: no se reencaja solo
        UpdateToolbar();
    }

    // ---------------------------------------------------------------- Texto, pantalla completa, seguridad

    private async void CopyPageText_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true, Client: { } client } doc) return;
        // Con texto seleccionado, el botón copia la selección; sin selección, la página completa.
        if (doc.SelectedText.Length > 0 || doc.IsSelecting)
        {
            Copy_Executed(sender, e);
            return;
        }
        try
        {
            string text = await client.ExtractTextAsync(doc.CurrentPage - 1, CancellationToken.None);
            if (string.IsNullOrWhiteSpace(text))
            {
                StatusText.Text = L.F($"La página {doc.CurrentPage} no tiene texto seleccionable (puede ser una imagen escaneada; use Herramientas → Reconocer texto).");
                return;
            }
            Clipboard.SetText(text);
            StatusText.Text = L.F($"Texto de la página {doc.CurrentPage} copiado ({text.Length} caracteres).");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException)
        {
            StatusText.Text = ex.Message;
        }
    }

    private void Security_Executed(object sender, ExecutedRoutedEventArgs e) => new SecurityWindow { Owner = this }.ShowDialog();

    private void Performance_Click(object sender, RoutedEventArgs e) =>
        new PerformanceWindow([.. _documents], RunMemoryTestAsync) { Owner = this }.ShowDialog();

    // ---------------------------------------------------------------- Selección de texto

    private Border? _dragBorder;
    private Point _dragStart;

    private void Page_MouseDown(object sender, MouseButtonEventArgs e)
    {
        HideNoteTip();
        if (NoteOpen) _ = FinishNoteAsync(); // clic fuera de la tarjeta: lo escrito se aplica
        if (_tool != AnnotTool.None && sender is Border { DataContext: PageViewModel { Owner: { } toolDoc } toolPage } toolBorder &&
            toolBorder.ActualWidth > 0 && toolBorder.ActualHeight > 0)
        {
            e.Handled = true;
            ToolMouseDown(toolDoc, toolPage, toolBorder, e.GetPosition(toolBorder));
            return;
        }
        if (e.OriginalSource is FrameworkElement { DataContext: LinkOverlay }) return; // clic en un enlace
        if (IsInFieldEditor(e.OriginalSource)) return;
        if (CommitTextEditOnPageClick(e.OriginalSource) || StartAddTextOnPageClick(sender, e) || PlacePendingImageOnPageClick(sender, e))
        {
            e.Handled = true;
            return;
        }
        // En Editar texto o Imágenes, si la página quedó sin marcas, un clic las vuelve a buscar.
        if (sender is Border { DataContext: PageViewModel { Owner: { } markDoc } markPage })
        {
            if (_textDoc == markDoc && markPage.TextBlocks.Count == 0) _ = LoadTextBlocksAsync(markDoc, markPage);
            if (_imageDoc == markDoc && markPage.ImageOverlays.Count == 0) _ = LoadImagesAsync(markDoc, markPage);
        }
        CloseFieldEditor(commit: true);
        if (sender is Border { DataContext: PageViewModel { Owner: { } moveDoc } movePage } moveBorder &&
            (NoteAt(moveDoc, movePage, moveBorder, e.GetPosition(moveBorder)) ?? MovableAt(moveDoc, movePage, moveBorder, e.GetPosition(moveBorder), out _)) is { } movable)
        {
            e.Handled = true;
            if (e.ClickCount == 2 && movable.Subtype == 3) // doble clic en un cuadro de texto: editar su texto
            {
                _ = EditFreeTextAsync(moveDoc, movePage, movable);
                return;
            }
            _ = MovableAt(moveDoc, movePage, moveBorder, e.GetPosition(moveBorder), out bool onCorner);
            MoveStart(moveDoc, movePage, moveBorder, movable, e.GetPosition(moveBorder), onCorner && movable.Subtype != 1);
            return;
        }
        if (sender is Border { DataContext: PageViewModel { Owner: { } formDoc } formPage } formBorder &&
            FieldAt(formDoc, formPage, formBorder, e.GetPosition(formBorder)) is { } field)
        {
            e.Handled = true;
            ActivateField(formDoc, formPage, formBorder, field.Entry, field.Widget);
            return;
        }
        if (sender is not Border { DataContext: PageViewModel { Owner: { } doc } } border) return;
        doc.ClearSelection();
        doc.SelectComment(null);
        _dragBorder = border;
        _dragStart = e.GetPosition(border);
        // El teclado pasa al visor: si se quedara en otro control (p. ej. el número de página),
        // Ctrl+C copiaría ese control y no la selección.
        GetPagesHost()?.Focus();
        border.CaptureMouse();
        e.Handled = true;
    }

    private void Page_MouseMove(object sender, MouseEventArgs e)
    {
        if (_drawBorder is not null && sender == _drawBorder)
        {
            ToolMouseMove(e.GetPosition(_drawBorder));
            return;
        }
        if (_moveBorder is not null && sender == _moveBorder)
        {
            MoveDrag(e.GetPosition(_moveBorder));
            return;
        }
        if (_tool == AnnotTool.None && _dragBorder is null && sender is Border { DataContext: PageViewModel { Owner: { } hoverDoc } hoverPage } hoverBorder)
        {
            // Sobre una firma, sello, forma, dibujo o nota: el cursor indica que se puede mover (o ajustar en la esquina).
            var note = NoteAt(hoverDoc, hoverPage, hoverBorder, e.GetPosition(hoverBorder));
            HoverNote(hoverDoc, hoverBorder, note);
            bool corner = false;
            var hit = note ?? MovableAt(hoverDoc, hoverPage, hoverBorder, e.GetPosition(hoverBorder), out corner);
            var field = hit is null ? FieldAt(hoverDoc, hoverPage, hoverBorder, e.GetPosition(hoverBorder)) : null;
            hoverBorder.Cursor = note is not null ? Cursors.Hand
                : hit is not null ? (corner ? Cursors.SizeNWSE : Cursors.SizeAll)
                : field is { Entry.IsText: true } ? Cursors.IBeam
                : field is not null ? Cursors.Hand
                : Cursors.IBeam;
        }
        if (_dragBorder is null || sender != _dragBorder || !_dragBorder.IsMouseCaptured) return;
        var p = e.GetPosition(_dragBorder);
        if (Math.Abs(p.X - _dragStart.X) + Math.Abs(p.Y - _dragStart.Y) < 4) return;
        UpdateSelectionFromDrag(p);
    }

    private void Page_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_drawBorder is not null && sender == _drawBorder)
        {
            e.Handled = true;
            ToolMouseUp(e.GetPosition(_drawBorder));
            return;
        }
        if (_moveBorder is not null && sender == _moveBorder)
        {
            e.Handled = true;
            MoveEnd(e.GetPosition(_moveBorder));
            return;
        }
        if (_dragBorder is null || sender != _dragBorder) return;
        var p = e.GetPosition(_dragBorder);
        bool moved = Math.Abs(p.X - _dragStart.X) + Math.Abs(p.Y - _dragStart.Y) >= 4;
        _dragBorder.ReleaseMouseCapture();
        if (moved)
        {
            UpdateSelectionFromDrag(p);
            StatusText.Text = L.T("Texto seleccionado: Ctrl+C para copiar, Esc para quitar la selección.");
        }
        _dragBorder = null;
        e.Handled = true;
    }

    private void UpdateSelectionFromDrag(Point p)
    {
        if (_dragBorder is not { DataContext: PageViewModel { Owner: { } doc } page } b || b.ActualWidth <= 0 || b.ActualHeight <= 0) return;
        doc.UpdateSelection(page,
            _dragStart.X / b.ActualWidth, _dragStart.Y / b.ActualHeight,
            p.X / b.ActualWidth, p.Y / b.ActualHeight);
    }

    private void Copy_CanExecute(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = Current is { SelectedText.Length: > 0 };

    private async void Copy_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Current is not { SelectedText.Length: > 0 } doc) return;
        // Esperar a que termine el último cálculo de la selección (máx. 3 s) para copiar exactamente lo resaltado.
        for (int waited = 0; doc.IsSelecting && waited < 3000; waited += 25) await Task.Delay(25);
        try
        {
            Clipboard.SetText(doc.SelectedText);
            StatusText.Text = L.F($"Copiados {doc.SelectedText.Length} caracteres.");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            StatusText.Text = L.T("No se pudo acceder al portapapeles; inténtelo de nuevo.");
        }
    }

    /// <summary>
    /// Ctrl+Z mientras se editan texto o imágenes: deshace el cambio del documento aunque el foco haya quedado en otra
    /// casilla (p. ej. el número de página, que si no se quedaría con el Ctrl+Z). No dentro del cuadro donde se escribe.
    /// </summary>
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (RefuseKeyWhileWorking(e))
        {
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && CancelTabDrag())
        {
            e.Handled = true;
            return;
        }
        if (HandleImageKey(e.Key, Keyboard.Modifiers, Keyboard.FocusedElement))
        {
            e.Handled = true;
            return;
        }
        if (HandleNavigationKey(e.Key, Keyboard.Modifiers, Keyboard.FocusedElement))
        {
            e.Handled = true;
            return;
        }
        if (HandleUndoKey(e.Key, Keyboard.Modifiers, Keyboard.FocusedElement)) e.Handled = true;
    }

    /// <summary>
    /// Ctrl+Z, Ctrl+Y y Ctrl+Mayús+Z en Editar texto o Imágenes. Dentro del cuadro donde se escribe valen para lo escrito (lo hace el propio
    /// cuadro), y no para el documento.
    /// </summary>
    internal bool HandleUndoKey(Key key, ModifierKeys modifiers, IInputElement? focus)
    {
        bool undo = key == Key.Z && modifiers == ModifierKeys.Control;
        bool redo = (key == Key.Y && modifiers == ModifierKeys.Control) || (key == Key.Z && modifiers == (ModifierKeys.Control | ModifierKeys.Shift));
        if (!(undo || redo) || !(InTextEdit || InImageEdit)) return false;
        if (focus is TextBox { DataContext: TextBlockOverlay }) return false;
        if (undo && MayUndo && Current is { } doc) _ = InTurnAsync(doc, undo: true);
        else if (redo && MayRedo && Current is { } again) _ = InTurnAsync(again, undo: false);
        else StatusText.Text = undo ? L.T("No hay cambios para deshacer.") : L.T("No hay nada que rehacer.");
        return true;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _tool != AnnotTool.None)
        {
            CancelDrawing();
            SetTool(AnnotTool.None);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.T && Keyboard.Modifiers == ModifierKeys.Control)
        {
            ShowHome();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Delete && InImageEdit && _selectedImage is not null && Keyboard.FocusedElement is not TextBox)
        {
            _ = DeleteSelectedImageAsync();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && _pendingImage is not null)
        {
            CancelPendingImage();
            StatusText.Text = L.T("Agregar imagen cancelado.");
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && _addTextArmed && _editingBlock is null)
        {
            SetAddTextArmed(false);
            StatusText.Text = L.T("Agregar texto cancelado.");
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && InImageEdit && _dragImage is null)
        {
            EndImageEdit();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && InTextEdit && _editingBlock is null)
        {
            EndTextEdit();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && InFormReview && Keyboard.FocusedElement is not TextBox)
        {
            ExitFormReview();
            StatusText.Text = L.T("Identificar formularios cancelado: el documento no cambió.");
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && Current is { } doc && doc.SelectedText.Length > 0)
        {
            doc.ClearSelection();
            StatusText.Text = L.T("Selección quitada.");
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && IsFullScreen)
        {
            SetFullScreen(false);
            e.Handled = true;
        }
    }

    // ---------------------------------------------------------------- Enlaces

    private void Link_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LinkOverlay overlay }) OpenLink(overlay.Link);
        e.Handled = true;
    }

    /// <summary>
    /// Los enlaces nunca se siguen automáticamente: los internos saltan de página; los web y de correo se abren solo
    /// tras confirmar viendo la dirección completa; cualquier otro esquema o acción se bloquea.
    /// </summary>
    private void OpenLink(PageLink link)
    {
        switch (link.Kind)
        {
            case LinkKind.Internal:
                JumpTo(link.TargetPage + 1);
                break;

            case LinkKind.Uri:
                if (!Uri.TryCreate(link.Target, UriKind.Absolute, out var uri) ||
                    !(uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeMailto))
                {
                    MessageBox.Show(this,
                        L.F($"El documento contiene un enlace de un tipo que THOR PDF no abre por seguridad:\n\n{link.Target}"),
                        L.T("Enlace bloqueado"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                string warning = uri.Scheme == Uri.UriSchemeHttp ? L.T("\n\nAtención: la conexión no está cifrada (http).") : "";
                string host = uri.Scheme == Uri.UriSchemeMailto ? "" : L.F($"\nSitio: {uri.IdnHost}");
                var answer = MessageBox.Show(this,
                    L.F($"Este documento quiere abrir un enlace externo en su navegador:\n\n{uri.AbsoluteUri}{host}{warning}\n\n¿Desea abrirlo?"),
                    L.T("Abrir enlace externo"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                if (answer == MessageBoxResult.Yes)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
                    }
                    catch (Win32Exception ex)
                    {
                        StatusText.Text = L.T("No se pudo abrir el enlace: ") + ex.Message;
                    }
                }
                break;

            default:
                MessageBox.Show(this,
                    L.F($"Este enlace intenta {link.Target}. THOR PDF bloquea este tipo de acciones por seguridad."),
                    L.T("Acción bloqueada"), MessageBoxButton.OK, MessageBoxImage.Warning);
                break;
        }
    }

    // ---------------------------------------------------------------- Adjuntos

    private static readonly HashSet<string> RiskyExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".com", ".scr", ".pif", ".cpl", ".msi", ".msp", ".msix", ".appx", ".bat", ".cmd", ".ps1", ".psm1",
        ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".lnk", ".url", ".reg", ".jar", ".iso", ".img", ".vhd", ".vhdx",
        ".docm", ".xlsm", ".pptm", ".dotm", ".xlam", ".chm", ".scf", ".inf", ".sys",
    };

    private async void AttachmentSave_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: AttachmentEntry entry } || Current is not { IsLoaded: true, Client: { } client }) return;

        string safeName = SafeFileName(entry.Name);
        string ext = Path.GetExtension(safeName);
        if (RiskyExtensions.Contains(ext))
        {
            var answer = MessageBox.Show(this,
                L.F($"«{safeName}» es un tipo de archivo que puede ejecutar programas o macros ({ext}).\n\n" +
                $"THOR PDF no lo abrirá. Guárdelo solo si confía en quien le envió el documento. ¿Desea guardarlo?"),
                L.T("Adjunto potencialmente peligroso"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
        }

        var dialog = new SaveFileDialog
        {
            FileName = safeName,
            Filter = L.T("Todos los archivos (*.*)|*.*"),
            Title = L.T("Guardar adjunto"),
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            StatusText.Text = L.F($"Extrayendo «{safeName}»…");
            byte[] data = await client.GetAttachmentAsync(entry.Index, CancellationToken.None);
            await File.WriteAllBytesAsync(dialog.FileName, data);
            StatusText.Text = L.F($"Adjunto guardado en {dialog.FileName} ({data.Length:N0} bytes). No se ha abierto.");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException)
        {
            ErrorDialog.Show(this, L.T("No se pudo guardar el adjunto."), ex);
        }
    }

    /// <summary>Nombre de archivo sin rutas ni caracteres no válidos: un adjunto no decide dónde se guarda.</summary>
    internal static string SafeFileName(string name)
    {
        string n = Path.GetFileName(name.Replace('/', '\\'));
        foreach (char c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
        n = n.Trim().TrimEnd('.', ' ');
        return n.Length == 0 ? L.T("adjunto") : n;
    }

    private void Preferences_Executed(object sender, ExecutedRoutedEventArgs e) => new PreferencesWindow(ApplyLanguage, ApplyReading) { Owner = this }.ShowDialog();

    private void Shortcuts_Executed(object sender, ExecutedRoutedEventArgs e) => new ShortcutsWindow { Owner = this }.ShowDialog();
    private void About_Executed(object sender, ExecutedRoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

    // ---------------------------------------------------------------- Organizar páginas (fase 2)
    // El motor aislado genera el PDF nuevo en memoria; solo el broker escribe en disco, siempre en un
    // archivo que el usuario elige y mediante un temporal que se renombra al final (guardado atómico).

    private bool _organizing;

    private DocumentViewModel? OrganizableDocument()
    {
        if (_organizing)
        {
            StatusText.Text = L.T("Ya hay una operación en curso.");
            return null;
        }
        if (Current is not { IsLoaded: true, Client: not null } doc)
        {
            MessageBox.Show(this, L.T("Abra primero un documento PDF."), L.T("Organizar páginas"), MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
        if (!doc.CanAssemble)
        {
            ShowAssemblyRestricted(this, doc.Title);
            return null;
        }
        return doc;
    }

    // ---------------------------------------------------------------- Exportar y convertir (fase 4)

    private async void Ocr_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true, Client: not null } doc || _organizing) return;
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "ocr", "libtesseract-5.dll")))
        {
            MessageBox.Show(this, L.T("No se encontró el motor de OCR (carpeta «ocr» junto a ThorPdf.exe). Descargue de nuevo el ZIP completo."),
                L.T("Reconocer texto (OCR)"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        // El texto reconocido reemplaza las páginas abiertas, y con ellas lo que se estuviera escribiendo.
        if (!await ReadyToSaveAsync(doc) || Current != doc || doc.Client is not { } client) return;
        if (doc.IsSigned && !doc.IsEncrypted &&
            !(AskSignatureLoss?.Invoke("OCR") ?? MessageBox.Show(this, L.T("El documento tiene firma digital. Si guarda el texto reconocido, la firma dejará de ser válida en el archivo guardado.\n\n¿Continuar?"),
                L.T("Reconocer texto (OCR)"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)) return;
        var window = new OcrWindow(doc.Title, doc.PageCount, Math.Clamp(doc.CurrentPage, 1, doc.PageCount),
            async () =>
            {
                if (!doc.IsEncrypted) return await client.SaveWithChangesAsync(CancellationToken.None);
                // Documento protegido: se trabaja sobre una copia sin cifrar (con la contraseña de permisos si hace falta).
                try
                {
                    return await client.RemoveProtectionAsync(CancellationToken.None);
                }
                catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.AssemblyNotAllowed)
                {
                    bool wrong = false;
                    while (true)
                    {
                        string? password = PasswordDialog.Ask(this, doc.Title, wrong, permissions: true,
                            purpose: L.T("El autor de este PDF no permite modificarlo. Para agregarle el texto reconocido se necesita su contraseña de permisos " +
                                     "(si no la tiene, no se puede aplicar OCR a este documento):"));
                        if (string.IsNullOrEmpty(password)) return null;
                        try
                        {
                            await client.UnlockOwnerAsync(password, CancellationToken.None);
                            return await client.RemoveProtectionAsync(CancellationToken.None);
                        }
                        catch (EngineErrorException bad) when (bad.Code == WorkerErrorCode.PasswordRequired)
                        {
                            wrong = true;
                        }
                    }
                }
            },
            async pdf =>
            {
                // Documento sin contraseña y todavía abierto: el texto reconocido se agrega al mismo documento y queda
                // pendiente (•) hasta Guardar, sin crear copias. Un PDF protegido se procesó sin cifrar: va a una copia.
                if (!doc.IsEncrypted && doc.IsLoaded && _documents.Contains(doc))
                {
                    await doc.ReplaceContentAsync(pdf);
                    ReloadEditMarks(doc);
                    if (Current == doc)
                    {
                        _ = Dispatcher.InvokeAsync(() =>
                        {
                            if (doc.Mode == ViewMode.Continuous) FitWidth(doc); else FitWhole(doc);
                        }, DispatcherPriority.Loaded);
                        UpdateToolbar();
                    }
                    StatusText.Text = L.T("Texto reconocido agregado al documento. Ya puede buscarlo con Ctrl+F; Ctrl+S lo guarda.");
                    return;
                }
                if (AskTarget(doc, " - OCR", L.T("Guardar el PDF con texto reconocido como")) is not { } target) return;
                await WriteAtomicAsync(target, pdf);
                StatusText.Text = L.F($"PDF con texto reconocido guardado: {target}");
                OfferToOpen(target);
            }) { Owner = this };
        window.ShowDialog();
    }

    // ---------------------------------------------------------------- Traductor local

    // Un solo motor aislado para traducir en toda la aplicación: los modelos se cargan la primera vez y quedan en él
    // mientras se usa. Tras unos minutos sin traducir, el motor se cierra y libera la memoria de los modelos.
    private RenderClient? _translator;
    private readonly SemaphoreSlim _translatorGate = new(1, 1);
    internal static TimeSpan TranslatorIdle { get; set; } = TimeSpan.FromMinutes(5); // las pruebas la acortan
    private DispatcherTimer? _translatorTimer;

    private void ScheduleTranslatorRelease()
    {
        _translatorTimer ??= CreateTranslatorTimer();
        _translatorTimer.Stop();
        _translatorTimer.Start();
    }

    private DispatcherTimer CreateTranslatorTimer()
    {
        var timer = new DispatcherTimer { Interval = TranslatorIdle };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            if (!await _translatorGate.WaitAsync(0)) { timer.Start(); return; } // traduciendo: se reintenta luego
            try
            {
                if (_translator is { } translator)
                {
                    _translator = null;
                    await translator.DisposeAsync();
                }
            }
            finally
            {
                _translatorGate.Release();
            }
        };
        return timer;
    }

    private void TranslateSelection_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true } doc) return;
        if (doc.SelectedText.Trim().Length == 0)
        {
            doc.TranslationStatus = L.T("Primero seleccione texto en la página (arrastrando con el ratón).");
            return;
        }
        _ = TranslateAsync(doc, TranslationText.Join(doc.SelectedText), L.T("la selección"));
    }

    private async void TranslatePage_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true, Client: { } client } doc) return;
        try
        {
            // Con sus párrafos, columnas y tablas; si no los hay, el texto tal como viene.
            var content = await client.GetPageContentAsync(doc.CurrentPage - 1, CancellationToken.None);
            string text = await Task.Run(() => DocumentReader.PlainText(DocumentReader.Read([content])));
            if (text.Trim().Length == 0) text = TranslationText.Join(await client.ExtractTextAsync(doc.CurrentPage - 1, CancellationToken.None));
            if (text.Trim().Length == 0)
            {
                doc.TranslationStatus = L.T("Esta página no tiene texto (¿es un escaneo?). Use primero Herramientas → Reconocer texto (OCR).");
                return;
            }
            await TranslateAsync(doc, text, L.F($"la página {doc.CurrentPage}"));
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException)
        {
            doc.TranslationStatus = L.T("No se pudo leer el texto de la página.");
        }
    }

    private void TranslateCopy_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { TranslationText.Length: > 0 } doc) return;
        try
        {
            Clipboard.SetText(doc.TranslationText);
            doc.TranslationStatus = L.T("Traducción copiada.");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            doc.TranslationStatus = L.T("No se pudo acceder al portapapeles; inténtelo de nuevo.");
        }
    }

    private async Task TranslateAsync(DocumentViewModel doc, string text, string what)
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "traductor", "manifest.json")))
        {
            doc.TranslationStatus = L.T("No se encontró el traductor (carpeta «traductor» junto a ThorPdf.exe). Descargue de nuevo el ZIP completo.");
            return;
        }
        string pair = doc.TranslateDirection == 1 ? "es-en" : "en-es";
        doc.IsTranslating = true;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        doc.TranslationStatus = L.F($"Traduciendo {what}… (la primera vez se carga y verifica el modelo; tarda unos segundos)");
        await _translatorGate.WaitAsync();
        try
        {
            if (_translator is null || _translator.IsFaulted)
            {
                if (_translator is not null) await _translator.DisposeAsync();
                _translator = await RenderClient.StartAsync(probeDirectory: null, CancellationToken.None);
            }
            var translator = _translator;
            doc.TranslationStatus = "";
            // Una traducción a la vez (_translatorGate): el indicador siempre está libre aquí.
            var result = await _translation.RunAsync(L.T("Traducir"), L.F($"Traduciendo {what}… (la primera vez se carga y verifica el modelo; tarda unos segundos)"), async (show, ct) =>
            {
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, doc.Lifetime);
                var progress = new Progress<(int Part, int Parts)>(p =>
                {
                    if (p.Parts > 1) show.Say(L.F($"Traduciendo {what}… parte {p.Part} de {p.Parts}"), p.Part - 1, p.Parts);
                });
                return await TranslationText.RunAsync(text, part => translator.TranslateAsync(new TranslateRequest(pair, part), stop.Token), progress, stop.Token);
            });
            doc.IsTranslating = false; // un aviso de avance atrasado ya no debe tapar el resultado
            doc.TranslationText = result.Text.ReplaceLineEndings(Environment.NewLine);
            doc.TranslationStatus = L.F($"Traducido {what} ({(pair == "en-es" ? L.T("inglés → español") : L.T("español → inglés"))}) en {timer.Elapsed.TotalSeconds:0.0} s. " +
                                    $"Traducción automática: revísela antes de usarla.");
            if (result.Missing.Length > 0)
            {
                string list = string.Join(" · ", result.Missing.Take(8)) + (result.Missing.Length > 8 ? "…" : "");
                doc.TranslationStatus += " " + L.F($"Compare con el original, porque no quedó igual: {list}");
            }
        }
        catch (OperationCanceledException)
        {
            doc.TranslationStatus = L.T("Traducción cancelada.");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException)
        {
            doc.TranslationStatus = L.T("No se pudo traducir: ") + ex.Message;
        }
        finally
        {
            _translatorGate.Release();
            doc.IsTranslating = false;
            ScheduleTranslatorRelease();
        }
    }

    // ---------------------------------------------------------------- Office ↔ PDF

    private bool _externalAppAcknowledged;

    /// <summary>
    /// Aviso antes de abrir un documento con un programa externo (Office o LibreOffice), que no corre en el motor
    /// aislado. Se pide una vez por sesión.
    /// </summary>
    private bool ConfirmExternalApp(string app)
    {
        if (_externalAppAcknowledged) return true;
        var answer = MessageBox.Show(this,
            L.F($"Para esta conversión THOR abrirá el documento con {app}. Ese programa corre FUERA del motor aislado de THOR, con los " +
            $"permisos de su usuario de Windows (puede leer sus archivos y usar la red).\n\n" +
            $"THOR lo abre sin ventana, en solo lectura y con las macros desactivadas, pero un documento malicioso podría aprovechar " +
            $"un fallo de {app}. Convierta solo documentos de confianza y mantenga {app} actualizado.\n\n" +
            $"¿Continuar? (No se volverá a preguntar hasta que cierre THOR.)"),
            L.T("Programa externo fuera del aislamiento"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        _externalAppAcknowledged = answer == MessageBoxResult.Yes;
        return _externalAppAcknowledged;
    }

    private async void OfficeToPdf_Click(object sender, RoutedEventArgs e) => await OfficeToPdfAsync(null);

    private async Task OfficeToPdfAsync(string? initial)
    {
        string? source = initial;
        if (source is null)
        {
            var open = new OpenFileDialog
            {
                Title = L.T("Elija el documento de Office"),
                Filter = L.T("Documentos de Office|") + string.Join(";", OfficeConverter.WordExtensions.Concat(OfficeConverter.ExcelExtensions)
                    .Concat(OfficeConverter.PowerPointExtensions).Select(x => "*" + x)) + L.T("|Todos los archivos|*.*"),
            };
            if (open.ShowDialog(this) != true) return;
            source = open.FileName;
        }
        if (OfficeConverter.AppFor(source) is not { } app)
        {
            MessageBox.Show(this, L.T("Ese tipo de archivo no se puede convertir."), L.T("Convertir a PDF"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (OfficeConverter.NeedsPassword(source))
        {
            ShowOfficePassword(new OfficePasswordException());
            return;
        }
        // Microsoft Office es opcional: sin él se usa LibreOffice (gratuito) si está instalado.
        string? libreOffice = OfficeConverter.FindLibreOffice();
        var engine = OfficeConverter.Choose(OfficeConverter.IsInstalled(app), libreOffice is not null);
        if (engine == OfficeEngine.None)
        {
            MessageBox.Show(this,
                L.F($"Para convertir este archivo hace falta un programa de oficina instalado en este equipo: Microsoft {app} o " +
                $"LibreOffice, que es gratuito (libreoffice.org).\n\nTHOR PDF no descarga ni instala nada por su cuenta: si quiere usar " +
                $"LibreOffice, instálelo usted y vuelva a intentarlo."),
                L.T("Convertir a PDF"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!ConfirmExternalApp(engine == OfficeEngine.LibreOffice ? "LibreOffice" : $"Microsoft {app}")) return;
        var save = new SaveFileDialog
        {
            Title = L.T("Guardar el PDF"),
            Filter = L.T("Documento PDF (*.pdf)|*.pdf"),
            FileName = SafeFileName(Path.GetFileNameWithoutExtension(source)) + ".pdf",
            InitialDirectory = Path.GetDirectoryName(source),
        };
        if (save.ShowDialog(this) != true) return;
        Task<bool> WithLibreOffice() => RunOfficeJobAsync((_, ct) => OfficeConverter.LibreOfficeToPdfAsync(libreOffice!, source, save.FileName, ct),
            L.T("Convertir a PDF"), L.T("Convirtiendo con LibreOffice…"), save.FileName, openResult: true);
        if (engine == OfficeEngine.LibreOffice)
        {
            await WithLibreOffice();
            return;
        }
        await RunOfficeJobAsync((tell, ct) => OfficeConverter.ToPdfAsync(source, save.FileName, tell, ct), L.T("Convertir a PDF"), L.F($"Convirtiendo con Microsoft {app}…"), save.FileName, openResult: true,
            instead: libreOffice is null ? null : async () => { if (ConfirmExternalApp("LibreOffice")) await WithLibreOffice(); },
            offer: L.F($"Microsoft {app} no pudo convertir el documento.\n\nEn este equipo también está LibreOffice. ¿Intentarlo con él?"));
    }

    private async void ExportWord_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true } doc || _organizing || !MayConvert(doc) || !await ReadyToSaveAsync(doc)) return;
        // Sin Word, con un PDF protegido (que Word no abre) o porque así se prefiere, convierte THOR: Office es opcional.
        if (!UsesWord(doc))
        {
            if (AcceptsNoWord() && WordModeDialog.Ask(this) is not null) await AskAndConvertAsync(BuiltInFormat.Word);
            return;
        }
        if (!ConfirmExternalApp("Microsoft Word")) return;
        if (doc.HasUnsavedChanges &&
            MessageBox.Show(this, L.T("Word convertirá el archivo tal como está guardado; los cambios sin guardar no se incluirán.\n\n¿Continuar?"),
                L.T("Exportar a Word"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }
        var save = new SaveFileDialog
        {
            Title = L.T("Guardar como documento de Word"),
            Filter = L.T("Documento de Word (*.docx)|*.docx"),
            FileName = SafeFileName(Path.GetFileNameWithoutExtension(doc.Title)) + ".docx",
            InitialDirectory = Path.GetDirectoryName(doc.FilePath),
        };
        if (save.ShowDialog(this) != true) return;
        if (!await RunOfficeJobAsync((tell, ct) => OfficeConverter.PdfToWordAsync(doc.FilePath, save.FileName, tell, ct), L.T("Exportar a Word"), L.T("Convirtiendo con Microsoft Word…"), save.FileName, openResult: false,
                instead: () => ConvertWithoutWordAsync(doc, save.FileName), offer: WordFailed)) return;
        if (File.Exists(save.FileName))
        {
            MessageBox.Show(this, L.T("Documento de Word guardado:\n") + save.FileName + L.T("\n\nRevise el formato: la conversión de PDF a Word nunca es perfecta, ") +
                L.T("sobre todo con tablas, columnas o páginas escaneadas."), L.T("Exportar a Word"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    /// <summary>Si convierte Microsoft Word: hay que tenerlo, no haber elegido a THOR y que el PDF no esté protegido, porque Word no lo abre.</summary>
    private static bool UsesWord(DocumentViewModel doc) => Preferences.WordEngine != WordEngine.BuiltIn && OfficeConverter.WordOpensPdf && !doc.IsEncrypted;

    /// <summary>Con Word compatible, o si se prefirió a THOR, no se avisa nada: el aviso es solo para cuando falta.</summary>
    private bool AcceptsNoWord() => Preferences.WordEngine == WordEngine.BuiltIn || OfficeConverter.WordOpensPdf || NoWordDialog.Ask(this, tooOld: OfficeConverter.IsInstalled(OfficeApp.Word));

    private static string WordFailed =>
        L.T("Microsoft Word no pudo convertir el documento.\n\nTHOR PDF puede hacerlo con su propio motor. Algunas imágenes, tablas, colores y elementos del diseño original podrían no conservarse.\n\n¿Convertir con THOR PDF?");

    private async Task ConvertWithoutWordAsync(DocumentViewModel doc, string target)
    {
        if (doc.Client is { } client) await ConvertBuiltInAsync(doc, client, BuiltInFormat.Word, target);
    }

    /// <summary>Un trabajo de Office o LibreOffice, con una ventana que deja cancelarlo. El destino solo cambia si termina bien.</summary>
    /// <param name="instead">Si el programa de oficina falla, otra forma de obtener el archivo que se le ofrece a la persona.</param>
    /// <param name="offer">La pregunta con que se ofrece.</param>
    /// <returns>True si el programa de oficina hizo el trabajo.</returns>
    private async Task<bool> RunOfficeJobAsync(Func<Action<OfficeState, OfficeWatch>, CancellationToken, Task> job, string title, string status, string target, bool openResult, Func<Task>? instead = null, string offer = "")
    {
        bool failed = false;
        _organizing = true;
        try
        {
            await WorkAsync(title, status + L.T(" (puede tardar un poco la primera vez)"), async (show, ct) =>
            {
                await job((state, watch) => TellOffice(show, state, status, watch.App, watch.Show), ct);
                return true;
            });
            ShowDone(L.F($"Guardado: {target}"));
            if (openResult) OfferToOpen(target);
            return true;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = L.T("Conversión cancelada: no se guardó nada.");
        }
        catch (System.Runtime.InteropServices.COMException ex) when (ex.Message.Contains("impresora", StringComparison.OrdinalIgnoreCase) ||
                                                                       ex.Message.Contains("printer", StringComparison.OrdinalIgnoreCase))
        {
            // Excel (y a veces Word) necesita una impresora instalada para calcular las páginas, aunque no imprima nada.
            StatusText.Text = L.T("No se pudo convertir: Office necesita una impresora instalada.");
            MessageBox.Show(this,
                L.T("Office necesita que haya al menos una impresora instalada en Windows para calcular las páginas del PDF " +
                "(no imprime nada). La impresora virtual «Microsoft Print to PDF» sirve y viene con Windows:\n\n" +
                "1. Pulse Windows + R, escriba  optionalfeatures  y pulse Enter.\n" +
                "2. Marque «Microsoft Print to PDF» y pulse Aceptar.\n" +
                "3. Vuelva a convertir el documento.\n\n" +
                "Si ya está marcada, revise en Configuración → Bluetooth y dispositivos → Impresoras y escáneres que aparezca en la lista."),
                L.T("Convertir a PDF"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (OfficePasswordException ex)
        {
            ShowOfficePassword(ex); // tampoco se ofrece LibreOffice: le pasaría lo mismo
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException
            or TimeoutException or OfficeNotInstalledException or NotSupportedException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException
            or System.ComponentModel.Win32Exception)
        {
            StatusText.Text = L.T("No se pudo convertir.");
            if (instead is null) ErrorDialog.Show(this, L.T("El programa de oficina no pudo convertir el documento (¿está protegido con contraseña o dañado?)."), ex);
            else failed = true;
        }
        finally
        {
            _organizing = false;
        }
        if (failed && MessageBox.Show(this, offer, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) await instead!();
        return false;
    }

    /// <summary>No es una falla de THOR ni de Office: se dice qué pasa y qué hacer, y el detalle técnico queda solo para copiarlo.</summary>
    private void ShowOfficePassword(OfficePasswordException ex)
    {
        StatusText.Text = L.T("No se convirtió: el archivo tiene contraseña.");
        ErrorDialog.Tell(this, L.T("Convertir a PDF"), L.T("No se pudo convertir: el archivo tiene contraseña"),
            L.T("Ábralo con su programa, quítele la contraseña y guárdelo. Después vuelva a convertirlo.\n\nEl archivo original no se modificó."), ex);
    }

    private void ImagesToPdf_Click(object sender, RoutedEventArgs e) =>
        new ImagesToPdfWindow([], path => _ = OpenFromImagesAsync(path)) { Owner = this }.ShowDialog();

    /// <summary>
    /// PDF recién creado desde imágenes: se abre y se ofrece reconocer su texto (OCR) para poder buscarlo y copiarlo,
    /// por si las imágenes contienen texto (fotos de documentos, capturas, escaneos).
    /// </summary>
    private async Task OpenFromImagesAsync(string path)
    {
        await OpenFileAsync(path);
        if (Current is not { IsLoaded: true } doc || !string.Equals(doc.FilePath, path, StringComparison.OrdinalIgnoreCase)) return;
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "ocr", "libtesseract-5.dll"))) return;
        if (MessageBox.Show(this,
                L.T("Si las imágenes contienen texto (fotos de documentos, capturas o escaneos), THOR puede reconocerlo para que pueda " +
                "buscarlo, seleccionarlo y copiarlo. Todo se hace en este equipo, sin internet.\n\n¿Reconocer el texto ahora (OCR)?"),
                L.T("Crear PDF desde imágenes"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) == MessageBoxResult.Yes)
        {
            Ocr_Click(this, new RoutedEventArgs());
        }
    }

    /// <summary>Gira solo la página actual en el documento abierto; se guarda con Guardar (sin crear copias).</summary>
    private async void RotateCurrentPage_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true } doc || _organizing) return;
        if (sender is not FrameworkElement { Tag: string tag } || !int.TryParse(tag, out int turns)) return;
        if (!doc.CanAssemble)
        {
            ShowAssemblyRestricted(this, doc.Title);
            return;
        }
        int index = Math.Clamp(doc.CurrentPage - 1, 0, doc.PageCount - 1);
        var page = doc.Pages[index];
        if (page.RedactionHits.Count > 0)
        {
            MessageBox.Show(this, L.T("Esta página tiene zonas marcadas para ocultar. Aplique o quite esas marcas antes de girarla."),
                L.T("Girar página"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (doc.IsSigned && !_signedRotateWarned)
        {
            if (MessageBox.Show(this, L.T("El documento tiene firma digital. Si guarda la página girada, la firma dejará de ser válida en el archivo guardado.\n\n¿Girar de todas formas?"),
                    L.T("Girar página"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            _signedRotateWarned = true;
        }
        try
        {
            await doc.RotatePageAsync(page, turns);
            StatusText.Text = L.F($"Página {page.Number} girada. Queda pendiente: Ctrl+S la guarda junto con los comentarios.");
            if (doc.AutoFitView && doc.Mode != ViewMode.Continuous)
            {
                await Dispatcher.InvokeAsync(() => FitWhole(doc), DispatcherPriority.Loaded);
            }
            else
            {
                GoToPage(page.Number);
            }
        }
        catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.AssemblyNotAllowed)
        {
            ShowAssemblyRestricted(this, doc.Title);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException)
        {
            ErrorDialog.Show(this, L.T("No se pudo girar la página."), ex);
        }
    }

    private bool _signedRotateWarned;

    /// <summary>
    /// Exporta páginas como imágenes. El motor aislado dibuja cada página; aquí solo se codifica la imagen ya
    /// dibujada (píxeles propios, no datos del archivo), así que ningún dato del PDF se interpreta fuera del motor.
    /// </summary>
    private async void ExportImages_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true, Client: { } client } doc || _organizing || !MayConvert(doc)) return;
        if (ExportImagesDialog.Ask(this, [.. doc.Pages.Select(p => (p.WidthPt, p.HeightPt))], doc.CurrentPage) is not { } choice) return;
        var folderDialog = new Microsoft.Win32.OpenFolderDialog { Title = L.T("Carpeta donde guardar las imágenes") };
        if (doc.FilePath is { } path) folderDialog.InitialDirectory = Path.GetDirectoryName(path);
        if (folderDialog.ShowDialog(this) != true) return;
        string folder = folderDialog.FolderName;
        string baseName = SafeFileName(Path.GetFileNameWithoutExtension(doc.Title));
        string ext = choice.Format == ImageExportFormat.Png ? ".png" : ".jpg";
        int digits = Math.Max(3, doc.PageCount.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);

        var names = choice.Pages.Select(i => Path.Combine(folder, L.F($"{baseName} - página {(i + 1).ToString(new string('0', digits), System.Globalization.CultureInfo.InvariantCulture)}{ext}"))).ToList();
        int existing = names.Count(File.Exists);
        if (existing > 0 && MessageBox.Show(this, L.F($"{existing} de los archivos ya existen en esa carpeta y se reemplazarán.\n\n¿Continuar?"),
                L.T("Exportar imágenes"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }

        await ExportImagesAsync(doc, client, choice, names, folder);
    }

    /// <summary>De a una página: nunca hay más de una imagen en memoria. Al cancelar quedan las ya terminadas, todas completas.</summary>
    internal async Task ExportImagesAsync(DocumentViewModel doc, RenderClient client, ImageExportChoice choice, List<string> names, string folder)
    {
        if (!MayConvert(doc)) return;
        _organizing = true;
        int saved = 0;
        try
        {
            await WorkAsync(L.T("Exportar imágenes"), L.T("Preparando las imágenes…"), async (show, ct) =>
            {
                for (; saved < choice.Pages.Length; saved++)
                {
                    ct.ThrowIfCancellationRequested();
                    int index = choice.Pages[saved];
                    show.Say(L.F($"página {index + 1} ({saved + 1} de {choice.Pages.Length})"), saved, choice.Pages.Length);
                    var page = doc.Pages[index];
                    var (width, height, dpi) = ImageSize.Of(page.WidthPt, page.HeightPt, choice.Dpi);
                    var bitmap = await client.RenderAsync(new RenderPageRequest(index, width, height, 0), CancellationToken.None); // cancelar a medias detendría el motor del documento
                    byte[] encoded = await Task.Run(() => EncodeImage(bitmap, choice, dpi), ct); // fuera del hilo de la ventana
                    await WriteFileAtomicAsync(names[saved], encoded);
                }
                return true;
            });
            ShowDone(L.F($"{saved} imagen(es) guardada(s) en {folder}"));
            if (Converted is { } told) told(StatusText.Text);
            else if (MessageBox.Show(this, L.F($"Se guardaron {saved} imagen(es) en:\n{folder}\n\n¿Abrir la carpeta?"), L.T("Exportar imágenes"),
                    MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = false })?.Dispose();
            }
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = saved == 0 ? L.T("Exportación cancelada: no se guardó ninguna imagen.")
                : L.F($"Exportación cancelada: quedaron {saved} de {choice.Pages.Length} imagen(es), completas, en {folder}");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ErrorDialog.Show(this, L.T("No se pudieron exportar las imágenes."), ex);
        }
        finally
        {
            _organizing = false;
            if (saved > 20) AfterLargeWork?.Invoke(); // el motor dibujó muchas páginas grandes
        }
    }

    private static byte[] EncodeImage(PageBitmap bitmap, ImageExportChoice choice, double dpi)
    {
        int size = bitmap.Width * bitmap.Height * 4;
        byte[] pixels = bitmap.Offset == 0 ? bitmap.Pixels : bitmap.Pixels.AsSpan(bitmap.Offset, size).ToArray();
        var source = BitmapSource.Create(bitmap.Width, bitmap.Height, dpi, dpi, PixelFormats.Bgr32, null, pixels, bitmap.Width * 4);
        BitmapEncoder encoder = choice.Format == ImageExportFormat.Png ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = Math.Clamp(choice.Quality, 1, 100) };
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private async void ExportText_Click(object sender, RoutedEventArgs e) => await AskAndConvertAsync(BuiltInFormat.Text);

    /// <summary>Un archivo que no es PDF (texto, imagen, Office): también entero o nada.</summary>
    private static async Task WriteFileAtomicAsync(string target, byte[] data) =>
        await SafeFile.WriteAsync(target, async file => await file.WriteAsync(data));

    // ---------------------------------------------------------------- Guardar como (todos los formatos)

    /// <summary>
    /// Guardar como: un solo diálogo con todos los formatos. PDF (con comentarios y campos rellenados), Word, texto o
    /// imágenes (una por página). El original nunca se modifica salvo que el usuario elija sobrescribirlo como PDF.
    /// </summary>
    private async void SaveAs_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true } doc || _organizing || !await ReadyToSaveAsync(doc) || doc.Client is not { } client) return;
        string baseName = SafeFileName(Path.GetFileNameWithoutExtension(doc.Title));
        var dialog = new SaveFileDialog
        {
            Title = L.T("Guardar como"),
            Filter = L.T("Documento PDF (*.pdf)|*.pdf|" +
                     "Documento de Word (*.docx)|*.docx|" +
                     "Libro de Excel, una hoja por página (*.xlsx)|*.xlsx|" +
                     "Presentación de PowerPoint, una diapositiva por página (*.pptx)|*.pptx|" +
                     "Texto (*.txt)|*.txt|" +
                     "Imágenes PNG, una por página (*.png)|*.png|" +
                     "Imágenes JPEG, una por página (*.jpg)|*.jpg"),
            FileName = baseName + L.T(" - copia"),
            InitialDirectory = Path.GetDirectoryName(doc.FilePath),
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != true) return;
        string target = dialog.FileName;
        if (dialog.FilterIndex is >= 2 and <= 7 && !MayConvert(doc)) return; // antes de preguntar cómo debe quedar
        switch (dialog.FilterIndex)
        {
            case 2:
                await SaveAsWordAsync(doc, client, target);
                break;
            case 3:
                if (SheetModeDialog.Ask(this) is not null) await ConvertBuiltInAsync(doc, client, BuiltInFormat.Excel, target);
                break;
            case 4:
                await ConvertBuiltInAsync(doc, client, BuiltInFormat.PowerPoint, target);
                break;
            case 5:
                await ConvertBuiltInAsync(doc, client, BuiltInFormat.Text, target);
                break;
            case 6:
            case 7:
            {
                var format = dialog.FilterIndex == 6 ? ImageExportFormat.Png : ImageExportFormat.Jpeg;
                string folder = Path.GetDirectoryName(target)!;
                string stem = Path.GetFileNameWithoutExtension(target), ext = format == ImageExportFormat.Png ? ".png" : ".jpg";
                int digits = Math.Max(3, doc.PageCount.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
                List<string> names = doc.PageCount == 1
                    ? [Path.Combine(folder, stem + ext)]
                    : Enumerable.Range(1, doc.PageCount)
                        .Select(n => Path.Combine(folder, L.F($"{stem} - página {n.ToString(new string('0', digits), System.Globalization.CultureInfo.InvariantCulture)}{ext}")))
                        .ToList();
                int existing = doc.PageCount == 1 ? 0 : names.Count(File.Exists); // el diálogo ya preguntó por el archivo único
                if (existing > 0 && MessageBox.Show(this, L.F($"{existing} de las imágenes ya existen en esa carpeta y se reemplazarán.\n\n¿Continuar?"),
                        L.T("Guardar como imágenes"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                {
                    return;
                }
                await ExportImagesAsync(doc, client, new ImageExportChoice([.. Enumerable.Range(0, doc.PageCount)], format, 150), names, folder);
                break;
            }
            default:
                await SaveToAsync(doc, target);
                break;
        }
    }

    /// <summary>
    /// A Word con el Word instalado, incluyendo los comentarios y campos rellenados: se pasa por un PDF temporal en la
    /// carpeta temporal del usuario, que se borra al terminar.
    /// </summary>
    private async Task SaveAsWordAsync(DocumentViewModel doc, RenderClient client, string target)
    {
        if (!UsesWord(doc))
        {
            if (AcceptsNoWord() && WordModeDialog.Ask(this) is not null) await ConvertBuiltInAsync(doc, client, BuiltInFormat.Word, target); // sin Word: conversión integrada
            return;
        }
        if (!ConfirmExternalApp("Microsoft Word")) return;
        string temp = Path.Combine(Path.GetTempPath(), $"thorpdf-{Guid.NewGuid():N}.pdf");
        try
        {
            byte[] pdf = await client.SaveWithChangesAsync(CancellationToken.None);
            await File.WriteAllBytesAsync(temp, pdf);
            if (!await RunOfficeJobAsync((tell, ct) => OfficeConverter.PdfToWordAsync(temp, target, tell, ct), L.T("Guardar como Word"), L.T("Convirtiendo con Microsoft Word…"), target, openResult: false,
                    instead: () => ConvertWithoutWordAsync(doc, target), offer: WordFailed)) return;
            if (File.Exists(target))
            {
                MessageBox.Show(this, L.T("Documento de Word guardado:\n") + target + L.T("\n\nRevise el formato: la conversión de PDF a Word nunca es perfecta, ") +
                    L.T("sobre todo con tablas, columnas o páginas escaneadas."), L.T("Guardar como Word"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException)
        {
            ErrorDialog.Show(this, L.T("No se pudo guardar como Word."), ex);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { }
        }
    }

    private void Organize_Click(object sender, RoutedEventArgs e) => Organize(OrganizeOperation.Extract);
    private void OrganizeDelete_Click(object sender, RoutedEventArgs e) => Organize(OrganizeOperation.Delete);
    private void OrganizeRotate_Click(object sender, RoutedEventArgs e) => Organize(OrganizeOperation.Rotate);
    private void OrganizeSplit_Click(object sender, RoutedEventArgs e) => Organize(OrganizeOperation.Split);

    private async void Organize(OrganizeOperation initial)
    {
        if (OrganizableDocument() is not { } doc || !await ReadyToSaveAsync(doc)) return;
        if (OrganizeDialog.Ask(this, doc.Title, doc.PageCount, doc.CurrentPage, initial, OutlineOf(doc)) is not { } choice) return;

        switch (choice.Operation)
        {
            case OrganizeOperation.Extract:
                _ = BuildAndSaveAsync(doc, [.. choice.Indices.Select(i => new PagePick(0, i, 0))],
                    L.F($" - páginas {Describe(choice.Indices)}"), L.F($"{choice.Indices.Length} páginas extraídas"));
                break;
            case OrganizeOperation.Delete:
            {
                var removed = choice.Indices.ToHashSet();
                var keep = Enumerable.Range(0, doc.PageCount).Where(i => !removed.Contains(i)).Select(i => new PagePick(0, i, 0)).ToArray();
                _ = BuildAndSaveAsync(doc, keep, L.T(" - sin páginas eliminadas"), L.F($"Copia guardada sin {removed.Count} páginas"));
                break;
            }
            case OrganizeOperation.Rotate:
            {
                var rotated = choice.Indices.ToHashSet();
                var all = Enumerable.Range(0, doc.PageCount).Select(i => new PagePick(0, i, rotated.Contains(i) ? choice.QuarterTurns : 0)).ToArray();
                _ = BuildAndSaveAsync(doc, all, L.T(" - girado"), L.F($"Copia guardada con {rotated.Count} páginas giradas"));
                break;
            }
            case OrganizeOperation.Split:
                _ = SplitAsync(doc, choice.Split!);
                break;
        }
    }

    /// <summary>Recibe el nombre del documento restringido en vez de mostrar el aviso (solo en las pruebas).</summary>
    internal static Action<string>? Restricted { get; set; }

    private static void ShowAssemblyRestricted(Window owner, string name)
    {
        if (Restricted is { } restricted)
        {
            restricted(name);
            return;
        }
        MessageBox.Show(owner,
            L.F($"«{name}» está protegido por su autor: permite verlo, buscar e imprimir, pero no modificarlo ni reorganizar sus páginas " +
            $"(tampoco extraerlas ni combinarlas con otros documentos).\n\n" +
            $"THOR PDF respeta esa restricción. Si necesita esas páginas en otro documento, pida al autor una versión sin restricciones."),
            L.T("Documento protegido"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>Texto corto para el nombre sugerido: «1-3», «5», «2, 4».</summary>
    private static string Describe(int[] indices)
    {
        if (indices.Length == 1) return (indices[0] + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        bool ascending = indices.Zip(indices.Skip(1)).All(p => p.Second == p.First + 1);
        return ascending ? $"{indices[0] + 1}-{indices[^1] + 1}" : L.T("seleccionadas");
    }

    private string? AskTarget(DocumentViewModel doc, string suffix, string title, Window? owner = null)
    {
        string baseName = Path.GetFileNameWithoutExtension(doc.FilePath);
        if (ChooseTarget is { } choose) return choose(baseName + suffix) is { } chosen && MayReplace(doc, chosen, this) ? chosen : null;
        var dialog = new SaveFileDialog
        {
            FileName = SafeFileName(baseName + suffix) + ".pdf",
            InitialDirectory = Path.GetDirectoryName(doc.FilePath),
            Filter = L.T("Documentos PDF (*.pdf)|*.pdf"),
            DefaultExt = ".pdf",
            AddExtension = true,
            Title = title,
            OverwritePrompt = true,
        };
        owner ??= this;
        if (dialog.ShowDialog(owner) != true) return null;
        string target = Path.GetFullPath(dialog.FileName);
        return MayReplace(doc, target, owner) ? target : null;
    }

    /// <summary>Pregunta si reemplazar un archivo que está abierto; recibe la pregunta (las pruebas la reemplazan).</summary>
    internal Func<string, bool>? AskReplace { get; set; }

    /// <summary>Si ese archivo está abierto, pregunta antes de reemplazarlo.</summary>
    private bool MayReplace(DocumentViewModel doc, string target, Window owner)
    {
        bool same = string.Equals(target, Path.GetFullPath(doc.FilePath), StringComparison.OrdinalIgnoreCase);
        // El original ya no está ahí (se movió o cambió de nombre): no hay nada que reemplazar, y de eso avisa el propio guardado. Preguntar aquí
        // si reemplazarlo era decir dos cosas distintas de lo mismo. Si volviera a aparecer mientras tanto, guardar lo detecta y no lo pisa.
        if (same && doc.HasLost(target)) return true;
        if (!same && !_documents.Any(d => string.Equals(Path.GetFullPath(d.FilePath), target, StringComparison.OrdinalIgnoreCase))) return true;
        string question = same
            ? L.T("Eligió el mismo archivo que tiene abierto: el original se reemplazará por el resultado.\n\n¿Desea reemplazar el original?")
            : L.T("Ese archivo está abierto en otra pestaña y se reemplazará.\n\n¿Desea continuar?");
        if (AskReplace is { } ask) return ask(question);
        if (ChooseTarget is not null) return true; // en las pruebas que no miran esto, elegir el archivo ya es decidir
        return MessageBox.Show(owner, question, L.T("Reemplazar archivo"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private static PagePick[] AllPages(DocumentViewModel doc) => [.. Enumerable.Range(0, doc.PageCount).Select(i => new PagePick(0, i, 0))];

    /// <param name="keepSources">Los otros PDF cargados se siguen usando si esto no termina bien: los suelta quien llama.</param>
    private async Task<bool> BuildAndSaveAsync(DocumentViewModel doc, PagePick[] picks, string suffix, string doneMessage, Window? owner = null, bool keepSources = false)
    {
        owner ??= this;
        if (doc.Client is not { } client || !await AcceptPlainResultAsync(doc, owner, picks) || AskTarget(doc, suffix, L.T("Guardar el resultado como"), owner) is not { } target) return false;
        _organizing = true;
        try
        {
            byte[] pdf = await WorkAsync(L.T("Crear documento"), L.F($"generando {picks.Length} páginas en el motor aislado…"), async (show, ct) =>
            {
                byte[] made = await client.BuildDocumentAsync(new BuildDocumentRequest(picks, keepSources), CancellationToken.None);
                ct.ThrowIfCancellationRequested();
                show.Finish(L.T("comprobando y guardando…"));
                await WriteAtomicAsync(target, made, client, doc);
                return made;
            }, owner: owner);
            ShowDone(L.F($"{doneMessage}: {target} ({picks.Length} páginas, {pdf.Length / 1024.0:N0} KB)."));
            OfferToOpen(target, owner);
            return true;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = L.T("Operación cancelada: no se guardó nada.");
            return false;
        }
        catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.AssemblyNotAllowed)
        {
            StatusText.Text = L.T("Uno de los documentos no permite reorganizar sus páginas.");
            ShowAssemblyRestricted(owner, doc.Title);
            return false;
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Mouse.OverrideCursor = null;
            StatusText.Text = L.T("No se pudo guardar el resultado.");
            ErrorDialog.Show(owner, L.T("No se pudo generar el documento nuevo."), ex);
            return false;
        }
        finally
        {
            Mouse.OverrideCursor = null;
            _organizing = false;
        }
    }

    private async void Merge_Click(object sender, RoutedEventArgs e)
    {
        if (OrganizableDocument() is not { } doc || !await ReadyToSaveAsync(doc) || doc.Client is not { } client) return;
        var dialog = new OpenFileDialog
        {
            Filter = L.T("Documentos PDF (*.pdf)|*.pdf"),
            Multiselect = true,
            Title = L.F($"Elija los PDF que se añadirán al final de «{doc.Title}» (en el orden en que aparecen)"),
        };
        if (dialog.ShowDialog(this) != true) return;
        var files = dialog.FileNames.OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (files.Length > Limits.MaxSources)
        {
            ShowError(L.F($"Se pueden combinar como máximo {Limits.MaxSources} archivos a la vez."));
            return;
        }

        _organizing = true;
        try
        {
            _sources.Clear();
            var picks = Enumerable.Range(0, doc.PageCount).Select(i => new PagePick(0, i, 0)).ToList();
            foreach (string file in files)
            {
                if (await LoadSourceFileAsync(client, file, this) is not { } loaded)
                {
                    StatusText.Text = L.T("Combinación cancelada.");
                    return;
                }
                picks.AddRange(Enumerable.Range(0, loaded.Info.PageCount).Select(i => new PagePick(loaded.Info.SourceId, i, 0)));
            }

            _organizing = false;
            await BuildAndSaveAsync(doc, [.. picks], L.T(" - combinado"), L.F($"{files.Length + 1} documentos combinados"));
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException)
        {
            StatusText.Text = L.T("No se pudo combinar.");
            ErrorDialog.Show(this, L.T("No se pudo preparar la combinación."), ex);
        }
        finally
        {
            _organizing = false;
            _sources.Clear();
        }
    }

    /// <summary>
    /// Lee otro PDF (tamaño y firma), lo carga en el motor aislado del documento y pide la contraseña si hace falta.
    /// Devuelve null si el usuario cancela o el archivo no sirve (en ese caso ya se mostró el motivo).
    /// </summary>
    private async Task<(SourceInfo Info, string Name)?> LoadSourceFileAsync(RenderClient client, string file, Window owner)
    {
        StatusText.Text = L.F($"Preparando «{Path.GetFileName(file)}»…");
        var info = new FileInfo(file);
        if (info.Length > Limits.MaxDocumentBytes)
        {
            MessageBox.Show(owner, L.F($"«{info.Name}» supera el tamaño máximo admitido."), "THOR PDF", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        byte[] data = await File.ReadAllBytesAsync(file);
        try
        {
            if (!LooksLikePdf(data))
            {
                MessageBox.Show(owner, L.F($"«{info.Name}» no tiene la firma de un documento PDF."), "THOR PDF", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            string? password = null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    var source = await client.LoadSourceAsync(data, password, CancellationToken.None);
                    _sources.Add(source);
                    StatusText.Text = L.F($"«{info.Name}» listo ({source.PageCount} páginas).");
                    return (source, info.Name);
                }
                catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.PasswordRequired)
                {
                    password = PasswordDialog.Ask(owner, info.Name, wrongPassword: password is not null);
                    if (password is null) return null;
                }
                catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.AssemblyNotAllowed)
                {
                    ShowAssemblyRestricted(owner, info.Name);
                    return null;
                }
            }
            return null;
        }
        finally
        {
            Array.Clear(data); // el broker no conserva copias del contenido
        }
    }

    internal static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024 ? $"{bytes / (1024.0 * 1024):N1} MB" : $"{Math.Max(1, bytes / 1024):N0} KB";

    // ---------------------------------------------------------------- Comentar (fase 3)

    /// <summary>Color «transparente»: con Resaltar quita el resaltado en lugar de añadir uno.</summary>
    private const uint NoColor = 0x1000000;
    private const float StrokeWidth = 2f;

    private enum AnnotTool { None, Note, Ink, Rectangle, Ellipse, Arrow, Line, Stamp, Signature, FreeText, Redact, FormField }

    private Signatures.SignatureChoice? _signature;

    private void Sign_Click(object sender, RoutedEventArgs e)
    {
        if (AnnotatableDocument() is null) return;
        var window = new Signatures.SignaturesWindow { Owner = this };
        if (window.ShowDialog() != true || window.Choice is not { } choice) return;
        _signature = choice;
        SetTool(AnnotTool.Signature);
    }

    private uint _annotColor = 0xFFE600;
    private AnnotTool _tool;
    private StampKind _stampKind = StampKind.Approved;

    private void AnnotColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag }) SelectColor(tag);
    }

    private void SelectColor(string tag)
    {
        _annotColor = tag == "none" ? NoColor : Convert.ToUInt32(tag, 16);
        foreach (var m in new[] { ColorYellow, ColorGreen, ColorBlue, ColorPink, ColorRed, ColorBlack, ColorNone }) m.IsChecked = (string)m.Tag == tag;
        // El color va en un recuadro interior: el estilo del botón cambia su propio fondo al pasar el ratón.
        // Muestra del color elegido junto a «Resaltar» (transparente: blanco con borde).
        CurrentColorSwatch.Background = tag == "none"
            ? Brushes.Transparent
            : new SolidColorBrush(Color.FromRgb((byte)(_annotColor >> 16), (byte)(_annotColor >> 8), (byte)_annotColor));
        StatusText.Text = tag == "none"
            ? L.T("Color transparente: seleccione texto y pulse Resaltar, Subrayar o Tachar para quitar el marcado de esa zona.")
            : L.T("Color elegido para los próximos comentarios.");
    }

    /// <summary>Color para herramientas que no son Resaltar (el transparente no aplica): null si hay que avisar.</summary>
    private uint? ColorForDrawing()
    {
        if (_annotColor != NoColor) return _annotColor;
        StatusText.Text = L.T("El color transparente solo sirve para quitar resaltados, subrayados y tachados. Elija otro color para esta herramienta.");
        return null;
    }

    private void EraseHighlight_Click(object sender, RoutedEventArgs e) => _ = MarkupAsync(MarkupKind.EraseHighlight);

    private void Tool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag } || AnnotatableDocument() is null) return;
        if (tag.StartsWith("stamp:", StringComparison.Ordinal))
        {
            _stampKind = Enum.Parse<StampKind>(tag[6..]);
            SetTool(AnnotTool.Stamp);
            return;
        }
        var tool = Enum.Parse<AnnotTool>(tag);
        SetTool(_tool == tool ? AnnotTool.None : tool);
    }

    private void Draw_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (AnnotatableDocument() is null) return;
        SetTool(_tool == AnnotTool.Ink ? AnnotTool.None : AnnotTool.Ink);
    }

    private void SetTool(AnnotTool tool)
    {
        if (tool is not (AnnotTool.None or AnnotTool.Note or AnnotTool.Signature or AnnotTool.FreeText or AnnotTool.Redact or AnnotTool.FormField) && ColorForDrawing() is null) return;
        _tool = tool;
        if (tool is not (AnnotTool.None or AnnotTool.Redact or AnnotTool.FormField)) ShowComments(); // lo que se agregue se tiene que ver
        if (GetPagesHost() is { } host)
        {
            host.Cursor = tool switch { AnnotTool.None => null, AnnotTool.Ink => Cursors.Pen, _ => Cursors.Cross };
            host.ForceCursor = tool != AnnotTool.None; // sobre las páginas manda el cursor de la herramienta
        }
        StatusText.Text = tool switch
        {
            AnnotTool.Note => L.T("Haga clic en la página donde quiere poner la nota (Esc para cancelar)."),
            AnnotTool.Redact => L.T("Arrastre sobre lo que quiere ocultar; puede marcar varias zonas. Esc para terminar. Se aplica con Proteger → Aplicar ocultación."),
            AnnotTool.FreeText => L.T("Haga clic donde debe empezar el texto (esquina superior izquierda). Esc para cancelar."),
            AnnotTool.Ink => L.T("Dibuje sobre la página con el botón izquierdo. Esc o el mismo botón para terminar."),
            AnnotTool.Rectangle => L.T("Arrastre sobre la página para dibujar un rectángulo (Esc para terminar)."),
            AnnotTool.Ellipse => L.T("Arrastre sobre la página para dibujar una elipse (Esc para terminar)."),
            AnnotTool.Arrow => L.T("Arrastre desde el inicio hasta la punta de la flecha (Esc para terminar)."),
            AnnotTool.Line => L.T("Arrastre para dibujar una línea (Esc para terminar)."),
            AnnotTool.Stamp => L.T("Haga clic en la página donde quiere poner el sello (Esc para cancelar)."),
            AnnotTool.Signature => L.T("Haga clic donde quiere la firma, o arrastre un recuadro para darle el tamaño exacto (Esc para cancelar)."),
            AnnotTool.FormField => L.T("Arrastre sobre la página un recuadro para el campo nuevo (Esc para cancelar)."),
            _ => "",
        };
        if (tool == AnnotTool.None) UpdateContextStatus();
        UpdateTools();
    }

    // Dibujo en curso: página, puntos en píxeles del borde de la página y figura de vista previa.
    private Border? _drawBorder;
    private PageViewModel? _drawPage;
    private DocumentViewModel? _drawDoc;
    private readonly List<Point> _drawPoints = [];
    private System.Windows.Shapes.Shape? _drawPreview;

    private void ToolMouseDown(DocumentViewModel doc, PageViewModel page, Border border, Point at)
    {
        double u = at.X / border.ActualWidth, v = at.Y / border.ActualHeight;
        switch (_tool)
        {
            case AnnotTool.Note:
                SetTool(AnnotTool.None);
                _ = PlaceNoteAsync(doc, page, u, v);
                return;
            case AnnotTool.FreeText:
                SetTool(AnnotTool.None);
                // Sobre un cuadro que ya está, lo que se quiere es cambiarlo, no escribir otro encima.
                if (MovableAt(doc, page, border, at, out _) is { Subtype: 3 } box) _ = EditFreeTextAsync(doc, page, box);
                else _ = PlaceFreeTextAsync(doc, page, u, v);
                return;
            case AnnotTool.Stamp:
                SetTool(AnnotTool.None);
                _ = RunAnnotationAsync(() => doc.AddStampAsync(page, _stampKind, u, v, ColorForDrawing() ?? 0xE0322D), L.T("Sello añadido."));
                return;
        }
        uint? color = _tool switch { AnnotTool.Signature => _signature?.Rgb, AnnotTool.Redact => 0xE0322D, AnnotTool.FormField => 0x2457D6, _ => ColorForDrawing() };
        if (color is not { } rgb || border.Child is not Panel panel) return;
        _drawBorder = border;
        _drawPage = page;
        _drawDoc = doc;
        _drawPoints.Clear();
        _drawPoints.Add(at);
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        double thickness = Math.Max(1, StrokeWidth * doc.Zoom * 96 / 72);
        _drawPreview = _tool switch
        {
            AnnotTool.Rectangle => new System.Windows.Shapes.Rectangle { Stroke = brush, StrokeThickness = thickness },
            AnnotTool.Signature => new System.Windows.Shapes.Rectangle { Stroke = brush, StrokeThickness = 1, StrokeDashArray = [4, 3] },
            AnnotTool.FormField => new System.Windows.Shapes.Rectangle { Stroke = brush, StrokeThickness = 1.5, StrokeDashArray = [4, 2], Fill = new SolidColorBrush(Color.FromArgb(0x14, 0x24, 0x57, 0xD6)) },
            AnnotTool.Redact => new System.Windows.Shapes.Rectangle { Stroke = brush, StrokeThickness = 1.5, Fill = new SolidColorBrush(Color.FromArgb(0x88, 0, 0, 0)) },
            AnnotTool.Ellipse => new System.Windows.Shapes.Ellipse { Stroke = brush, StrokeThickness = thickness },
            _ => new System.Windows.Shapes.Polyline { Stroke = brush, StrokeThickness = thickness, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round },
        };
        _drawPreview.IsHitTestVisible = false;
        _drawPreview.HorizontalAlignment = HorizontalAlignment.Left;
        _drawPreview.VerticalAlignment = VerticalAlignment.Top;
        panel.Children.Add(_drawPreview);
        UpdatePreview();
        border.CaptureMouse();
    }

    private void ToolMouseMove(Point at)
    {
        if (_drawBorder is null) return;
        at = new Point(Math.Clamp(at.X, 0, _drawBorder.ActualWidth), Math.Clamp(at.Y, 0, _drawBorder.ActualHeight));
        if (_tool == AnnotTool.Ink)
        {
            if ((at - _drawPoints[^1]).Length >= 1.5 && _drawPoints.Count < Limits.MaxInkPoints) _drawPoints.Add(at);
        }
        else
        {
            if (_tool == AnnotTool.Signature && _signature is { } sig)
            {
                // La firma conserva su proporción: el alto sale del ancho arrastrado.
                var a0 = _drawPoints[0];
                double w = Math.Abs(at.X - a0.X);
                double h = w / sig.Signature.Aspect;
                at = new Point(at.X, a0.Y + (at.Y >= a0.Y ? h : -h));
            }
            if (_drawPoints.Count == 1) _drawPoints.Add(at);
            else _drawPoints[^1] = at;
        }
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (_drawPreview is null || _drawPoints.Count == 0) return;
        var a = _drawPoints[0];
        var b = _drawPoints[^1];
        switch (_drawPreview)
        {
            case System.Windows.Shapes.Polyline line:
                line.Points = _tool == AnnotTool.Ink ? new PointCollection(_drawPoints) : new PointCollection { a, b };
                break;
            default:
                _drawPreview.Margin = new Thickness(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), 0, 0);
                _drawPreview.Width = Math.Abs(b.X - a.X);
                _drawPreview.Height = Math.Abs(b.Y - a.Y);
                break;
        }
    }

    private void ToolMouseUp(Point at)
    {
        if (_drawBorder is not { } border || _drawDoc is not { } doc || _drawPage is not { } page) return;
        ToolMouseMove(at);
        var points = _drawPoints.Select(p => (p.X / border.ActualWidth, p.Y / border.ActualHeight)).ToList();
        var tool = _tool;
        uint rgb = _annotColor;
        if (tool == AnnotTool.Signature)
        {
            var box = (_drawPoints[0], _drawPoints[^1]);
            CancelDrawing();
            PlaceSignature(doc, page, border, box.Item1, box.Item2);
            return;
        }
        CancelDrawing();
        if (points.Count < 2) return;
        var (u1, v1) = points[0];
        var (u2, v2) = points[^1];
        if (tool == AnnotTool.FormField)
        {
            SetTool(AnnotTool.None);
            AddDrawnField(page, u1, v1, u2, v2);
            return;
        }
        if (tool == AnnotTool.Redact)
        {
            doc.AddRedaction(page, u1, v1, u2, v2);
            StatusText.Text = L.F($"{doc.RedactionCount} zona(s) marcada(s). Siga marcando o aplique con Proteger → Aplicar ocultación.");
            return;
        }
        Func<Task> action = tool switch
        {
            AnnotTool.Ink => () => doc.AddInkAsync(page, points, rgb, StrokeWidth),
            AnnotTool.Rectangle => () => doc.AddShapeAsync(page, ShapeKind.Rectangle, u1, v1, u2, v2, rgb, StrokeWidth),
            AnnotTool.Ellipse => () => doc.AddShapeAsync(page, ShapeKind.Ellipse, u1, v1, u2, v2, rgb, StrokeWidth),
            AnnotTool.Arrow => () => doc.AddShapeAsync(page, ShapeKind.Arrow, u1, v1, u2, v2, rgb, StrokeWidth),
            _ => () => doc.AddShapeAsync(page, ShapeKind.Line, u1, v1, u2, v2, rgb, StrokeWidth),
        };
        _ = RunAnnotationAsync(action, tool == AnnotTool.Ink ? L.T("Trazo añadido.") : L.T("Forma añadida."));
    }

    // ---------------------------------------------------------------- Mover y ajustar comentarios

    private Border? _moveBorder;
    private PageViewModel? _movePage;
    private DocumentViewModel? _moveDoc;
    private AnnotationInfo? _moveInfo;
    private Rect _moveOriginal;
    private Point _moveStart;
    private bool _moveResize;
    private System.Windows.Shapes.Rectangle? _movePreview;

    private static bool IsMovableSubtype(int subtype) => subtype is 1 or 3 or 5 or 6 or 13 or 15;

    /// <summary>Comentario movible bajo el punto (el de más arriba). Solo sin giro de vista y sin herramienta activa.</summary>
    private AnnotationInfo? MovableAt(DocumentViewModel doc, PageViewModel page, Border border, Point at, out bool corner)
    {
        corner = false;
        if (_tool != AnnotTool.None || doc.Rotation % 4 != 0 || border.ActualWidth <= 0) return null;
        if (doc.PageAnnotations(page) is not { } annots) return null;
        double w = border.ActualWidth, h = border.ActualHeight;
        var hidden = doc.HiddenNotes(annots);
        for (int i = annots.Length - 1; i >= 0; i--)
        {
            var a = annots[i];
            if (!IsMovableSubtype(a.Subtype) || !IsShown(a) || hidden.Contains(a.Index)) continue;
            var r = new Rect(a.Bounds.X * w, a.Bounds.Y * h, a.Bounds.Width * w, a.Bounds.Height * h);
            if (!r.Contains(at)) continue;
            corner = a.Subtype != 1 && (r.BottomRight - at).Length <= Math.Max(10, Math.Min(r.Width, r.Height) / 4);
            return a;
        }
        return null;
    }

    private void MoveStart(DocumentViewModel doc, PageViewModel page, Border border, AnnotationInfo info, Point at, bool resize)
    {
        if (border.Child is not Panel) return;
        FocusTheDocument(); // que Ctrl+Z sea del documento, y no de la casilla donde se escribió antes
        // Una nota siempre se puede abrir para leerla, aunque no se pueda mover.
        _moveAllowed = doc.CanAnnotate && !info.IsLocked && doc.Rotation % 4 == 0;
        if (!_moveAllowed && info.Subtype != 1)
        {
            StatusText.Text = doc.CanAnnotate ? L.T("Su autor bloqueó este comentario: se puede leer, pero no cambiar.")
                : L.T("El autor de este PDF no permite modificar comentarios.");
            return;
        }
        double w = border.ActualWidth, h = border.ActualHeight;
        _moveOriginal = new Rect(info.Bounds.X * w, info.Bounds.Y * h, info.Bounds.Width * w, info.Bounds.Height * h);
        _moveBorder = border;
        _movePage = page;
        _moveDoc = doc;
        _moveInfo = info;
        _moveStart = at;
        _moveResize = resize;
        border.CaptureMouse();
    }

    // Se empezó a arrastrar de verdad: un clic con un temblor de la mano no mueve nada.
    private bool _moveDragging;
    private bool _moveAllowed;

    private void MoveBegin()
    {
        if (_moveBorder?.Child is not Panel panel) return;
        _moveDragging = true;
        _movePreview = new System.Windows.Shapes.Rectangle
        {
            Stroke = SystemColors.HighlightBrush,
            StrokeThickness = 1.5,
            StrokeDashArray = [4, 3],
            Fill = new SolidColorBrush(Color.FromArgb(0x22, 0x00, 0x78, 0xD4)),
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        panel.Children.Add(_movePreview);
        SetPreviewRect(_moveOriginal);
        StatusText.Text = _moveResize ? L.T("Arrastre para cambiar el tamaño.") : L.T("Arrastre para mover. Suelte para dejarlo ahí.");
    }

    private void SetPreviewRect(Rect r)
    {
        if (_movePreview is null) return;
        _movePreview.Margin = new Thickness(r.X, r.Y, 0, 0);
        _movePreview.Width = Math.Max(1, r.Width);
        _movePreview.Height = Math.Max(1, r.Height);
    }

    private Rect MoveTarget(Point at)
    {
        if (_moveBorder is null || _moveInfo is null) return _moveOriginal;
        double bw = _moveBorder.ActualWidth, bh = _moveBorder.ActualHeight;
        var d = at - _moveStart;
        Rect r;
        if (_moveResize)
        {
            double w = Math.Max(12, _moveOriginal.Width + d.X), h = Math.Max(8, _moveOriginal.Height + d.Y);
            if (_moveInfo.Subtype is 3 or 13 or 15) h = w * _moveOriginal.Height / Math.Max(1, _moveOriginal.Width); // firma, sello, dibujo: sin deformar
            r = new Rect(_moveOriginal.X, _moveOriginal.Y, Math.Min(w, bw - _moveOriginal.X), Math.Min(h, bh - _moveOriginal.Y));
        }
        else
        {
            double x = Math.Clamp(_moveOriginal.X + d.X, 0, Math.Max(0, bw - _moveOriginal.Width));
            double y = Math.Clamp(_moveOriginal.Y + d.Y, 0, Math.Max(0, bh - _moveOriginal.Height));
            r = new Rect(x, y, _moveOriginal.Width, _moveOriginal.Height);
        }
        return r;
    }

    private void MoveDrag(Point at)
    {
        if (!_moveDragging)
        {
            var d = at - _moveStart;
            double step = Math.Max(4, SystemParameters.MinimumHorizontalDragDistance); // hay equipos que tienen 1: cualquier temblor movería la nota
            if (!_moveAllowed || (Math.Abs(d.X) < step && Math.Abs(d.Y) < step)) return;
            MoveBegin();
        }
        SetPreviewRect(MoveTarget(at));
    }

    private void MoveEnd(Point at)
    {
        if (_moveBorder is not { } border || _moveDoc is not { } doc || _movePage is not { } page || _moveInfo is not { } info) return;
        var target = MoveTarget(at);
        bool changed = _moveDragging;
        _moveDragging = false;
        if (_movePreview is { Parent: Panel panel }) panel.Children.Remove(_movePreview);
        border.ReleaseMouseCapture();
        _movePreview = null;
        _moveBorder = null;
        _moveDoc = null;
        _movePage = null;
        _moveInfo = null;
        if (!changed && info.Subtype == 1)
        {
            _ = OpenNoteAsync(doc, info);
            return;
        }
        if (!changed)
        {
            StatusText.Text = L.T("Arrastre el comentario para moverlo; desde la esquina inferior derecha, para cambiar su tamaño.");
            return;
        }
        double bw = border.ActualWidth, bh = border.ActualHeight;
        _ = RunAnnotationAsync(() => doc.MoveAnnotationAsync(page, info, target.Left / bw, target.Top / bh, target.Right / bw, target.Bottom / bh),
            _moveResize ? L.T("Tamaño ajustado.") : L.T("Comentario movido."));
    }

    /// <summary>Pone la firma en el recuadro arrastrado o, si fue un clic, centrada en el punto con el ancho elegido.</summary>
    private void PlaceSignature(DocumentViewModel doc, PageViewModel page, Border border, Point a, Point b)
    {
        if (_signature is not { } choice) return;
        SetTool(AnnotTool.None);
        double bw = border.ActualWidth, bh = border.ActualHeight;
        bool odd = ((doc.Rotation % 4) + 4) % 2 == 1;
        double ptPerPx = (odd ? page.HeightPt : page.WidthPt) / bw;
        double x1 = Math.Min(a.X, b.X), y1 = Math.Min(a.Y, b.Y), x2 = Math.Max(a.X, b.X), y2 = Math.Max(a.Y, b.Y);
        if (x2 - x1 < 8)
        {
            double w = choice.WidthCm / 2.54 * 72 / ptPerPx, h = w / choice.Signature.Aspect;
            x1 = a.X - w / 2; y1 = a.Y - h / 2; x2 = x1 + w; y2 = y1 + h;
        }
        // Dentro de la página.
        double dx = Math.Max(0, -x1) - Math.Max(0, x2 - bw), dy = Math.Max(0, -y1) - Math.Max(0, y2 - bh);
        x1 += dx; x2 += dx; y1 += dy; y2 += dy;
        x1 = Math.Max(0, x1); y1 = Math.Max(0, y1); x2 = Math.Min(bw, x2); y2 = Math.Min(bh, y2);
        if (x2 - x1 < 4 || y2 - y1 < 2) return;
        float stroke = (float)Math.Clamp((x2 - x1) * ptPerPx / 110, 0.6, 6);
        _ = RunAnnotationAsync(() => doc.AddSignatureAsync(page, x1 / bw, y1 / bh, x2 / bw, y2 / bh, choice.Signature.Strokes, choice.Rgb, stroke),
            L.T("Firma añadida."));
    }

    private void CancelDrawing()
    {
        if (_drawPreview is { Parent: Panel panel }) panel.Children.Remove(_drawPreview);
        _drawBorder?.ReleaseMouseCapture();
        _drawPreview = null;
        _drawBorder = null;
        _drawPage = null;
        _drawDoc = null;
        _drawPoints.Clear();
    }

    private async Task RunAnnotationAsync(Func<Task> action, string done)
    {
        try
        {
            await action();
            StatusText.Text = done + L.T(" Ctrl+Z para deshacer, Ctrl+S para guardar.");
        }
        catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.InvalidRequest)
        {
            StatusText.Text = ex.Message;
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException)
        {
            ErrorDialog.Show(this, L.T("No se pudo añadir el comentario."), ex);
        }
    }

    // ---------------------------------------------------------------- Formularios

    private void FormTab_Selected(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is TabItem && Current is { IsLoaded: true } doc) _ = doc.LoadFormFieldsAsync();
    }

    private void FormField_Locate(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FormFieldEntry entry) JumpTo(entry.Info.PageIndex + 1, entry.Info.Bounds.Y);
    }

    /// <summary>
    /// Teclado en el panel del formulario: Enter aplica y pasa al campo siguiente, Mayús+Enter al anterior,
    /// y Ctrl+Enter agrega una línea en los campos de varias líneas.
    /// </summary>
    private void FormItem_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not FrameworkElement { DataContext: FormFieldEntry entry } item) return;
        if (e.OriginalSource is ComboBox { IsDropDownOpen: true }) return; // Enter elige la opción de la lista abierta
        var mods = Keyboard.Modifiers;
        if (e.OriginalSource is TextBox box)
        {
            if ((mods & ModifierKeys.Control) != 0)
            {
                if (entry.IsMultiline && !box.IsReadOnly)
                {
                    int caret = box.CaretIndex;
                    box.SelectedText = Environment.NewLine;
                    box.CaretIndex = caret + Environment.NewLine.Length;
                    box.SelectionLength = 0;
                }
                e.Handled = true;
                return;
            }
            _ = CommitFormAsync(entry, FormFieldAction.SetText);
        }
        e.Handled = true;
        FocusSiblingField(item, entry, (mods & ModifierKeys.Shift) != 0 ? -1 : 1);
    }

    /// <summary>Pasa el foco al campo siguiente (o anterior) de la lista y muestra ese campo en la página.</summary>
    private void FocusSiblingField(DependencyObject from, FormFieldEntry entry, int step)
    {
        var list = FindAncestor<ListBox>(from);
        if (list is null || Current is not { } doc) return;
        int index = doc.FormFields.IndexOf(entry);
        for (int i = index + step; i >= 0 && i < doc.FormFields.Count; i += step)
        {
            var next = doc.FormFields[i];
            if (!next.IsEditable) continue;
            list.ScrollIntoView(next);
            list.UpdateLayout();
            if (list.ItemContainerGenerator.ContainerFromItem(next) is not ListBoxItem container) return;
            var editor = FindVisibleEditor(container);
            if (editor is null) continue;
            editor.Focus();
            if (editor is TextBox t) t.SelectAll();
            GoToPage(next.Info.PageIndex + 1, next.Info.Bounds.Y);
            return;
        }
        StatusText.Text = step > 0 ? L.T("Último campo del formulario. Ctrl+S para guardar.") : L.T("Primer campo del formulario.");
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null and not T) d = VisualTreeHelper.GetParent(d);
        return d as T;
    }

    private static Control? FindVisibleEditor(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBox or CheckBox or ComboBox && child is Control { IsVisible: true, IsEnabled: true } c) return c;
            if (FindVisibleEditor(child) is { } found) return found;
        }
        return null;
    }

    private void FormText_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox { DataContext: FormFieldEntry entry }) _ = CommitFormAsync(entry, FormFieldAction.SetText);
    }

    private void FormCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: FormFieldEntry entry }) _ = CommitFormAsync(entry, FormFieldAction.SetChecked);
    }

    private void FormChoice_Closed(object? sender, EventArgs e)
    {
        if (sender is ComboBox { DataContext: FormFieldEntry entry } && entry.SelectedIndex >= 0)
        {
            _ = CommitFormAsync(entry, FormFieldAction.SelectOption);
        }
    }

    private async Task CommitFormAsync(FormFieldEntry entry, FormFieldAction action)
    {
        if (Current is not { IsLoaded: true } doc || !entry.IsEditable) return;
        if (action == FormFieldAction.SetText && entry.Text == entry.Info.Value) return; // sin cambios
        if (!doc.CanFillForms)
        {
            // Un aviso visible: en la barra de estado pasaba inadvertido.
            MessageBox.Show(this, L.T("El autor de este PDF no permite rellenar el formulario (permiso «rellenar formularios» desactivado al protegerlo)."),
                L.T("Formulario"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            await doc.SetFormFieldAsync(entry, action);
            StatusText.Text = L.F($"Campo «{entry.Label}» actualizado. Ctrl+S para guardar.");
        }
        catch (EngineErrorException ex) when (ex.Code is WorkerErrorCode.InvalidRequest or WorkerErrorCode.AssemblyNotAllowed)
        {
            StatusText.Text = ex.Message;
            MessageBox.Show(this, $"«{entry.Label}»: {ex.Message}", L.T("Formulario"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException)
        {
            ErrorDialog.Show(this, L.T("No se pudo cambiar el campo."), ex);
        }
    }

    // ---------------------------------------------------------------- Ocultación permanente (redacción)

    private DocumentViewModel? RedactableDocument()
    {
        if (Current is not { IsLoaded: true, Client: not null } doc || _organizing) return null;
        return doc;
    }

    private void RedactTool_Click(object sender, RoutedEventArgs e)
    {
        if (RedactableDocument() is null) return;
        SetTool(_tool == AnnotTool.Redact ? AnnotTool.None : AnnotTool.Redact);
    }

    private void RedactSelection_Click(object sender, RoutedEventArgs e)
    {
        if (RedactableDocument() is not { } doc) return;
        int added = doc.AddRedactionFromSelection();
        StatusText.Text = added > 0
            ? L.F($"Texto marcado para ocultar ({doc.RedactionCount} zona(s) en total). Aplique con Proteger → Aplicar ocultación.")
            : L.T("Primero seleccione el texto que quiere ocultar (arrastrando sobre él).");
    }

    private void RedactUndo_Click(object sender, RoutedEventArgs e)
    {
        if (RedactableDocument() is not { } doc) return;
        StatusText.Text = doc.UndoLastRedaction() ? L.F($"Marca quitada. Quedan {doc.RedactionCount}.") : L.T("No hay marcas para quitar.");
    }

    private void RedactClear_Click(object sender, RoutedEventArgs e)
    {
        if (RedactableDocument() is not { } doc) return;
        doc.ClearRedactions();
        StatusText.Text = L.T("Marcas de ocultación quitadas.");
    }

    private async void RedactApply_Click(object sender, RoutedEventArgs e)
    {
        if (RedactableDocument() is not { } doc || !await ReadyToSaveAsync(doc) || doc.Client is not { } client) return;
        if (_tool == AnnotTool.Redact) SetTool(AnnotTool.None);
        if (doc.RedactionCount == 0)
        {
            MessageBox.Show(this, L.T("No hay zonas marcadas. Use «Marcar zonas» o «Marcar texto» primero."),
                L.T("Ocultar información"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var request = doc.BuildRedactRequest();
        int pages = request.Areas.Select(a => a.PageIndex).Distinct().Count();
        string text =
            L.F($"Se ocultarán {request.Areas.Length} zona(s) en {pages} página(s) y se guardará una copia nueva; el original no cambia.\n\n" +
            $"Para que no quede nada recuperable, cada página con zonas marcadas se convierte en imagen: en esas páginas el texto " +
            $"ya no se podrá seleccionar ni buscar, y sus comentarios y campos quedan fijos en la imagen. Si alguna de esas páginas " +
            $"tenía campos de formulario, el resto del formulario también queda fijo (no rellenable).\n\n" +
            $"También se quitan la información del documento (título, autor…), los metadatos XMP y la estructura de accesibilidad, " +
            $"que podrían repetir lo ocultado. Al terminar, THOR busca el texto ocultado en el resto de la copia y le avisa si aparece.\n\n") +
            (doc.IsSigned ? L.T("⚠ El documento tiene firma digital: en la copia la firma dejará de ser válida.\n\n") : "") +
            L.T("¿Continuar?");
        if (MessageBox.Show(this, text, L.T("Ocultar información de forma permanente"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }
        if (AskTarget(doc, L.T(" - oculto"), L.T("Guardar la copia con la información oculta como")) is not { } target) return;
        await RunFileJobAsync(() => client.RedactAsync(request, CancellationToken.None), target, L.T("Información ocultada"), doc, unlockOwner: true);
        if (File.Exists(target)) doc.ClearRedactions();
    }

    // ---------------------------------------------------------------- Formularios sobre la página

    private FrameworkElement? _fieldEditor;
    private Panel? _fieldEditorPanel;
    private Border? _fieldEditorBorder;
    private FormFieldEntry? _fieldEditorEntry;
    private PageViewModel? _fieldEditorPage;
    private DocumentViewModel? _fieldEditorDoc;
    private string? _fieldEditorOriginal;

    /// <summary>Campo editable bajo el puntero (con la vista sin girar; si no, se usa el panel Formulario).</summary>
    private static (FormFieldEntry Entry, int Widget)? FieldAt(DocumentViewModel doc, PageViewModel page, Border border, Point at)
    {
        if (doc.FormKind != FormKind.AcroForm || doc.Rotation % 4 != 0 || border.ActualWidth <= 0 || border.ActualHeight <= 0) return null;
        doc.EnsureFormFields();
        var hit = doc.FormFieldAt(page.Index, at.X / border.ActualWidth, at.Y / border.ActualHeight);
        return hit is { Entry: { IsEditable: true } entry } h && (entry.IsText || entry.IsCheck || entry.IsChoice) ? h : null;
    }

    private bool IsInFieldEditor(object source)
    {
        if (_fieldEditor is null) return false;
        for (var d = source as DependencyObject; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d == _fieldEditor) return true;
        }
        return false;
    }

    /// <summary>
    /// Clic en un campo de la página: las casillas y botones de opción cambian al momento; los campos de texto y las
    /// listas muestran un editor encima del propio campo. Se aplica con Enter (o al salir); Tab pasa al siguiente.
    /// </summary>
    private void ActivateField(DocumentViewModel doc, PageViewModel page, Border border, FormFieldEntry entry, int widget)
    {
        if (!doc.CanFillForms)
        {
            MessageBox.Show(this, L.T("El autor de este PDF no permite rellenar el formulario (permiso «rellenar formularios» desactivado al protegerlo)."),
                L.T("Formulario"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (entry.IsCheck)
        {
            entry.Checked = !entry.Checked;
            _ = CommitFormAsync(entry, FormFieldAction.SetChecked);
            return;
        }
        if (entry.Info.Type == FormFieldType.RadioButton)
        {
            if (entry.SelectedIndex == widget) return;
            entry.SelectedIndex = widget;
            _ = CommitFormAsync(entry, FormFieldAction.SelectOption);
            return;
        }
        if (border.Child is not Panel panel) return;

        var b = entry.Widgets[widget].Bounds;
        double w = border.ActualWidth, h = border.ActualHeight;
        var rect = new Rect(b.X * w, b.Y * h, Math.Max(24, b.Width * w), Math.Max(16, b.Height * h));
        FrameworkElement editor;
        if (entry.IsText)
        {
            var box = new TextBox
            {
                Text = entry.Text,
                AcceptsReturn = false,
                TextWrapping = entry.IsMultiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalScrollBarVisibility = entry.IsMultiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
                VerticalContentAlignment = entry.IsMultiline ? VerticalAlignment.Top : VerticalAlignment.Center,
                FontSize = Math.Clamp((entry.IsMultiline ? Math.Min(rect.Height, 40) : rect.Height) * 0.55, 9, 28),
                Padding = new Thickness(2, 0, 2, 0),
                MinHeight = 0,
            };
            box.PreviewKeyDown += FieldEditor_PreviewKeyDown;
            box.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(() => { if (_fieldEditor == box) CloseFieldEditor(commit: true); });
            editor = box;
            _fieldEditorOriginal = entry.Text;
        }
        else
        {
            var combo = new ComboBox { ItemsSource = entry.Options, SelectedIndex = entry.SelectedIndex, MinHeight = 0 };
            combo.DropDownClosed += (_, _) => Dispatcher.BeginInvoke(() => { if (_fieldEditor == combo) CloseFieldEditor(commit: true); });
            combo.PreviewKeyDown += FieldEditor_PreviewKeyDown;
            editor = combo;
            _fieldEditorOriginal = null;
        }
        editor.HorizontalAlignment = HorizontalAlignment.Left;
        editor.VerticalAlignment = VerticalAlignment.Top;
        editor.Margin = new Thickness(rect.X, rect.Y, 0, 0);
        editor.Width = rect.Width;
        editor.Height = rect.Height;
        System.Windows.Automation.AutomationProperties.SetName(editor, entry.AccessibleName);
        panel.Children.Add(editor);
        _fieldEditor = editor;
        _fieldEditorPanel = panel;
        _fieldEditorBorder = border;
        _fieldEditorEntry = entry;
        _fieldEditorPage = page;
        _fieldEditorDoc = doc;
        border.SizeChanged += FieldEditorBorder_SizeChanged; // con zoom el editor quedaría desplazado: se aplica y cierra
        editor.Focus();
        if (editor is TextBox t) t.SelectAll();
        else if (editor is ComboBox c) c.IsDropDownOpen = true;
        StatusText.Text = entry.IsText
            ? L.F($"«{entry.Label}»: Enter para aplicar, Tab para el siguiente campo, Esc para cancelar.")
            : L.F($"«{entry.Label}»: elija una opción.");
    }

    private void FieldEditorBorder_SizeChanged(object sender, SizeChangedEventArgs e) => CloseFieldEditor(commit: true);

    private void FieldEditor_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_fieldEditorEntry is not { } entry) return;
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                CloseFieldEditor(commit: false);
                break;
            case Key.Enter when sender is TextBox box && entry.IsMultiline && (Keyboard.Modifiers & ModifierKeys.Control) != 0:
                // Igual que en el panel: Ctrl+Enter agrega una línea.
                e.Handled = true;
                int caret = box.CaretIndex;
                box.SelectedText = Environment.NewLine;
                box.CaretIndex = caret + Environment.NewLine.Length;
                box.SelectionLength = 0;
                break;
            case Key.Enter when sender is TextBox:
                e.Handled = true;
                CloseFieldEditor(commit: true);
                break;
            case Key.Tab:
                e.Handled = true;
                var (doc, page, border) = (_fieldEditorDoc, _fieldEditorPage, _fieldEditorBorder);
                CloseFieldEditor(commit: true);
                if (doc is not null && page is not null && border is not null) OpenSiblingField(doc, entry, (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1);
                break;
        }
    }

    /// <summary>Abre el editor del campo de texto o lista siguiente (o anterior) de la misma página visible.</summary>
    private void OpenSiblingField(DocumentViewModel doc, FormFieldEntry from, int step)
    {
        int index = doc.FormFields.IndexOf(from);
        for (int i = index + step; i >= 0 && i < doc.FormFields.Count; i += step)
        {
            var next = doc.FormFields[i];
            if (!next.IsEditable || !(next.IsText || next.Info.Type is FormFieldType.ComboBox or FormFieldType.ListBox)) continue;
            int pageIndex = next.Info.PageIndex;
            if (pageIndex >= doc.Pages.Count) return;
            GoToPage(pageIndex + 1, next.Info.Bounds.Y);
            // La página puede necesitar dibujarse primero: se abre cuando su borde ya está en pantalla.
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
            {
                if (FindPageBorder(doc.Pages[pageIndex]) is { } border) ActivateField(doc, doc.Pages[pageIndex], border, next, 0);
            });
            return;
        }
        StatusText.Text = step > 0 ? L.T("Último campo del formulario. Ctrl+S para guardar.") : L.T("Primer campo del formulario.");
    }

    private Border? FindPageBorder(PageViewModel page)
    {
        if (GetPagesHost() is not DependencyObject host) return null;
        var stack = new Stack<DependencyObject>();
        stack.Push(host);
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            if (d is Border { DataContext: PageViewModel p } b && p == page && b.IsVisible) return b;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) stack.Push(VisualTreeHelper.GetChild(d, i));
        }
        return null;
    }

    private void CloseFieldEditor(bool commit)
    {
        if (_fieldEditor is not { } editor || _fieldEditorEntry is not { } entry) return;
        _fieldEditor = null;
        if (_fieldEditorBorder is { } border) border.SizeChanged -= FieldEditorBorder_SizeChanged;
        _fieldEditorPanel?.Children.Remove(editor);
        if (commit)
        {
            if (editor is TextBox box && box.Text != _fieldEditorOriginal)
            {
                entry.Text = box.Text;
                _ = CommitFormAsync(entry, FormFieldAction.SetText);
            }
            else if (editor is ComboBox combo && combo.SelectedIndex >= 0 && combo.SelectedIndex != entry.SelectedIndex)
            {
                entry.SelectedIndex = combo.SelectedIndex;
                _ = CommitFormAsync(entry, FormFieldAction.SelectOption);
            }
        }
        _fieldEditorPanel = null;
        _fieldEditorBorder = null;
        _fieldEditorEntry = null;
        _fieldEditorPage = null;
        _fieldEditorDoc = null;
        GetPagesHost()?.Focus();
    }

    private DocumentViewModel? AnnotatableDocument()
    {
        if (Current is not { IsLoaded: true, Client: not null } doc) return null;
        if (!doc.CanAnnotate)
        {
            MessageBox.Show(this, L.F($"El autor de «{doc.Title}» no permite añadir comentarios. Puede leerlo, buscar e imprimir normalmente."),
                L.T("Documento protegido"), MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
        return doc;
    }

    private void Markup_CanExecute(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = Current is { IsLoaded: true, HasMarkableSelection: true };

    private void Markup_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        var kind = e.Command == AppCommands.Underline ? MarkupKind.Underline
            : e.Command == AppCommands.StrikeOut ? MarkupKind.StrikeOut
            : _annotColor == NoColor ? MarkupKind.EraseHighlight
            : MarkupKind.Highlight;
        _ = MarkupAsync(kind);
    }

    private async Task MarkupAsync(MarkupKind kind)
    {
        if (AnnotatableDocument() is not { } doc) return;
        if (!doc.HasMarkableSelection)
        {
            StatusText.Text = L.T("Primero seleccione texto arrastrando sobre la página.");
            return;
        }
        ShowComments(); // lo que se agregue se tiene que ver
        uint rgb = _annotColor;
        if (rgb == NoColor) kind = MarkupKind.EraseHighlight; // transparente: quita resaltado, subrayado o tachado
        if (kind == MarkupKind.StrikeOut && rgb == 0xFFE600) rgb = 0xE0322D; // tachado amarillo casi no se ve
        if (kind == MarkupKind.EraseHighlight) rgb = 0;
        if (kind == MarkupKind.Highlight && rgb == 0x000000)
        {
            // Un resaltado negro parece tapar el texto, pero el texto sigue ahí (se puede copiar y buscar).
            MessageBox.Show(this,
                L.T("El resaltado negro taparía el texto a la vista, pero no lo borra: cualquiera podría copiarlo o buscarlo.\n\n" +
                "Para ocultar información de verdad, use Proteger → Marcar zonas. " +
                "El negro sí sirve para subrayar, tachar, dibujar, formas y sellos."),
                L.T("Resaltado negro"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        await RunAnnotationAsync(() => doc.AddMarkupAsync(kind, rgb), kind switch
        {
            MarkupKind.Underline => L.T("Texto subrayado."),
            MarkupKind.StrikeOut => L.T("Texto tachado."),
            MarkupKind.EraseHighlight => L.T("Marcado quitado de la zona."),
            _ => L.T("Texto resaltado."),
        });
    }

    private void StickyNote_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (AnnotatableDocument() is null) return;
        SetTool(_tool == AnnotTool.Note ? AnnotTool.None : AnnotTool.Note);
    }

    private async Task EditFreeTextAsync(DocumentViewModel doc, PageViewModel page, AnnotationInfo info)
    {
        if (!doc.CanAnnotate)
        {
            StatusText.Text = L.T("El autor de este PDF no permite modificar comentarios.");
            return;
        }
        if (info.IsLocked || info.IsTextLocked)
        {
            StatusText.Text = L.T("El autor de este comentario lo bloqueó: no se puede cambiar.");
            return;
        }
        if (info.Incomplete || info.Contents.Length > Limits.MaxFreeTextChars)
        {
            StatusText.Text = L.T("Este cuadro es demasiado largo para cambiarlo aquí sin perder una parte.");
            return;
        }
        if (FreeTextDialog.Edit(this, info) is not { } choice) return;
        FocusTheDocument();
        if (choice.Text == info.Contents.TrimEnd() && choice.FontSize == info.FontSize && choice.Rgb == (uint)info.Rgb)
        {
            StatusText.Text = L.T("Sin cambios en el cuadro de texto.");
            return;
        }
        try
        {
            await doc.EditFreeTextAsync(page, info, choice.Text, choice.FontSize, choice.Rgb);
            StatusText.Text = L.T("Texto cambiado. Ctrl+Z lo deshace, Ctrl+S guarda.");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException or OperationCanceledException or InvalidOperationException)
        {
            ErrorDialog.Show(this, L.T("No se pudo cambiar el texto."), ex);
        }
    }

    private async Task PlaceFreeTextAsync(DocumentViewModel doc, PageViewModel page, double u, double v)
    {
        if (FreeTextDialog.Ask(this) is not { } choice) return;
        try
        {
            await doc.AddFreeTextAsync(page, u, v, choice.Text, choice.FontSize, choice.Rgb);
            StatusText.Text = L.T("Texto añadido. Arrástrelo para moverlo, doble clic para cambiar el texto; Ctrl+Z deshace, Ctrl+S guarda.");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException)
        {
            ErrorDialog.Show(this, L.T("No se pudo añadir el texto."), ex);
        }
    }

    private async Task PlaceNoteAsync(DocumentViewModel doc, PageViewModel page, double u, double v)
    {
        if (NoteDialog.Ask(this) is not { } text) return;
        try
        {
            await doc.AddNoteAsync(page, u, v, text, _annotColor == NoColor ? 0xFFE600 : _annotColor);
            StatusText.Text = L.T("Nota añadida. Ctrl+Z para deshacer, Ctrl+S para guardar.");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException)
        {
            ErrorDialog.Show(this, L.T("No se pudo añadir la nota."), ex);
        }
    }

    private void UndoAnnotation_CanExecute(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = MayUndo;

    private async void UndoAnnotation_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (NotePending) return; // se está escribiendo: Ctrl+Z es del cuadro
        if (MayUndo && Current is { } doc) await InTurnAsync(doc, undo: true);
    }

    // Lo que todavía se está deshaciendo o rehaciendo.
    private Task _history = Task.CompletedTask;
    private int _historyWaiting;

    private bool MayUndo => Current is { } doc && (doc.CanUndo || doc.IsChanging || _historyWaiting > 0);
    private bool MayRedo => Current is { } doc && (doc.CanRedo || doc.IsChanging || _historyWaiting > 0);

    /// <summary>
    /// Deshace o rehace de a uno, en el orden en que se pidió. Con una página pesada el motor puede tardar segundos en responder: antes, pulsar Ctrl+Z otra vez mientras tanto
    /// pedía deshacer lo mismo dos veces, y eso borraba lo que se podía rehacer; y pulsar Ctrl+Y no hacía nada. Lo que se mira para decidir es cómo queda el documento al llegar el turno.
    /// </summary>
    private Task InTurnAsync(DocumentViewModel doc, bool undo)
    {
        var before = _history;
        return _history = RunAsync();

        async Task RunAsync()
        {
            _historyWaiting++;
            try
            {
                if (!before.IsCompleted || doc.IsChanging || doc.IsDrawing) StatusText.Text = undo ? L.T("Deshaciendo…") : L.T("Rehaciendo…"); // que se note que se recibió
                try { await before; } catch (Exception) when (before.IsFaulted || before.IsCanceled) { } // ese error ya lo recibió quien lo pidió
                await doc.ChangesDoneAsync();
                if (Current != doc) return;
                if (undo ? !doc.CanUndo : !doc.CanRedo) StatusText.Text = undo ? L.T("No hay cambios para deshacer.") : L.T("No hay nada que rehacer.");
                else await (undo ? UndoLastAsync(doc) : RedoLastAsync(doc));
            }
            finally
            {
                _historyWaiting--;
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>Deshace lo último que se hizo en el documento, sea un comentario o un cambio en la página.</summary>
    private async Task UndoLastAsync(DocumentViewModel doc)
    {
        bool noteOpen = NoteOpen;
        if (doc.CanUndoTextEdit)
        {
            await UndoTextEditAsync(doc);
            return;
        }
        try
        {
            await doc.UndoAnnotationAsync();
            StatusText.Text = L.T("Comentario deshecho.");
            if (noteOpen) await ReloadNoteAsync(); // la tarjeta muestra cómo quedó, o se cierra si ya no existe
        }
        catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.InvalidRequest)
        {
            StatusText.Text = L.T("No hay cambios para deshacer.");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException)
        {
            ErrorDialog.Show(this, L.T("No se pudo deshacer el comentario."), ex);
        }
    }

    private void Redo_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = MayRedo;

    private async void Redo_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (!NotePending && MayRedo && Current is { } doc) await InTurnAsync(doc, undo: false);
    }

    /// <summary>Vuelve a hacer lo último que se deshizo: un comentario, un texto o una imagen.</summary>
    private async Task RedoLastAsync(DocumentViewModel doc)
    {
        if (ParagraphPending)
        {
            StatusText.Text = L.T("Termine primero de editar el párrafo: Ctrl+Enter para aplicar o Esc para cancelar.");
            return;
        }
        if (_editingBlock is not null) CancelTextEdit();
        bool noteOpen = NoteOpen;
        try
        {
            var redone = await doc.RedoAsync();
            StatusText.Text = L.T("Cambio rehecho. Ctrl+Z para deshacer, Ctrl+S para guardar.");
            if (redone == EditKind.Page) await ReloadPageMarksAsync(doc);
            if (noteOpen) await ReloadNoteAsync();
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException)
        {
            StatusText.Text = ex.Message;
        }
    }

    private async void SaveAnnotated_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Current is { IsLoaded: true } doc && await ReadyToSaveAsync(doc)) await SaveAnnotatedAsync(doc);
    }

    /// <summary>Guarda el documento con sus comentarios en el archivo que elija el usuario. Devuelve true si se guardó.</summary>
    private async Task<bool> SaveAnnotatedAsync(DocumentViewModel doc)
    {
        // Con el motor detenido no se puede guardar: antes se recuperan los cambios en uno nuevo.
        if (doc.EngineStopped && !await ReopenDocumentAsync(doc)) return false;
        return AskTarget(doc, L.T(" - comentado"), L.T("Guardar con comentarios")) is { } target && await SaveToAsync(doc, target) is not null;
    }

    private async void Sanitize_Click(object sender, RoutedEventArgs e)
    {
        if (OrganizableDocument() is not { } doc || !await ReadyToSaveAsync(doc) || doc.Client is not { } client) return;
        _organizing = true;
        try
        {
            var report = await WorkAsync(L.T("Limpiar"), L.T("buscando datos ocultos…"), (_, _) => client.InspectHiddenAsync(CancellationToken.None), canCancel: false);
            StatusText.Text = L.T("Listo.");
            if (SanitizeDialog.Ask(this, doc.Title, report) is not { } options) return;
            if (AskTarget(doc, L.T(" - limpio"), L.T("Guardar el documento limpio como")) is not { } target) return;
            var result = await WorkAsync(L.T("Limpiar"), L.T("limpiando y verificando el resultado…"), async (_, _) =>
            {
                var made = await client.SanitizeAsync(options, CancellationToken.None);
                await WriteAtomicAsync(target, made.Pdf, client, doc);
                return made;
            }, canCancel: false);
            bool verified = result.Verification == Verification.Complete;
            StatusText.Text = verified ? L.F($"Documento limpio guardado: {target}") : UnverifiedStatus(target);
            if (ReportWindow.Show(this, verified ? L.T("Limpieza terminada") : L.T("Revise la copia"), target, result)) _ = OpenFileAsync(target);
        }
        catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.AssemblyNotAllowed)
        {
            ShowAssemblyRestricted(this, doc.Title);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            StatusText.Text = L.T("No se pudo limpiar el documento.");
            ErrorDialog.Show(this, L.T("No se pudo limpiar el documento."), ex);
        }
        finally
        {
            Mouse.OverrideCursor = null;
            _organizing = false;
        }
    }

    private async void Protect_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true } doc || _organizing || !await ReadyToSaveAsync(doc) || doc.Client is not { } client) return;
        if (doc.IsSigned &&
            MessageBox.Show(this, L.T("El documento tiene firma digital. Al protegerlo se crea una copia modificada y en ella la firma dejará de ser válida " +
                "(el original no cambia).\n\n¿Continuar?"), L.T("Proteger con contraseña"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }
        if (ProtectDialog.Ask(this, doc.Title) is not { } request) return;
        if (AskTarget(doc, L.T(" - protegido"), L.T("Guardar el PDF protegido como")) is not { } target) return;
        await RunFileJobAsync(() => client.ProtectAsync(request, CancellationToken.None), target, L.T("PDF protegido guardado"), doc, unlockOwner: true);
    }

    private async void Unprotect_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true } doc || _organizing || !await ReadyToSaveAsync(doc) || doc.Client is not { } client) return;
        if (!doc.IsEncrypted)
        {
            MessageBox.Show(this, L.T("Este documento no está protegido con contraseña."), L.T("Quitar contraseña"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(this, (doc.IsSigned ? L.T("⚠ El documento tiene firma digital: en la copia la firma dejará de ser válida.\n\n") : "") +
                L.T("Se guardará una copia sin contraseña ni restricciones; el original seguirá protegido.\n\n¿Continuar?"),
                L.T("Quitar contraseña"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes) return;
        if (AskTarget(doc, L.T(" - sin contraseña"), L.T("Guardar la copia sin contraseña como")) is not { } target) return;
        await RunFileJobAsync(() => client.RemoveProtectionAsync(CancellationToken.None), target, L.T("Copia sin contraseña guardada"), doc, unlockOwner: true);
    }

    /// <summary>Ni «limpio» ni «ocultado»: la copia se guardó, pero no se pudo confirmar que no quede nada.</summary>
    private static string UnverifiedStatus(string target) => L.F($"Copia guardada sin verificación completa, revísela: {target}");

    /// <summary>Genera un PDF en el motor y lo guarda de forma atómica; muestra los errores de forma comprensible.</summary>
    private Task RunFileJobAsync(Func<Task<byte[]>> job, string target, string done, DocumentViewModel doc, bool unlockOwner = false) =>
        RunFileJobAsync(async () => new ProcessedDocument(await job(), []), target, done, doc, unlockOwner);

    /// <summary>Genera un documento en el motor y lo guarda; si trae notas (verificación), las muestra en un informe.</summary>
    private async Task RunFileJobAsync(Func<Task<ProcessedDocument>> job, string target, string done, DocumentViewModel doc, bool unlockOwner = false)
    {
        _organizing = true;
        try
        {
            Task<ProcessedDocument> Make() => WorkAsync(L.T("Crear copia"), L.T("generando y comprobando el documento…"), (_, _) => job(), canCancel: false);
            ProcessedDocument pdf;
            try
            {
                pdf = await Make();
            }
            catch (EngineErrorException ex) when (unlockOwner && doc.IsEncrypted && doc.Client is { } client && ex.Code == WorkerErrorCode.AssemblyNotAllowed)
            {
                // Documento con restricciones: se pide la contraseña de permisos y se reintenta.
                bool wrong = false;
                while (true)
                {
                    string? password = PasswordDialog.Ask(this, doc.Title, wrong, permissions: true);
                    if (password is null) return;
                    if (password.Length == 0) { wrong = true; continue; }
                    try
                    {
                        await client.UnlockOwnerAsync(password, CancellationToken.None);
                        break;
                    }
                    catch (EngineErrorException bad) when (bad.Code == WorkerErrorCode.PasswordRequired)
                    {
                        wrong = true;
                    }
                }
                pdf = await Make();
            }
            await WriteAtomicAsync(target, pdf.Pdf, doc.Client, doc);
            bool doubtful = pdf.Verification is Verification.Partial or Verification.Failed;
            StatusText.Text = doubtful ? UnverifiedStatus(target) : $"{done}: {target}";
            if (pdf.Notes.Length > 0)
            {
                if (ReportWindow.Show(this, doubtful ? L.T("Revise la copia") : done, target, pdf)) _ = OpenFileAsync(target);
            }
            else
            {
                OfferToOpen(target);
            }
        }
        catch (EngineErrorException ex) when (ex.Code is WorkerErrorCode.AssemblyNotAllowed or WorkerErrorCode.InvalidRequest)
        {
            Mouse.OverrideCursor = null;
            MessageBox.Show(this, ex.Message, doc.Title, MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Mouse.OverrideCursor = null;
            ErrorDialog.Show(this, L.T("No se pudo generar el documento."), ex);
        }
        finally
        {
            Mouse.OverrideCursor = null;
            _organizing = false;
        }
    }

    private void Batch_Click(object sender, RoutedEventArgs e)
    {
        string[] initial = Current is { FilePath: { } path } ? [path] : [];
        new BatchWindow(initial) { Owner = this }.ShowDialog();
    }

    private void OrganizerView_Executed(object sender, ExecutedRoutedEventArgs e) => OrganizerView_Click(sender, e);

    /// <summary>
    /// Guarda un PDF recién generado: se escribe aparte, se comprueba y solo entonces reemplaza al que hubiera.
    /// </summary>
    /// <param name="engine">El motor que lo generó, para que compruebe el archivo ya escrito.</param>
    /// <param name="doc">El documento abierto: si el destino es su archivo y otro programa lo cambió, no se reemplaza.</param>
    internal static async Task WriteAtomicAsync(string target, byte[] pdf, RenderClient? engine = null, DocumentViewModel? doc = null)
    {
        if (pdf.Length == 0 || !LooksLikePdf(pdf)) throw new InvalidDataException(L.T("El motor devolvió un resultado que no es un PDF."));
        await SafeFile.WriteAsync(target, async file =>
            {
                FrameIO.Reserve(file, pdf.Length); // si no cabe, se sabe antes de escribir nada
                await file.WriteAsync(pdf);
            },
            engine is null ? null : (file, length) => engine.VerifyFileAsync(file, length, CancellationToken.None),
            doc is null ? null : now => doc.IsAsKnownAsync(target, now));
        if (pdf.Length > LargeBufferBytes) AfterLargeWork?.Invoke();
    }

    /// <summary>Recibe el archivo creado en vez de preguntar si abrirlo (solo en las pruebas).</summary>
    internal Action<string>? Created { get; set; }

    private void OfferToOpen(string path, Window? owner = null)
    {
        if (Created is { } created)
        {
            created(path);
            return;
        }
        if (MessageBox.Show(owner ?? this, L.F($"Archivo guardado:\n{path}\n\n¿Desea abrirlo en una pestaña nueva?"), "THOR PDF",
                MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes) == MessageBoxResult.Yes)
        {
            _ = OpenFileAsync(path);
        }
    }

    // ---------------------------------------------------------------- Rotación, panel lateral, propiedades

    private void RotateRight_Executed(object sender, ExecutedRoutedEventArgs e) => RotateView(1);
    private void RotateLeft_Executed(object sender, ExecutedRoutedEventArgs e) => RotateView(-1);

    private void RotateView(int quarterTurns)
    {
        if (Current is not { IsLoaded: true } doc) return;
        int page = doc.CurrentPage;
        doc.Rotate(quarterTurns);
        StatusText.Text = doc.Rotation == 0 ? L.T("Vista sin girar.") : L.F($"Vista girada {doc.Rotation * 90}° (el documento no se modifica).");
        GoToPage(page);
        // En «Una página» y «Dos páginas» la página girada cambia de forma: se vuelve a encajar entera.
        if (doc.AutoFitView && doc.Mode != ViewMode.Continuous)
        {
            Dispatcher.InvokeAsync(() => FitWhole(doc), DispatcherPriority.Loaded);
        }
    }

    private void Thumb_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PageViewModel { Owner: { } doc } page } element)
        {
            if (_thumbPage.TryGetValue(element, out var previous) && previous != page) ReleaseThumb(previous);
            _thumbPage[element] = page;
            page.IsThumbRealized = true;
            doc.RequestThumbnail(page);
        }
    }

    private void Thumb_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && _thumbPage.Remove(element, out var page)) ReleaseThumb(page);
    }

    private static void ReleaseThumb(PageViewModel page)
    {
        page.IsThumbRealized = false;
        if (page.Owner is { } doc) doc.ReleaseThumb(page); else page.Thumb = null;
    }

    private void ThumbList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Si ya es la página actual, la selección solo está siguiendo al documento.
        if (sender is ListBox { SelectedItem: PageViewModel page } && page.Owner == Current && page.Number != Current?.CurrentPage) JumpTo(page.Number);
        e.Handled = true;
    }

    private void OutlineList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: OutlineEntry entry } list)
        {
            if (entry.PageIndex >= 0) JumpTo(entry.PageIndex + 1);
            else StatusText.Text = L.F($"La entrada «{entry.Title}» no apunta a una página de este documento.");
            // Permite volver a pulsar la misma entrada.
            list.SelectedItem = null;
        }
        e.Handled = true;
    }

    private async void Properties_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true, Client: { } client } doc) return;
        try
        {
            var props = await client.GetPropertiesAsync(CancellationToken.None);
            new PropertiesWindow(doc, props) { Owner = this }.ShowDialog();
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException)
        {
            StatusText.Text = ex.Message;
        }
    }

    // ---------------------------------------------------------------- Búsqueda

    private void Find_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true } doc) return;
        doc.IsSearchOpen = true;
        Dispatcher.InvokeAsync(() =>
        {
            if (FindDescendant<TextBox>(Tabs, "SearchBox") is { } box)
            {
                box.Focus();
                box.SelectAll();
            }
        }, DispatcherPriority.Loaded);
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (Current is not { IsLoaded: true } doc || sender is not TextBox box) return;
        if (e.Key == Key.Escape)
        {
            CloseSearch(doc);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            bool backwards = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            string query = box.Text.Trim();
            if (query.Length > 0 && !doc.IsCurrentSearch(query))
            {
                StatusText.Text = L.F($"Buscando «{query}»…");
                _ = doc.SearchAsync(query, () => { if (Current == doc) GoToMatch(doc.CurrentMatchLocation()); });
            }
            else
            {
                GoToMatch(doc.NavigateMatch(backwards ? -1 : 1));
            }
            e.Handled = true;
        }
    }

    private void FindNext_Executed(object sender, ExecutedRoutedEventArgs e) => GoToMatch(Current?.NavigateMatch(1));
    private void FindPrevious_Executed(object sender, ExecutedRoutedEventArgs e) => GoToMatch(Current?.NavigateMatch(-1));

    private void GoToMatch((int Page, double Top)? location)
    {
        if (location is { } l) JumpTo(l.Page + 1, Math.Max(l.Top, 0.0001), series: Current?.SearchQuery);
    }

    private void SearchStop_Click(object sender, RoutedEventArgs e) => Current?.StopSearch();

    /// <summary>Muestra la lista de resultados en el panel lateral.</summary>
    private void SearchList_Click(object sender, RoutedEventArgs e)
    {
        SetSidePanel(true);
        if (FindDescendant<TabItem>(Tabs, "SearchTab") is { } tab) tab.IsSelected = true;
    }

    private void SearchResults_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        e.Handled = true;
        if (sender is not ListBox { SelectedItem: SearchResult result } list || Current is not { } doc) return;
        // Elegido por el usuario: se va a su lugar. Si lo movió F3, solo se trae a la vista.
        if (list.IsKeyboardFocusWithin || (list.IsMouseOver && Mouse.LeftButton == MouseButtonState.Pressed)) GoToResult(doc, result);
        else list.ScrollIntoView(result);
    }

    /// <summary>Cada resultado elegido en la lista queda en el historial: «Atrás» vuelve al anterior.</summary>
    internal void GoToResult(DocumentViewModel doc, SearchResult result)
    {
        if (doc.SelectMatch(result.Index) is { } l) JumpTo(l.Page + 1, Math.Max(l.Top, 0.0001));
    }

    /// <summary>Clic en el que ya estaba elegido: se vuelve a él aunque se haya seguido leyendo.</summary>
    private void SearchResults_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox { SelectedItem: SearchResult result } && Current is { } doc && e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement((ListBox)sender, source) is ListBoxItem { DataContext: SearchResult clicked } && clicked == result) GoToResult(doc, result);
    }

    private void SearchClose_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { } doc) CloseSearch(doc);
    }

    private void CloseSearch(DocumentViewModel doc)
    {
        doc.ClearSearch();
        doc.IsSearchOpen = false;
        GetPagesHost()?.Focus();
    }

    // ---------------------------------------------------------------- Impresión

    private async void Print_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true, Client: not null } doc || _printing || !MayPrint(doc)) return;
        _printing = true;
        try
        {
            bool ask = await doc.MayHaveCommentsAsync();
            if (Current == doc && doc.Client is { } client) PrintDocument(doc, client, ask);
        }
        finally
        {
            _printing = false;
        }
    }

    /// <summary>El autor puede no permitir imprimir. Con la contraseña de permisos se puede quitar esa restricción.</summary>
    private bool MayPrint(DocumentViewModel doc)
    {
        if (doc.CanPrint) return true;
        StatusText.Text = L.T("No se imprimió: el autor de este PDF no lo permite.");
        string why = L.T("El autor de este PDF no permite imprimirlo.\n\nSi tiene la contraseña de permisos, guarde una copia sin protección (Proteger → Quitar contraseña) e imprima esa copia.");
        if (Converted is { } told) told(why);
        else MessageBox.Show(this, why, doc.Title, MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    /// <summary>La ventana donde se elige qué imprimir. Los comentarios se leen después de mostrarla: en un documento muy largo tardan.</summary>
    /// <param name="threads">Recibe los comentarios, por página, cuando ya se leyeron.</param>
    internal static Printing.PrintWindow CreatePrintWindow(DocumentViewModel doc, RenderClient client, Size sheet, bool mayHaveComments, List<CommentThread> threads)
    {
        var window = new Printing.PrintWindow((choice, n) => PaginatorFor(doc, client, choice, sheet, threads, null).PreviewAsync(n, Printing.PrintWindow.PreviewDpi),
            choice => choice.Pages.Length + SummaryOf(doc, choice, sheet, threads).Count, doc.PageCount, doc.CurrentPage - 1, doc.HideComments);
        if (mayHaveComments)
        {
            window.Loaded += async (_, _) =>
            {
                threads.Clear();
                threads.AddRange(await doc.ReadAllCommentsAsync());
                window.ShowComments(threads.Select(t => t.Root.Info.PageIndex));
            };
        }
        return window;
    }

    private static List<Drawing> SummaryOf(DocumentViewModel doc, Printing.PrintChoice choice, Size sheet, List<CommentThread> threads)
    {
        if (!choice.Summary) return [];
        var pages = choice.Pages.ToHashSet();
        return Printing.CommentSummary.Draw(doc.Title, threads.Where(t => pages.Contains(t.Root.Info.PageIndex)), sheet);
    }

    private static Printing.PdfPaginator PaginatorFor(DocumentViewModel doc, RenderClient client, Printing.PrintChoice choice, Size sheet, List<CommentThread> threads, Action<int, int>? progress) =>
        new(client, doc.Pages, choice.Pages, sheet, progress, choice.Comments, SummaryOf(doc, choice, sheet, threads), doc.CanPrintSharp ? Printing.PdfPaginator.PrintDpi : 150);

    private void PrintDocument(DocumentViewModel doc, RenderClient client, bool askComments)
    {
        var dialog = new PrintDialog(); // las páginas ya se eligieron: aquí, la impresora, las copias y las dos caras
        var threads = new List<CommentThread>();
        var window = CreatePrintWindow(doc, client, PaperOf(dialog), askComments, threads);
        window.Owner = this;
        if (window.ShowDialog() != true || window.Choice is not { } choice || dialog.ShowDialog() != true) return;

        var paper = new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
        var paginator = PaginatorFor(doc, client, choice, paper, threads, (n, total) => StatusText.Text = L.F($"Preparando la hoja {n} de {total} para imprimir…"));
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            dialog.PrintDocument(paginator, $"THOR PDF — {doc.Title}");
            ShowDone(L.F($"Enviado a la impresora ({paginator.PageCount} páginas)."));
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or System.Printing.PrintSystemException or InvalidOperationException)
        {
            ErrorDialog.Show(this, L.T("No se pudo imprimir el documento."), ex);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    /// <summary>La hoja de la impresora predeterminada, para la vista previa. Sin impresora, carta.</summary>
    private static Size PaperOf(PrintDialog dialog)
    {
        try
        {
            if (dialog is { PrintableAreaWidth: > 0 and var width, PrintableAreaHeight: > 0 and var height }) return new Size(width, height);
        }
        catch (Exception ex) when (ex is System.Printing.PrintSystemException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // La ventana de imprimir de Windows dirá qué pasa.
        }
        return new Size(816, 1056);
    }

    // ---------------------------------------------------------------- Utilidades

    private void UpdateToolbar()
    {
        if (ZoomText is null || PageCountText is null || PageBox is null || ViewModeBox is null) return;
        var doc = Current;
        _syncingMode = true;
        ViewModeBox.SelectedIndex = (int)(doc?.Mode ?? ViewMode.Continuous);
        _syncingMode = false;
        ZoomText.Text = doc?.ZoomText ?? "";
        PageCountText.Text = doc is { IsLoaded: true } ? L.F($"de {doc.PageCount}") : "";
        Title = doc is null ? "THOR PDF" : $"{doc.Title} — THOR PDF";
        UpdatePageBox();
        UpdateTools();
        ShowHistoryButtons();
    }

    private void UpdatePageBox()
    {
        if (PageBox is not null && !PageBox.IsKeyboardFocused)
        {
            PageBox.Text = Current is { IsLoaded: true } d ? d.CurrentPage.ToString(System.Globalization.CultureInfo.CurrentCulture) : "";
        }
        UpdateDocumentInfo();
        FollowCurrentPage();
    }

    private ItemsControl? GetPagesHost() => FindDescendant<ItemsControl>(Tabs, "PagesHost");

    private ScrollViewer? GetScroller() => GetPagesHost() is { } host ? FindDescendant<ScrollViewer>(host, "Scroller") : null;

    private static T? FindDescendant<T>(DependencyObject root, string? name = null) where T : FrameworkElement
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t && (name is null || t.Name == name)) return t;
            if (FindDescendant<T>(child, name) is { } found) return found;
        }
        return null;
    }

    private void ShowError(string message) =>
        MessageBox.Show(this, message, "THOR PDF", MessageBoxButton.OK, MessageBoxImage.Warning);
}
