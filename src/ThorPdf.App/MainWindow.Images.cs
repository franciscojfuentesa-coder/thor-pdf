using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pages;

namespace ThorPdf.App;

/// <summary>
/// Editar → Imágenes: las imágenes de las páginas visibles se marcan; se arrastran para moverlas y por las esquinas se
/// cambia su tamaño (manteniendo la proporción; con Mayús, libre). Al soltar, el motor aplica el cambio en el documento
/// (pendiente hasta Guardar; Ctrl+Z lo deshace). Las medidas, el giro, el recorte y el teclado están en MainWindow.ImageTools.cs.
/// </summary>
public partial class MainWindow
{
    private DocumentViewModel? _imageDoc;
    private ImageOverlay? _dragImage;
    private PageViewModel? _dragImagePage;
    private FrameworkElement? _dragImageElement;
    private string _dragMode = "";
    private Point _dragImageStart;
    private PlaceBox _dragImageRect;
    private bool _movingImage;

    private ImageOverlay? _selectedImage;
    private PageViewModel? _selectedImagePage;

    private bool InImageEdit => _imageDoc is not null;

    private async void EditImages_Click(object sender, RoutedEventArgs e)
    {
        if (InImageEdit) { EndImageEdit(); return; }
        if (Current is not { IsLoaded: true } doc || _organizing) return;
        if (InFormReview) { StatusText.Text = L.T("Termine primero la revisión de campos (Crear campos o Cancelar)."); return; }
        if (InTextEdit && (!await LeaveTextEditAsync() || Current != doc)) return;
        if (doc.IsEncrypted)
        {
            ShowError(L.T("El documento está protegido. Quite primero la protección (Proteger → Quitar contraseña) para modificarlo."));
            return;
        }
        if (!doc.CanAnnotate)
        {
            ShowError(L.T("El autor de este PDF no permite modificarlo."));
            return;
        }
        if (doc.Rotation % 4 != 0)
        {
            ShowError(L.T("Para mover imágenes, vuelva la vista a su posición normal (Inicio → Girar → vista de todas las páginas)."));
            return;
        }
        if (doc.IsSigned && !_signedTextWarned)
        {
            if (MessageBox.Show(this, L.T("Este documento tiene firma digital. Si lo modifica y guarda, la firma dejará de ser válida.\n\n¿Continuar?"),
                    L.T("Imágenes"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }
            _signedTextWarned = true;
        }
        _imageDoc = doc;
        ImageEditBar.Visibility = Visibility.Visible;
        ImageGuidesCheck.IsChecked = Preferences.ImageGuides;
        ShowImageTools();
        foreach (var page in doc.Pages.Where(p => p.IsRealized)) _ = LoadImagesAsync(doc, page);
        StatusText.Text = L.T("Imágenes: arrastre una imagen para moverla; las esquinas cambian su tamaño y las flechas la mueven de a poco. Esc para terminar.");
    }

    /// <summary>
    /// Marca las imágenes de una página. La elegida sigue elegida: su número no cambia si hay las mismas, y con <paramref name="selectLast"/> pasa a serlo
    /// la última, que es la recién agregada.
    /// </summary>
    private async Task LoadImagesAsync(DocumentViewModel doc, PageViewModel page, bool selectLast = false)
    {
        try
        {
            var images = await doc.GetImagesAsync(page);
            if (_imageDoc != doc || !doc.Pages.Contains(page)) return;
            int? selected = _selectedImagePage != page ? null : images.Length == page.ImageOverlays.Count ? _selectedImage?.Info.Id : -1;
            page.ImageOverlays.Clear();
            foreach (var info in images)
            {
                var overlay = new ImageOverlay(info, page.Index);
                overlay.Layout(page.DisplayWidth, page.DisplayHeight);
                page.ImageOverlays.Add(overlay);
            }
            if (selectLast && images.Length > 0) SelectImage(page, page.ImageOverlays[^1]);
            else if (selected is { } id)
            {
                if (page.ImageOverlays.FirstOrDefault(i => i.Info.Id == id) is { } same) SelectImage(page, same);
                else ClearImageSelection();
            }
            if (images.Length == 0 && page.Index + 1 == doc.CurrentPage)
            {
                StatusText.Text = L.F($"La página {page.Index + 1} no tiene imágenes que se puedan mover " +
                                  $"(una página escaneada es una sola imagen de fondo y no se separa).");
            }
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException or OperationCanceledException)
        {
            StatusText.Text = L.F($"No se pudieron leer las imágenes de la página {page.Index + 1}: {ex.Message}");
        }
    }

    private void ImageOverlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ImageOverlay image, Tag: string mode } element || _imageDoc is not { } doc) return;
        e.Handled = true;
        FocusTheDocument(); // para que las flechas muevan la imagen
        if (_movingImage || ImageNudged) return;
        var page = doc.Pages.ElementAtOrDefault(image.PageIndex);
        if (page is null || !_pageElements.TryGetValue(page, out var pageElement)) return;
        if (image != _selectedImage) SelectImage(page, image);
        _dragImage = image;
        _dragImagePage = page;
        _dragImageElement = pageElement;
        _dragMode = mode;
        _dragImageStart = e.GetPosition(pageElement);
        _dragImageRect = new PlaceBox(image.Left, image.Top, image.Width, image.Height);
        _alignWith = mode == "move" && !_cropping ? AlignTargets(page, image) : [];
        element.CaptureMouse();
        if (mode == "move" && !_cropping) _ = AlignWithTextAsync(doc, page, image);
    }

    private void ImageOverlay_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragImageElement is not { } pageElement || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(pageElement);
        DragImageTo(p.X - _dragImageStart.X, p.Y - _dragImageStart.Y, Keyboard.Modifiers);
    }

    /// <summary>Lo que se ve mientras se arrastra: nada cambia en el documento hasta soltar.</summary>
    internal void DragImageTo(double dx, double dy, ModifierKeys modifiers)
    {
        if (_dragImage is not { } image || _dragImagePage is not { } page) return;
        PlaceBox box;
        page.Guides.Clear();
        bool west = _dragMode.Contains('w', StringComparison.Ordinal), north = _dragMode.Contains('n', StringComparison.Ordinal);
        if (_cropping)
        {
            var whole = WholeImage(image, page);
            box = _dragMode == "move"
                ? _dragImageRect with
                {
                    Left = Math.Clamp(_dragImageRect.Left + dx, whole.Left, Math.Max(whole.Left, whole.Right - _dragImageRect.Width)),
                    Top = Math.Clamp(_dragImageRect.Top + dy, whole.Top, Math.Max(whole.Top, whole.Bottom - _dragImageRect.Height)),
                }
                : ImagePlacing.Crop(whole, _dragImageRect, west, north, dx, dy, MinImageSide);
        }
        else if (_dragMode == "move")
        {
            box = _dragImageRect with { Left = _dragImageRect.Left + dx, Top = _dragImageRect.Top + dy };
            if (ImageGuidesCheck.IsChecked == true && !modifiers.HasFlag(ModifierKeys.Alt))
            {
                (box, var guides) = ImagePlacing.Align(box, _alignWith, page.DisplayWidth, page.DisplayHeight, SnapDistance);
                foreach (var g in guides) page.Guides.Add(new SnapGuide(g.X1, g.Y1, g.X2, g.Y2));
            }
        }
        else
        {
            // Una imagen inclinada solo puede crecer en proporción: de otro modo se deformaría en diagonal.
            bool keepRatio = ImagePlacing.IsTilted(image.Info.Angle) || (ImageLockRatio.IsChecked == true && !modifiers.HasFlag(ModifierKeys.Shift));
            box = ImagePlacing.Resize(_dragImageRect, west, north, dx, dy, keepRatio, MinImageSide);
        }
        PutOverlay(image, box);
        ShowImageMeasures();
    }

    private async void ImageOverlay_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element) element.ReleaseMouseCapture();
        if (_dragImage is null) return;
        e.Handled = true;
        await DropImageAsync();
    }

    /// <summary>Al soltar: el motor aplica el tamaño y el lugar. Un recorte espera a que se confirme.</summary>
    internal async Task DropImageAsync()
    {
        if (_dragImage is not { } image || _dragImagePage is not { } page || _imageDoc is not { } doc) return;
        _dragImage = null;
        _dragImageElement = null;
        page.Guides.Clear();
        if (_cropping) return;
        bool changed = Math.Abs(image.Left - _dragImageRect.Left) > 1 || Math.Abs(image.Top - _dragImageRect.Top) > 1 ||
                       Math.Abs(image.Width - _dragImageRect.Width) > 1 || Math.Abs(image.Height - _dragImageRect.Height) > 1;
        if (!changed || page.DisplayWidth <= 0 || page.DisplayHeight <= 0)
        {
            PutOverlay(image, _dragImageRect);
            ShowImageMeasures();
            return;
        }
        bool sized = _dragMode != "move";
        double dw = page.DisplayWidth, dh = page.DisplayHeight;
        await PlaceImageAsync(doc, page, image, image.Left / dw, image.Top / dh, sized ? image.Width / dw : image.Info.W, sized ? image.Height / dh : image.Info.H,
            ImagePushBelowCheck.IsChecked == true);
    }

    /// <summary>Lleva la imagen a ese recuadro (en fracciones de la página). Con el mismo ancho y alto, solo se mueve.</summary>
    private async Task PlaceImageAsync(DocumentViewModel doc, PageViewModel page, ImageOverlay image, double x, double y, double w, double h, bool pushBelow)
    {
        PlaceResult? placed = null;
        await ChangeImageAsync(doc, page, L.T("Moviendo la imagen…"), L.T("No se pudo mover la imagen."), async () =>
        {
            placed = await doc.MoveImageAsync(page, image.Info, (float)x, (float)y, (float)w, (float)h, pushBelow);
            return PlaceNotes(L.T("Imagen actualizada"), placed);
        });
        if (placed is { NoRoom: true }) WarnNoRoom(L.T("La imagen creció, pero lo que está debajo ya no cabe más abajo en esta página, así que no se movió."));
    }

    private Task _imageWork = Task.CompletedTask;

    /// <summary>Un cambio a la vez: lo pide al motor y vuelve a marcar las imágenes con la misma elegida.</summary>
    private Task ChangeImageAsync(DocumentViewModel doc, PageViewModel page, string busy, string failed, Func<Task<string>> change, bool selectLast = false) =>
        _movingImage ? Task.CompletedTask : _imageWork = RunImageChangeAsync(doc, page, busy, failed, change, selectLast);

    private async Task RunImageChangeAsync(DocumentViewModel doc, PageViewModel page, string busy, string failed, Func<Task<string>> change, bool selectLast)
    {
        _movingImage = true;
        bool done = false;
        StatusText.Text = busy;
        try
        {
            StatusText.Text = await change();
            done = true;
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            StatusText.Text = failed;
            ErrorDialog.Show(this, failed, ex);
        }
        finally
        {
            try
            {
                if (_imageDoc == doc) await LoadImagesAsync(doc, page, selectLast && done);
            }
            finally
            {
                _movingImage = false;
            }
        }
    }

    /// <summary>Espera el cambio en curso: después, la imagen elegida ya es la del documento como quedó.</summary>
    private async Task SettleImageAsync()
    {
        _arrowHeld = false;
        await CommitNudgeAsync();
        while (_movingImage) await _imageWork;
    }

    private void EndImageEdit_Click(object sender, RoutedEventArgs e) => EndImageEdit();

    private async void DeleteImage_Click(object sender, RoutedEventArgs e) => await DeleteSelectedImageAsync();

    private async Task DeleteSelectedImageAsync()
    {
        await SettleImageAsync();
        if (_selectedImage is not { } image || _selectedImagePage is not { } page || _imageDoc is not { } doc) return;
        await ChangeImageAsync(doc, page, L.T("Eliminando la imagen…"), L.T("No se pudo eliminar la imagen."), async () =>
            await doc.DeleteImageAsync(page, image.Info)
                ? L.T("Imagen eliminada; queda pendiente (•) hasta Guardar. Ctrl+Z la recupera.")
                : L.T("Imagen eliminada; queda pendiente (•) hasta Guardar. El documento es tan grande que no quedó memoria para la copia de deshacer."));
    }

    private async void ReplaceImage_Click(object sender, RoutedEventArgs e)
    {
        await SettleImageAsync();
        if (_selectedImage is not { } image || _selectedImagePage is not { } page || _imageDoc is not { } doc) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Imagen para reemplazar"),
            Filter = L.T("Imágenes|*.jpg;*.jpeg;*.png;*.tif;*.tiff;*.bmp;*.gif;*.webp|Todos los archivos|*.*"),
        };
        if (dialog.ShowDialog(this) != true) return;
        byte[] data;
        try
        {
            var info = new System.IO.FileInfo(dialog.FileName);
            if (info.Length == 0 || info.Length > ThorPdf.Core.Limits.MaxImageBytes)
            {
                ShowError(L.T("La imagen está vacía o es demasiado grande (máximo 100 MB)."));
                return;
            }
            data = await System.IO.File.ReadAllBytesAsync(dialog.FileName);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            ShowError(L.T("No se pudo leer la imagen: ") + ex.Message);
            return;
        }
        await ChangeImageAsync(doc, page, L.T("Reemplazando la imagen…"), L.T("No se pudo reemplazar la imagen."), async () =>
            await doc.ReplaceImageAsync(page, image.Info, data)
                ? L.T("Imagen reemplazada (ajustada sin deformar); queda pendiente (•) hasta Guardar. Ctrl+Z la deshace.")
                : L.T("Imagen reemplazada; queda pendiente (•) hasta Guardar. El documento es tan grande que no quedó memoria para la copia de deshacer."));
    }

    // ---------------------------------------------------------------- Agregar imagen

    private byte[]? _pendingImage;

    private async void AddImage_Click(object sender, RoutedEventArgs e)
    {
        if (_imageDoc is null || _movingImage) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("Imagen para agregar"),
            Filter = L.T("Imágenes|*.jpg;*.jpeg;*.png;*.tif;*.tiff;*.bmp;*.gif;*.webp|Todos los archivos|*.*"),
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var info = new System.IO.FileInfo(dialog.FileName);
            if (info.Length == 0 || info.Length > ThorPdf.Core.Limits.MaxImageBytes)
            {
                ShowError(L.T("La imagen está vacía o es demasiado grande (máximo 100 MB)."));
                return;
            }
            _pendingImage = await System.IO.File.ReadAllBytesAsync(dialog.FileName);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            ShowError(L.T("No se pudo leer la imagen: ") + ex.Message);
            return;
        }
        AddImageButton.Content = L.T("Haga clic en la página…");
        StatusText.Text = L.T("Agregar imagen: haga clic donde va su esquina superior izquierda; se acomoda entre los párrafos. Esc para cancelar.");
    }

    /// <summary>Aviso (no error): el cambio se hizo, pero puede haber quedado algo encimado.</summary>
    private void WarnNoRoom(string what) =>
        MessageBox.Show(this, what + L.T("\n\nRevise si quedó algo encimado. Puede achicar la imagen arrastrando una esquina, moverla, ") +
                              L.T("o deshacer con Ctrl+Z."), L.T("Imágenes"), MessageBoxButton.OK, MessageBoxImage.Warning);

    private void CancelPendingImage()
    {
        _pendingImage = null;
        AddImageButton.Content = L.T("Agregar imagen…");
    }

    /// <summary>Clic en la página con una imagen elegida: se pone ahí, alineada con los párrafos.</summary>
    private bool PlacePendingImageOnPageClick(object sender, MouseButtonEventArgs e)
    {
        if (_pendingImage is not { } data || _imageDoc is not { } doc || sender is not Border { DataContext: PageViewModel page } border ||
            page.Owner != doc || page.DisplayWidth <= 0 || page.DisplayHeight <= 0) return false;
        _ = PlaceImageAsync(doc, page, data, e.GetPosition(border));
        return true;
    }

    private async Task PlaceImageAsync(DocumentViewModel doc, PageViewModel page, byte[] data, Point p)
    {
        if (_movingImage) return;
        _movingImage = true;
        CancelPendingImage();
        StatusText.Text = L.T("Agregando la imagen…");
        try
        {
            double dw = page.DisplayWidth, dh = page.DisplayHeight;
            var infos = await doc.GetTextBlocksAsync(page);
            var (x, y, _) = ParagraphSnap.Snap(infos, -1, p.X / dw, p.Y / dh, 0.2, 0, 20 / dw, 20 / dh, dw, dh);
            x = Math.Clamp(x, 0, 0.9);
            y = Math.Clamp(y, 0, 0.9);
            double maxW = ParagraphSnap.ColumnWidth(infos, x);
            var result = await doc.AddImageAsync(page, (float)x, (float)y, (float)Math.Clamp(maxW, 0.05, 1 - x), data, ImagePushBelowCheck.IsChecked == true);
            StatusText.Text = PlaceNotes(L.T("Imagen agregada"), result);
            if (result.NoRoom) WarnNoRoom(L.T("La imagen se agregó, pero lo que está debajo ya no cabía más abajo en esta página, así que no se movió") +
                                          (result.Shrunk ? L.T(" y la imagen se achicó para no pasar al pie de página.") : "."));
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            ErrorDialog.Show(this, L.T("No se pudo agregar la imagen."), ex);
        }
        finally
        {
            _movingImage = false;
            if (_imageDoc == doc) await LoadImagesAsync(doc, page);
        }
    }

    private void ClearImageSelection()
    {
        if (_selectedImage is { } image) image.IsSelected = false;
        _selectedImage = null;
        _selectedImagePage = null;
        _nudge = default;
        EndCrop();
        ShowImageTools();
    }

    private void EndImageEdit()
    {
        CancelImageDrag();
        _arrowHeld = false;
        _ = CommitNudgeAsync(); // lo ya movido con las flechas se aplica, no se descarta
        if (_imageDoc is { } doc)
        {
            foreach (var page in doc.Pages) page.ImageOverlays.Clear();
        }
        _imageDoc = null;
        ClearImageSelection();
        CancelPendingImage();
        ImageEditBar.Visibility = Visibility.Collapsed;
        StatusText.Text = L.T("Edición de imágenes terminada.");
    }
}
