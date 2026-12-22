using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;

namespace ThorPdf.App;

/// <summary>
/// Editar → Imágenes: las imágenes de las páginas visibles se marcan; se arrastran para moverlas y por las esquinas se
/// cambia su tamaño (manteniendo la proporción; con Mayús, libre). Al soltar, el motor aplica el cambio en el documento
/// (pendiente hasta Guardar; Ctrl+Z lo deshace).
/// </summary>
public partial class MainWindow
{
    private DocumentViewModel? _imageDoc;
    private ImageOverlay? _dragImage;
    private PageViewModel? _dragImagePage;
    private FrameworkElement? _dragImageElement;
    private string _dragMode = "";
    private Point _dragImageStart;
    private Rect _dragImageRect;
    private bool _movingImage;

    private ImageOverlay? _selectedImage;
    private PageViewModel? _selectedImagePage;

    private bool InImageEdit => _imageDoc is not null;

    private void EditImages_Click(object sender, RoutedEventArgs e)
    {
        if (InImageEdit) { EndImageEdit(); return; }
        if (Current is not { IsLoaded: true } doc || _organizing) return;
        if (InFormReview) { StatusText.Text = L.T("Termine primero la revisión de campos (Crear campos o Cancelar)."); return; }
        if (InTextEdit) EndTextEdit();
        if (InTextEdit) return; // quedó esperando aplicar un párrafo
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
        foreach (var page in doc.Pages.Where(p => p.IsRealized)) _ = LoadImagesAsync(doc, page);
        StatusText.Text = L.T("Imágenes: arrastre una imagen para moverla; las esquinas cambian su tamaño. Esc para terminar.");
    }

    private async Task LoadImagesAsync(DocumentViewModel doc, PageViewModel page)
    {
        try
        {
            var images = await doc.GetImagesAsync(page);
            if (_imageDoc != doc || !doc.Pages.Contains(page)) return;
            page.ImageOverlays.Clear();
            foreach (var info in images)
            {
                var overlay = new ImageOverlay(info, page.Index);
                overlay.Layout(page.DisplayWidth, page.DisplayHeight);
                page.ImageOverlays.Add(overlay);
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
        if (_movingImage) return;
        var page = doc.Pages.ElementAtOrDefault(image.PageIndex);
        if (page is null || !_pageElements.TryGetValue(page, out var pageElement)) return;
        foreach (var other in page.ImageOverlays) other.IsSelected = other == image;
        _selectedImage = image;
        _selectedImagePage = page;
        ReplaceImageButton.IsEnabled = DeleteImageButton.IsEnabled = true;
        _dragImage = image;
        _dragImagePage = page;
        _dragImageElement = pageElement;
        _dragMode = mode;
        _dragImageStart = e.GetPosition(pageElement);
        _dragImageRect = new Rect(image.Left, image.Top, image.Width, image.Height);
        element.CaptureMouse();
    }

    private void ImageOverlay_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragImage is not { } image || _dragImageElement is not { } pageElement || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(pageElement);
        double dx = p.X - _dragImageStart.X, dy = p.Y - _dragImageStart.Y;
        var r = _dragImageRect;
        if (_dragMode == "move")
        {
            image.Left = r.Left + dx;
            image.Top = r.Top + dy;
            return;
        }
        // Esquina: la opuesta queda fija; se mantiene la proporción salvo con Mayús.
        double left = r.Left, top = r.Top, right = r.Right, bottom = r.Bottom;
        if (_dragMode.Contains('w', StringComparison.Ordinal)) left = Math.Min(r.Right - 8, r.Left + dx); else right = Math.Max(r.Left + 8, r.Right + dx);
        if (_dragMode.Contains('n', StringComparison.Ordinal)) top = Math.Min(r.Bottom - 8, r.Top + dy); else bottom = Math.Max(r.Top + 8, r.Bottom + dy);
        double w = right - left, h = bottom - top;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0 && r.Width > 0 && r.Height > 0)
        {
            double scale = Math.Max(w / r.Width, h / r.Height);
            w = r.Width * scale;
            h = r.Height * scale;
            if (_dragMode.Contains('w', StringComparison.Ordinal)) left = r.Right - w;
            if (_dragMode.Contains('n', StringComparison.Ordinal)) top = r.Bottom - h;
        }
        image.Left = left;
        image.Top = top;
        image.Width = w;
        image.Height = h;
    }

