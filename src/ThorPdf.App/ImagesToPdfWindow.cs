using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using ThorPdf.App.Engine;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>
/// Crear un PDF a partir de imágenes: lista ordenable, giro de cada una, tamaño, orientación y margen de la hoja, con una vista de cómo
/// quedará. Los archivos solo se leen aquí; se decodifican y se convierten dentro de un motor aislado nuevo, también los de la vista.
/// </summary>
public sealed class ImagesToPdfWindow : Window
{
    private const long MaxFileBytes = 100L * 1024 * 1024;
    private const long MaxTotalBytes = 400L * 1024 * 1024;

    private readonly ObservableCollection<ImageItem> _files = [];
    private readonly ListBox _list = new() { Height = 260, Width = 360, SelectionMode = SelectionMode.Extended };
    private readonly ComboBox _size = new() { Width = 300 };
    private readonly ComboBox _side = new() { Width = 300 };
    private readonly TextBox _margin = PageDialogParts.Number("0", 5, 5);
    private readonly Image _preview = new() { Stretch = Stretch.Uniform, MaxWidth = 200, MaxHeight = 260 };
    private readonly TextBlock _previewText = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Opacity = 0.75, FontSize = 12, Width = 200, Margin = new Thickness(0, 6, 0, 0) };
    private readonly System.Windows.Threading.DispatcherTimer _soon = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private CancellationTokenSource? _drawing;
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 700, Margin = new Thickness(0, 10, 0, 0), Opacity = 0.8 };
    private readonly Button _create = new() { Content = L.T("Crear PDF…"), IsDefault = true, MinWidth = 110, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Action<string> _open;

    private static string Filter =>
        L.T("Imágenes|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic|Todos los archivos|*.*");

    private readonly WorkIndicator _work = new(inline: false) { Margin = new Thickness(0, 10, 0, 0) };
    private readonly StackPanel _options;
    private readonly Button _close = new() { Content = L.T("Cerrar"), IsCancel = true, MinWidth = 88 };

    public ImagesToPdfWindow(IEnumerable<string> initial, Action<string> openResult)
    {
        _open = openResult;
        Title = L.T("Crear PDF desde imágenes");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        _list.ItemsSource = _files;
        AutomationProperties.SetName(_list, L.T("Imágenes, en el orden de las páginas"));
        foreach (var f in initial) _files.Add(new ImageItem(f));

        _size.Items.Add(L.T("A4 (la imagen se ajusta a la hoja)"));
        _size.Items.Add(L.T("Carta (la imagen se ajusta a la hoja)"));
        _size.Items.Add(L.T("Oficio (la imagen se ajusta a la hoja)"));
        _size.Items.Add(L.T("Tamaño de cada imagen (máximo A4)"));
        _side.Items.Add(L.T("Automática, según cada imagen"));
        _side.Items.Add(L.T("Vertical"));
        _side.Items.Add(L.T("Horizontal"));
        _side.SelectedIndex = 0;
        _size.SelectionChanged += (_, _) =>
        {
            _side.IsEnabled = _size.SelectedIndex != 3; // la hoja del tamaño de la imagen ya tiene su orientación
            PreviewSoon();
        };
        _side.SelectionChanged += (_, _) => PreviewSoon();
        _margin.TextChanged += (_, _) => PreviewSoon();
        _list.SelectionChanged += (_, _) => PreviewSoon();
        _soon.Tick += async (_, _) =>
        {
            _soon.Stop();
            await PreviewAsync();
        };
        Closed += (_, _) =>
        {
            _soon.Stop();
            _drawing?.Cancel();
        };
        _size.SelectedIndex = 0;
        AutomationProperties.SetName(_size, L.T("Tamaño de página"));

        Button Small(string text, RoutedEventHandler click)
        {
            var b = new Button { Content = text, MinWidth = 110, Margin = new Thickness(0, 0, 0, 6) };
            b.Click += click;
            return b;
        }

        var sheet = new Border { BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = _preview };
        sheet.SetResourceReference(Border.BorderBrushProperty, "Thor.Border");
        AutomationProperties.SetName(_preview, L.T("Vista de la página elegida"));
        _create.SetResourceReference(StyleProperty, "AccentButtonStyle");
        _create.Click += async (_, _) => await CreateAsync();
        Closing += (_, e) =>
        {
            if (!_work.IsRunning) return;
            e.Cancel = true; // primero se detiene; la ventana sigue para corregir o volver a intentar
            _work.Cancel();
        };

        _options = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = L.T("Cada imagen será una página, en este orden (un TIFF de varias páginas aporta todas):"), Margin = new Thickness(0, 0, 0, 6) },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        _list,
                        new StackPanel
                        {
                            Margin = new Thickness(10, 0, 0, 0),
                            Children =
                            {
                                Small(L.T("Añadir…"), (_, _) => AddFiles()),
                                Small(L.T("Subir"), (_, _) => Move(-1)),
                                Small(L.T("Bajar"), (_, _) => Move(1)),
                                Small(L.T("Quitar"), (_, _) => Remove()),
                                Small(L.T("Ordenar por nombre"), (_, _) => SortByName()),
                                Small(L.T("Girar a la izquierda"), (_, _) => Turn(3)),
                                Small(L.T("Girar a la derecha"), (_, _) => Turn(1)),
                            },
                        },
                        new StackPanel
                        {
                            Margin = new Thickness(14, 0, 0, 0), Width = 200,
                            Children =
                            {
                                new Border { Height = 262, Child = sheet },
                                _previewText,
                            },
                        },
                    },
                },
                PageDialogParts.Row(L.T("Página:"), _size),
                PageDialogParts.Row(L.T("Orientación:"), _side),
                PageDialogParts.Row(L.T("Margen:"), _margin, L.F($"mm, de 0 a {MaxMarginMm}")),
                new TextBlock
                {
                    Text = L.T("Las fotos JPEG se incluyen tal cual, sin perder calidad y con la orientación del teléfono. Los demás formatos " +
                           "(PNG, BMP, GIF, TIFF, WebP) se guardan sin pérdida. Todo se procesa en el motor aislado, sin conexión."),
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 700, Opacity = 0.7, FontSize = 12, Margin = new Thickness(0, 10, 0, 0),
                },
            },
        };
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                _options,
                _work,
                _status,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0),
                    Children = { _create, _close },
                },
            },
        };
        Loaded += (_, _) =>
        {
            if (_files.Count == 0) AddFiles();
            UpdateStatus();
            if (_files.Count > 0) _list.SelectedIndex = 0;
        };
    }

    private const int MaxMarginMm = 50;

    /// <summary>El margen en puntos, o null si lo escrito no sirve.</summary>
    private float? MarginPt => PageDialogParts.TryNumber(_margin.Text, out double mm) && mm is >= 0 and <= MaxMarginMm ? (float)(mm * 72 / 25.4) : null;

    private ImagesToPdfRequest Request(byte[][] images, IEnumerable<ImageItem> items, float margin) =>
        new(images, _size.SelectedIndex switch { 1 => ImagePageSize.Letter, 2 => ImagePageSize.Oficio, 3 => ImagePageSize.Image, _ => ImagePageSize.A4 }, margin)
        {
            Side = (ImagePageSide)Math.Max(0, _side.SelectedIndex), Turns = [.. items.Select(i => (byte)i.Turns)],
        };

    private void PreviewSoon()
    {
        _soon.Stop();
        _soon.Start();
    }

    /// <summary>Cómo quedará la hoja de la imagen elegida: se crea de verdad, sola, en un motor aislado, y se dibuja.</summary>
    internal async Task PreviewAsync()
    {
        _drawing?.Cancel();
        var turn = _drawing = new CancellationTokenSource();
        if ((_list.SelectedItem ?? _files.FirstOrDefault()) is not ImageItem item || MarginPt is not { } margin)
        {
            _preview.Source = null;
            _previewText.Text = _files.Count == 0 ? "" : L.F($"El margen debe ser un número entre 0 y {MaxMarginMm}.");
            return;
        }
        try
        {
            if (new FileInfo(item.FullPath).Length > MaxFileBytes) throw new InvalidDataException(L.F($"«{Path.GetFileName(item.FullPath)}» supera los 100 MB."));
            byte[] data = await File.ReadAllBytesAsync(item.FullPath, turn.Token);
            await using var client = await RenderClient.StartAsync(probeDirectory: null, turn.Token);
            byte[] pdf = await client.ImagesToPdfAsync(Request([data], [item], margin), turn.Token);
            var info = await client.OpenAsync(pdf, null, turn.Token);
            var page = info.Pages[0];
            double scale = Math.Min(400 / page.WidthPt, 520 / page.HeightPt);
            var bitmap = await client.RenderAsync(new RenderPageRequest(0, Math.Max(1, (int)(page.WidthPt * scale)), Math.Max(1, (int)(page.HeightPt * scale)), 0), turn.Token);
            if (turn.IsCancellationRequested) return;
            _preview.Source = BitmapFactory.Create(bitmap, 192, 192);
            _previewText.Text = L.F($"Página {_files.IndexOf(item) + 1}: {page.WidthPt * 25.4 / 72:0} × {page.HeightPt * 25.4 / 72:0} mm");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (turn.IsCancellationRequested) return;
            _preview.Source = null;
            _previewText.Text = ex is EngineErrorException { Code: WorkerErrorCode.InvalidRequest } or InvalidDataException ? ex.Message : L.T("No se pudo leer esta imagen.");
        }
    }

    private void Turn(int quarters)
    {
        var chosen = _list.SelectedItems.Cast<ImageItem>().ToList();
        foreach (var item in chosen) item.Turns = (item.Turns + quarters) % 4;
        _list.Items.Refresh();
        PreviewSoon();
    }

    /// <summary>Para las pruebas: lo elegido y lo que se ve.</summary>
    internal (ImageSource? Picture, string Text) Shown => (_preview.Source, _previewText.Text);

    internal void Choose(int size, int side, string marginMm, int image, int turns)
    {
        (_size.SelectedIndex, _side.SelectedIndex, _margin.Text, _list.SelectedIndex) = (size, side, marginMm, image);
        Turn(turns);
        _soon.Stop();
    }

    private void UpdateStatus() => _status.Text = _files.Count == 0 ? L.T("Añada una o más imágenes.") : L.F($"{_files.Count} imagen(es).");

    private void AddFiles()
    {
        var dialog = new OpenFileDialog { Filter = Filter, Multiselect = true, Title = L.T("Elija las imágenes") };
        if (dialog.ShowDialog(this) != true) return;
        foreach (var f in dialog.FileNames.OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase))
        {
            if (_files.Count >= Limits.MaxImagesPerPdf) break;
            _files.Add(new ImageItem(f));
        }
        UpdateStatus();
    }

    private void Move(int step)
    {
        int i = _list.SelectedIndex;
        if (i < 0 || i + step < 0 || i + step >= _files.Count) return;
        _files.Move(i, i + step);
        _list.SelectedIndex = i + step;
        _list.ScrollIntoView(_list.SelectedItem);
    }

    private void Remove()
    {
        foreach (var f in _list.SelectedItems.Cast<ImageItem>().ToList()) _files.Remove(f);
        UpdateStatus();
    }

    private void SortByName()
    {
        var sorted = _files.OrderBy(f => f.ToString(), StringComparer.CurrentCultureIgnoreCase).ToList();
        _files.Clear();
        foreach (var f in sorted) _files.Add(f);
    }

    private async Task CreateAsync()
    {
        if (_files.Count == 0)
        {
            AddFiles();
            return;
        }
        if (MarginPt is not { } margin)
        {
            _status.Text = L.F($"El margen debe ser un número entre 0 y {MaxMarginMm}.");
            _margin.Focus();
            return;
        }
        var save = new SaveFileDialog
        {
            Title = L.T("Guardar el PDF"),
            Filter = L.T("Documento PDF (*.pdf)|*.pdf"),
            FileName = MainWindow.SafeFileName(Path.GetFileNameWithoutExtension(_files[0].FullPath)) + ".pdf",
            InitialDirectory = Path.GetDirectoryName(_files[0].FullPath),
        };
        if (save.ShowDialog(this) != true) return;

        _create.IsEnabled = _options.IsEnabled = false;
        _status.Visibility = Visibility.Collapsed;
        _close.Content = L.T("Cancelar");
        try
        {
            var items = _files.ToList();
            _drawing?.Cancel();
            byte[] pdf = await _work.RunAsync(L.T("Crear PDF desde imágenes"), L.T("leyendo las imágenes…"), async (show, ct) =>
            {
                var images = new List<byte[]>();
                long total = 0;
                foreach (var item in items)
                {
                    show.Say(L.F($"leyendo la imagen {images.Count + 1} de {items.Count}"), images.Count, items.Count, last: false);
                    var info = new FileInfo(item.FullPath);
                    if (info.Length > MaxFileBytes) throw new InvalidDataException(L.F($"«{info.Name}» supera los 100 MB."));
                    total += info.Length;
                    if (total > MaxTotalBytes) throw new InvalidDataException(L.T("Las imágenes suman más de 400 MB; cree el PDF en partes."));
                    images.Add(await File.ReadAllBytesAsync(item.FullPath, ct));
                }
                show.Say(L.T("creando el PDF en el motor aislado…"));
                await using var client = await RenderClient.StartAsync(probeDirectory: null, ct);
                return await client.ImagesToPdfAsync(Request([.. images], items, margin), ct);
            }, inMemory: true);
            await MainWindow.WriteAtomicAsync(save.FileName, pdf);
            _status.Visibility = Visibility.Visible;
            _status.Text = L.F($"PDF creado: {save.FileName}");
            if (MessageBox.Show(this, L.F($"PDF creado:\n{save.FileName}\n\n¿Abrirlo ahora?"), L.T("Crear PDF desde imágenes"),
                    MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                _open(save.FileName);
                Close();
            }
        }
        catch (OperationCanceledException)
        {
            _status.Text = L.T("Cancelado: no se creó ningún PDF.");
        }
        catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.InvalidRequest)
        {
            _status.Text = ex.Message;
            MessageBox.Show(this, ex.Message, L.T("Crear PDF desde imágenes"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _status.Text = L.T("No se pudo crear el PDF.");
            ErrorDialog.Show(this, L.T("No se pudo crear el PDF."), ex);
        }
        finally
        {
            _create.IsEnabled = _options.IsEnabled = true;
            _status.Visibility = Visibility.Visible;
            _close.Content = L.T("Cerrar");
        }
    }
}

/// <summary>Una imagen de la lista: se muestra su nombre y se guarda la ruta completa. La misma imagen puede ir más de una vez.</summary>
public sealed class ImageItem(string fullPath)
{
    public string FullPath { get; } = fullPath;

    /// <summary>Cuartos de vuelta a la derecha.</summary>
    public int Turns { get; set; }

    public override string ToString() => Path.GetFileName(FullPath) + (Turns == 0 ? "" : L.F($" (girada {Turns * 90}°)"));
}
