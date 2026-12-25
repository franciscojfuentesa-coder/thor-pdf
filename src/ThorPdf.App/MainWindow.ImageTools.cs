using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pages;

namespace ThorPdf.App;

/// <summary>Una imagen copiada, para pegarla en otra página o documento. Solo en memoria: no pasa por el Portapapeles de Windows.</summary>
/// <param name="X">Dónde estaba su centro, como fracción de la página: ahí se pega.</param>
internal sealed record CopiedImage(ImageContent Content, float X, float Y, WeakReference<DocumentViewModel> From, int PageIndex)
{
    /// <summary>La última copiada, para todas las pestañas.</summary>
    public static CopiedImage? Current { get; set; }
}

/// <summary>
/// Editar → Imágenes, segunda fila: medidas en milímetros, giro, transparencia, recorte, copiar entre documentos, guías y teclado. Lo que se hace con el
/// mouse está en MainWindow.Images.cs.
/// </summary>
public partial class MainWindow
{
    /// <summary>Lo menos que mide un lado en pantalla: con menos, las esquinas quedarían encimadas.</summary>
    private const double MinImageSide = 8;

    /// <summary>A qué distancia en pantalla tira una alineación. Con más ampliación es menos papel, y se afina más.</summary>
    private const double SnapDistance = 6;

    private const double NudgeMm = 0.5, BigNudgeMm = 5, MinImageMm = 1, MostTransparent = 95;

    private List<PlaceBox> _alignWith = [];
    private bool _cropping, _arrowHeld, _nudging;

    /// <summary>Cuánto se movió con las flechas y el documento todavía no sabe, en fracciones de la página.</summary>
    private (double X, double Y) _nudge;

    private bool ImageNudged => _nudge != default;

    // ---------------------------------------------------------------- Elegida y medidas

    private void SelectImage(PageViewModel page, ImageOverlay image)
    {
        if (_selectedImage is { } old) old.IsSelected = false;
        foreach (var other in page.ImageOverlays) other.IsSelected = other == image;
        if (_selectedImagePage != page || _selectedImage?.Info.Id != image.Info.Id)
        {
            _nudge = default;
            EndCrop();
        }
        _selectedImage = image;
        _selectedImagePage = page;
        if (_nudge != default) PutOverlay(image, new PlaceBox(image.Left + _nudge.X * page.DisplayWidth, image.Top + _nudge.Y * page.DisplayHeight, image.Width, image.Height));
        ShowImageTools();
    }

    private static void PutOverlay(ImageOverlay image, PlaceBox box) => (image.Left, image.Top, image.Width, image.Height) = (box.Left, box.Top, box.Width, box.Height);

    private static PlaceBox WholeImage(ImageOverlay image, PageViewModel page) =>
        new(image.Info.X * page.DisplayWidth, image.Info.Y * page.DisplayHeight, image.Info.W * page.DisplayWidth, image.Info.H * page.DisplayHeight);

    private static double PageWidthMm(PageViewModel page) => page.WidthPt / PaperSize.PointsPerMm;
    private static double PageHeightMm(PageViewModel page) => page.HeightPt / PaperSize.PointsPerMm;

    /// <summary>Prende lo que se puede usar con la imagen elegida, o lo apaga si no hay ninguna.</summary>
    private void ShowImageTools()
    {
        bool chosen = _selectedImage is not null;
        ReplaceImageButton.IsEnabled = DeleteImageButton.IsEnabled = ImageCopyButton.IsEnabled = ImageCropButton.IsEnabled = chosen;
        foreach (var box in (Control[])[ImageWidthBox, ImageHeightBox, ImageAngleBox, ImageTransparencyBox, ImageTurnLeftButton, ImageTurnRightButton])
        {
            box.IsEnabled = chosen && !_cropping;
        }
        ImagePasteButton.IsEnabled = CopiedImage.Current is not null;
        ImageCropButton.Content = _cropping ? L.T("Aplicar recorte") : L.T("Recortar");
        ImageCropCancel.Visibility = _cropping ? Visibility.Visible : Visibility.Collapsed;
        ShowImageMeasures();
    }

    private void ShowImageMeasures()
    {
        if (_selectedImage is not { } image || _selectedImagePage is not { } page || page.DisplayWidth <= 0 || page.DisplayHeight <= 0)
        {
            ImageWidthBox.Text = ImageHeightBox.Text = ImageAngleBox.Text = ImageTransparencyBox.Text = "";
            return;
        }
        ImageWidthBox.Text = Number(image.Width / page.DisplayWidth * PageWidthMm(page));
        ImageHeightBox.Text = Number(image.Height / page.DisplayHeight * PageHeightMm(page));
        ImageAngleBox.Text = Number(ImagePlacing.Normal(image.Info.Angle));
        ImageTransparencyBox.Text = Math.Round((1 - image.Info.Opacity) * 100).ToString(CultureInfo.CurrentCulture);
    }

