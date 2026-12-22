using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ThorPdf.App.Engine;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>
/// Crear un PDF a partir de imágenes: lista ordenable, tamaño de página y margen. Los archivos solo se leen aquí;
/// se decodifican y se convierten dentro de un motor aislado nuevo.
/// </summary>
public sealed class ImagesToPdfWindow : Window
{
    private const long MaxFileBytes = 100L * 1024 * 1024;
    private const long MaxTotalBytes = 400L * 1024 * 1024;

    private readonly ObservableCollection<ImageItem> _files = [];
    private readonly ListBox _list = new() { Height = 260, Width = 460, SelectionMode = SelectionMode.Extended };
    private readonly ComboBox _size = new() { Width = 260 };
    private readonly CheckBox _margin = new() { Content = L.T("Dejar un margen de 1 cm"), IsChecked = false, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Margin = new Thickness(0, 10, 0, 0), Opacity = 0.8 };
    private readonly Button _create = new() { Content = L.T("Crear PDF…"), IsDefault = true, MinWidth = 110, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Action<string> _open;

    private static readonly string Filter =
        L.T("Imágenes|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic|Todos los archivos|*.*");

    public ImagesToPdfWindow(IEnumerable<string> initial, Action<string> openResult)
    {
        _open = openResult;
        Title = L.T("Crear PDF desde imágenes");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        _list.ItemsSource = _files;
        System.Windows.Automation.AutomationProperties.SetName(_list, L.T("Imágenes, en el orden de las páginas"));
        foreach (var f in initial) _files.Add(new ImageItem(f));

        _size.Items.Add(L.T("A4 (la imagen se ajusta a la hoja)"));
        _size.Items.Add(L.T("Carta (la imagen se ajusta a la hoja)"));
        _size.Items.Add(L.T("Tamaño de cada imagen (máximo A4)"));
        _size.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(_size, L.T("Tamaño de página"));

        Button Small(string text, RoutedEventHandler click)
        {
            var b = new Button { Content = text, MinWidth = 110, Margin = new Thickness(0, 0, 0, 6) };
            b.Click += click;
            return b;
        }

        _create.Click += async (_, _) => await CreateAsync();
        var close = new Button { Content = L.T("Cerrar"), IsCancel = true, MinWidth = 88 };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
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
                            },
                        },
                    },
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0),
                    Children = { new TextBlock { Text = L.T("Página:"), Width = 60, VerticalAlignment = VerticalAlignment.Center }, _size },
                },
                _margin,
                new TextBlock
                {
                    Text = L.T("Las fotos JPEG se incluyen tal cual, sin perder calidad y con la orientación del teléfono. Los demás formatos " +
                           "(PNG, BMP, GIF, TIFF, WebP) se guardan sin pérdida. Todo se procesa en el motor aislado, sin conexión."),
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 580, Opacity = 0.7, FontSize = 12, Margin = new Thickness(0, 10, 0, 0),
                },
                _status,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0),
                    Children = { _create, close },
                },
            },
        };
        Loaded += (_, _) =>
        {
            if (_files.Count == 0) AddFiles();
            UpdateStatus();
        };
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
        var save = new SaveFileDialog
        {
            Title = L.T("Guardar el PDF"),
            Filter = L.T("Documento PDF (*.pdf)|*.pdf"),
            FileName = MainWindow.SafeFileName(Path.GetFileNameWithoutExtension(_files[0].FullPath)) + ".pdf",
            InitialDirectory = Path.GetDirectoryName(_files[0].FullPath),
        };
        if (save.ShowDialog(this) != true) return;

        _create.IsEnabled = false;
        try
        {
            var images = new List<byte[]>();
            long total = 0;
            foreach (var item in _files)
            {
                string f = item.FullPath;
                var info = new FileInfo(f);
                if (info.Length > MaxFileBytes) throw new InvalidDataException(L.F($"«{info.Name}» supera los 100 MB."));
                total += info.Length;
                if (total > MaxTotalBytes) throw new InvalidDataException(L.T("Las imágenes suman más de 400 MB; cree el PDF en partes."));
                images.Add(await File.ReadAllBytesAsync(f));
            }
            _status.Text = L.T("Creando el PDF en el motor aislado…");
            var size = _size.SelectedIndex switch { 1 => ImagePageSize.Letter, 2 => ImagePageSize.Image, _ => ImagePageSize.A4 };
            float margin = _margin.IsChecked == true ? 28.35f : 0;
            await using var client = await RenderClient.StartAsync(probeDirectory: null, CancellationToken.None);
            byte[] pdf = await client.ImagesToPdfAsync(new ImagesToPdfRequest([.. images], size, margin), CancellationToken.None);
            await MainWindow.WriteAtomicAsync(save.FileName, pdf);
            _status.Text = L.F($"PDF creado: {save.FileName}");
            if (MessageBox.Show(this, L.F($"PDF creado:\n{save.FileName}\n\n¿Abrirlo ahora?"), L.T("Crear PDF desde imágenes"),
                    MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                _open(save.FileName);
                Close();
            }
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
            _create.IsEnabled = true;
        }
    }
}

/// <summary>Una imagen de la lista: se muestra su nombre y se guarda la ruta completa.</summary>
public sealed record ImageItem(string FullPath)
{
    public override string ToString() => Path.GetFileName(FullPath);
}