    private async void ImageOverlay_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement element) element.ReleaseMouseCapture();
        if (_dragImage is not { } image || _dragImagePage is not { } page || _imageDoc is not { } doc) return;
        e.Handled = true;
        _dragImage = null;
        _dragImageElement = null;
        bool changed = Math.Abs(image.Left - _dragImageRect.Left) > 1 || Math.Abs(image.Top - _dragImageRect.Top) > 1 ||
                       Math.Abs(image.Width - _dragImageRect.Width) > 1 || Math.Abs(image.Height - _dragImageRect.Height) > 1;
        if (!changed || page.DisplayWidth <= 0 || page.DisplayHeight <= 0) return;

        float x = (float)(image.Left / page.DisplayWidth), y = (float)(image.Top / page.DisplayHeight);
        float w = (float)(image.Width / page.DisplayWidth), h = (float)(image.Height / page.DisplayHeight);
        _movingImage = true;
        StatusText.Text = L.T("Moviendo la imagen…");
        try
        {
            var result = await doc.MoveImageAsync(page, image.Info, x, y, w, h, ImagePushBelowCheck.IsChecked == true);
            StatusText.Text = PlaceNotes(L.T("Imagen actualizada"), result);
            if (result.NoRoom) WarnNoRoom(L.T("La imagen creció, pero lo que está debajo ya no cabe más abajo en esta página, así que no se movió."));
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            ErrorDialog.Show(this, L.T("No se pudo mover la imagen."), ex);
        }
        finally
        {
            _movingImage = false;
            if (_imageDoc == doc) await LoadImagesAsync(doc, page);
            ClearImageSelection();
        }
    }

    private void EndImageEdit_Click(object sender, RoutedEventArgs e) => EndImageEdit();

    private async void DeleteImage_Click(object sender, RoutedEventArgs e) => await DeleteSelectedImageAsync();

    private async Task DeleteSelectedImageAsync()
    {
        if (_selectedImage is not { } image || _selectedImagePage is not { } page || _imageDoc is not { } doc || _movingImage) return;
        _movingImage = true;
        try
        {
            bool undoable = await doc.DeleteImageAsync(page, image.Info);
            StatusText.Text = undoable
                ? L.T("Imagen eliminada; queda pendiente (•) hasta Guardar. Ctrl+Z la recupera.")
                : L.T("Imagen eliminada; queda pendiente (•) hasta Guardar. El documento es tan grande que no quedó memoria para la copia de deshacer.");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            ErrorDialog.Show(this, L.T("No se pudo eliminar la imagen."), ex);
        }
        finally
        {
            _movingImage = false;
            ClearImageSelection();
            if (_imageDoc == doc) await LoadImagesAsync(doc, page);
        }
    }

    private async void ReplaceImage_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedImage is not { } image || _selectedImagePage is not { } page || _imageDoc is not { } doc || _movingImage) return;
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
        _movingImage = true;
        StatusText.Text = L.T("Reemplazando la imagen…");
        try
        {
            bool undoable = await doc.ReplaceImageAsync(page, image.Info, data);
            StatusText.Text = undoable
                ? L.T("Imagen reemplazada (ajustada sin deformar); queda pendiente (•) hasta Guardar. Ctrl+Z la deshace.")
                : L.T("Imagen reemplazada; queda pendiente (•) hasta Guardar. El documento es tan grande que no quedó memoria para la copia de deshacer.");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            ErrorDialog.Show(this, L.T("No se pudo reemplazar la imagen."), ex);
        }
        finally
        {
            _movingImage = false;
            ClearImageSelection();
            if (_imageDoc == doc) await LoadImagesAsync(doc, page);
        }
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
        _selectedImage = null;
        _selectedImagePage = null;
        ReplaceImageButton.IsEnabled = DeleteImageButton.IsEnabled = false;
    }

    private void EndImageEdit()
    {
        if (_imageDoc is { } doc)
        {
            foreach (var page in doc.Pages) page.ImageOverlays.Clear();
        }
        _imageDoc = null;
        _dragImage = null;
        ClearImageSelection();
        CancelPendingImage();
        ImageEditBar.Visibility = Visibility.Collapsed;
        StatusText.Text = L.T("Edición de imágenes terminada.");
    }
}