    private static string Number(double value) => value.ToString("0.#", CultureInfo.CurrentCulture);

    private void ImageBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;
        if (e.Key == Key.Escape) ShowImageMeasures();
        FocusTheDocument(); // al salir del cuadro se aplica lo escrito
    }

    private void ImageBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e) => (sender as TextBox)?.SelectAll();

    private async void ImageBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox box) await ApplyImageBoxAsync(box);
    }

    /// <summary>Aplica lo que se escribió en una medida. Si no cambió, no hace nada; si no sirve, lo dice y vuelve a lo que había.</summary>
    internal async Task ApplyImageBoxAsync(TextBox box)
    {
        if (_selectedImage is not { } image || _selectedImagePage is not { } page || _imageDoc is not { } doc || _movingImage || _cropping || page.DisplayWidth <= 0) return;
        string text = box.Text.Trim().Replace('−', '-');
        double wide = image.Info.W * PageWidthMm(page), high = image.Info.H * PageHeightMm(page);
        double now = box == ImageWidthBox ? wide : box == ImageHeightBox ? high : box == ImageAngleBox ? ImagePlacing.Normal(image.Info.Angle) : Math.Round((1 - image.Info.Opacity) * 100);
        if (text == Number(now)) return;
        bool negative = text.StartsWith('-');
        if (text.Length == 0 || !PageDialogParts.TryNumber(negative ? text[1..] : text, out double value)) { Refuse(L.T("Escriba un número.")); return; }
        if (negative) value = -value;

        if (box == ImageAngleBox)
        {
            if (Math.Abs(value) > 360) { Refuse(L.T("El giro va de −180 a 180 grados.")); return; }
            await TurnImageAsync(ImagePlacing.Normal(value - now));
        }
        else if (box == ImageTransparencyBox)
        {
            if (value is < 0 or > MostTransparent) { Refuse(L.F($"La transparencia va de 0 (se ve entera) a {MostTransparent:0} %.")); return; }
            await ChangeImageAsync(doc, page, L.T("Cambiando la transparencia…"), L.T("No se pudo cambiar la transparencia de la imagen."), async () =>
                PlaceNotes(L.T("Transparencia cambiada"), await doc.AdjustImageAsync(page, image.Info, opacity: (float)(1 - value / 100))));
        }
        else
        {
            bool width = box == ImageWidthBox;
            double most = 2 * (width ? PageWidthMm(page) : PageHeightMm(page));
            if (value < MinImageMm || value > most) { Refuse(L.F($"La medida va de {MinImageMm:0} a {most:0} mm.")); return; }
            double scale = value / now, w = image.Info.W, h = image.Info.H;
            bool both = ImageLockRatio.IsChecked == true || ImagePlacing.IsTilted(image.Info.Angle);
            if (width || both) w *= scale;
            if (!width || both) h *= scale;
            await PlaceImageAsync(doc, page, image, image.Info.X, image.Info.Y, w, h, ImagePushBelowCheck.IsChecked == true);
        }

        void Refuse(string why)
        {
            StatusText.Text = why;
            ShowImageMeasures();
        }
    }

    // ---------------------------------------------------------------- Girar

    private async void ImageTurnLeft_Click(object sender, RoutedEventArgs e) => await TurnImageAsync(-90);

    private async void ImageTurnRight_Click(object sender, RoutedEventArgs e) => await TurnImageAsync(90);

    internal async Task TurnImageAsync(double degrees)
    {
        await SettleImageAsync();
        if (_selectedImage is not { } image || _selectedImagePage is not { } page || _imageDoc is not { } doc || Math.Abs(degrees) < 0.01) return;
        await ChangeImageAsync(doc, page, L.T("Girando la imagen…"), L.T("No se pudo girar la imagen."), async () =>
            PlaceNotes(L.T("Imagen girada"), await doc.AdjustImageAsync(page, image.Info, turn: (float)degrees)));
    }

    // ---------------------------------------------------------------- Recortar

    private async void ImageCrop_Click(object sender, RoutedEventArgs e) => await CropImageAsync();

    private void ImageCropCancel_Click(object sender, RoutedEventArgs e) => CancelCrop();

    /// <summary>La primera vez, las esquinas pasan a marcar lo que queda; la segunda lo aplica.</summary>
    internal async Task CropImageAsync()
    {
        await SettleImageAsync();
        if (_selectedImage is not { } image || _selectedImagePage is not { } page || _imageDoc is not { } doc) return;
        if (!_cropping)
        {
            if (ImagePlacing.IsTilted(image.Info.Angle))
            {
                StatusText.Text = L.T("La imagen está inclinada. Póngale giro 0 para recortarla y después inclínela otra vez.");
                return;
            }
            _cropping = true;
            ShowImageTools();
            StatusText.Text = L.T("Recortar: arrastre las esquinas hasta dejar lo que quiere ver. Enter aplica y Esc cancela.");
            return;
        }
        var whole = WholeImage(image, page);
        double left = (image.Left - whole.Left) / whole.Width, top = (image.Top - whole.Top) / whole.Height;
        double right = (whole.Right - image.Left - image.Width) / whole.Width, bottom = (whole.Bottom - image.Top - image.Height) / whole.Height;
        EndCrop();
        ShowImageTools();
        if (Math.Max(Math.Max(left, right), Math.Max(top, bottom)) < 0.002)
        {
            StatusText.Text = L.T("No se recortó nada.");
            return;
        }
        await ChangeImageAsync(doc, page, L.T("Recortando la imagen…"), L.T("No se pudo recortar la imagen."), async () =>
        {
            var result = await doc.AdjustImageAsync(page, image.Info, crop: (Part(left), Part(top), Part(right), Part(bottom)));
            return PlaceNotes(L.T("Imagen recortada"), result) + " " + L.T("Solo cambia lo que se ve: para borrar información, use Proteger → Marcar zonas.");
        });

        static float Part(double value) => (float)Math.Clamp(value, 0, 1);
    }

    private void CancelCrop()
    {
        if (!_cropping) return;
        CancelImageDrag();
        if (_selectedImage is { } image && _selectedImagePage is { } page) PutOverlay(image, WholeImage(image, page));
        EndCrop();
        ShowImageTools();
        StatusText.Text = L.T("Recorte cancelado: la imagen no cambió.");
    }

    private void EndCrop() => _cropping = false;

    private void CancelImageDrag()
    {
        if (_dragImage is not { } image) return;
        PutOverlay(image, _dragImageRect);
        _dragImagePage?.Guides.Clear();
        _dragImage = null;
        _dragImageElement = null;
        Mouse.Capture(null);
        ShowImageMeasures();
    }

    // ---------------------------------------------------------------- Copiar y pegar

    private async void ImageCopy_Click(object sender, RoutedEventArgs e) => await CopyImageAsync();

    private async void ImagePaste_Click(object sender, RoutedEventArgs e) => await PasteImageAsync();

    internal async Task CopyImageAsync()
    {
        await SettleImageAsync();
        if (_selectedImage is not { } image || _selectedImagePage is not { } page || _imageDoc is not { } doc) return;
        try
        {
            var content = await doc.GetImageContentAsync(page, image.Info);
            CopiedImage.Current = new CopiedImage(content, Math.Clamp(image.Info.X + image.Info.W / 2, 0, 1), Math.Clamp(image.Info.Y + image.Info.H / 2, 0, 1), new(doc), page.Index);
            StatusText.Text = L.T("Imagen copiada. Péguela con Ctrl+V en esta página, en otra o en otro documento (Editar → Imágenes).");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            ErrorDialog.Show(this, L.T("No se pudo copiar la imagen."), ex);
        }
        ShowImageTools();
    }

    /// <summary>Pega en la página que se está viendo, en el mismo lugar que tenía; si es la misma página, un poco corrida para que se note.</summary>
    internal async Task PasteImageAsync()
    {
        await SettleImageAsync();
        if (CopiedImage.Current is not { } copied || _imageDoc is not { } doc || doc.Pages.ElementAtOrDefault(doc.CurrentPage - 1) is not { } page) return;
        CancelCrop();
        float aside = copied.From.TryGetTarget(out var from) && from == doc && copied.PageIndex == page.Index ? 0.03f : 0;
        await ChangeImageAsync(doc, page, L.T("Pegando la imagen…"), L.T("No se pudo pegar la imagen."), async () =>
            PlaceNotes(L.T("Imagen pegada"), await doc.PasteImageAsync(page, Math.Min(1, copied.X + aside), Math.Min(1, copied.Y + aside), copied.Content)), selectLast: true);
    }

    // ---------------------------------------------------------------- Guías

    private void ImageGuides_Changed(object sender, RoutedEventArgs e)
    {
        if (IsInitialized) Preferences.ImageGuides = ImageGuidesCheck.IsChecked == true;
    }

    private static List<PlaceBox> AlignTargets(PageViewModel page, ImageOverlay moving) =>
        [.. page.ImageOverlays.Where(i => i != moving).Select(i => new PlaceBox(i.Left, i.Top, i.Width, i.Height))];

    /// <summary>También se alinea con los párrafos, en cuanto el motor los diga: no hace esperar al mouse.</summary>
    private async Task AlignWithTextAsync(DocumentViewModel doc, PageViewModel page, ImageOverlay moving)
    {
        try
        {
            var blocks = await doc.GetTextBlocksAsync(page);
            if (_dragImage != moving) return;
            _alignWith.AddRange(blocks.Select(b => new PlaceBox(b.X * page.DisplayWidth, b.Y * page.DisplayHeight, b.W * page.DisplayWidth, b.H * page.DisplayHeight)));
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException or OperationCanceledException)
        {
            // Sin párrafos, se alinea con las demás imágenes y con la página.
        }
    }

    // ---------------------------------------------------------------- Teclado

    private void FocusTheDocument() => (GetPagesHost() ?? (UIElement)this).Focus();

    /// <summary>Flechas, copiar, pegar, aplicar y cancelar, con una imagen elegida. No dentro de un cuadro donde se escribe.</summary>
    internal bool HandleImageKey(Key key, ModifierKeys modifiers, IInputElement? focus)
    {
        if (!InImageEdit || focus is TextBoxBase or ComboBox or MenuBase or MenuItem) return false;
        if (modifiers == ModifierKeys.Control && key == Key.C && _selectedImage is not null) { _ = CopyImageAsync(); return true; }
        if (modifiers == ModifierKeys.Control && key == Key.V && CopiedImage.Current is not null) { _ = PasteImageAsync(); return true; }
        if (key == Key.Escape && _dragImage is not null)
        {
            CancelImageDrag();
            StatusText.Text = L.T("La imagen quedó donde estaba.");
            return true;
        }
        if (key == Key.Escape && _cropping) { CancelCrop(); return true; }
        if (key == Key.Enter && _cropping && focus is not ButtonBase) { _ = CropImageAsync(); return true; }
        if (_selectedImage is null || _dragImage is not null || modifiers is not (ModifierKeys.None or ModifierKeys.Shift) || !KeysAreForTheDocument(focus)) return false;
        double step = modifiers == ModifierKeys.Shift ? BigNudgeMm : NudgeMm;
        switch (key)
        {
            case Key.Left: NudgeImage(-step, 0); return true;
            case Key.Right: NudgeImage(step, 0); return true;
            case Key.Up: NudgeImage(0, -step); return true;
            case Key.Down: NudgeImage(0, step); return true;
            default: return false;
        }
    }

    /// <summary>Mueve el marco enseguida; el documento cambia al soltar la tecla, para que mantenerla apretada sea un solo paso de deshacer.</summary>
    private void NudgeImage(double mmX, double mmY)
    {
        if (_cropping || _selectedImage is not { } image || _selectedImagePage is not { } page || page.DisplayWidth <= 0) return;
        double x = mmX / PageWidthMm(page), y = mmY / PageHeightMm(page);
        // Su centro no sale de la página: más allá no habría cómo traerla de vuelta.
        double centerX = image.Info.X + image.Info.W / 2 + _nudge.X + x, centerY = image.Info.Y + image.Info.H / 2 + _nudge.Y + y;
        if (centerX is < 0 or > 1 || centerY is < 0 or > 1) return;
        _arrowHeld = true;
        _nudge = (_nudge.X + x, _nudge.Y + y);
        image.Left += x * page.DisplayWidth;
        image.Top += y * page.DisplayHeight;
    }

    private void Window_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down) ReleaseArrow();
    }

    /// <summary>También al cambiar de ventana con la tecla apretada, porque ahí no se sabrá cuándo se soltó.</summary>
    internal void ReleaseArrow()
    {
        if (!_arrowHeld) return;
        _arrowHeld = false;
        _ = CommitNudgeAsync();
    }

    private async Task CommitNudgeAsync()
    {
        if (_nudging) return;
        _nudging = true;
        try
        {
            while (_nudge != default && !_arrowHeld)
            {
                while (_movingImage) await _imageWork;
                if (_selectedImage is not { } image || _selectedImagePage is not { } page || _imageDoc is not { } doc) break;
                var (x, y) = _nudge;
                _nudge = default;
                await PlaceImageAsync(doc, page, image, image.Info.X + x, image.Info.Y + y, image.Info.W, image.Info.H, pushBelow: false);
            }
        }
        finally
        {
            _nudging = false;
        }
    }
}
