using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using ThorPdf.Core;

namespace ThorPdf.App;

/// <summary>
/// Lo que se está haciendo con el ratón sobre la página y la figura provisional que lo muestra. Aquí está la única forma de ponerla y de quitarla.
/// </summary>
/// <remarks>
/// Soltar o tomar el ratón hace que WPF avise en ese mismo instante dónde está el cursor: el aviso de movimiento llega <b>antes</b> de que la llamada termine. Al terminar de mover un
/// comentario se quitaba la figura, se soltaba el ratón y recién después se olvidaba lo que se arrastraba; si la mano seguía moviéndose, ese aviso empezaba otro arrastre y ponía otra
/// figura que ya nadie recordaba. Quedaba sobre la página, fuera del documento, hasta cerrarlo. Por eso, siempre: primero olvidar, después quitar y al final soltar el ratón.
/// </remarks>
public partial class MainWindow
{
    private static void ShowPreview(Panel panel, Shape preview)
    {
        preview.IsHitTestVisible = false;
        preview.HorizontalAlignment = HorizontalAlignment.Left;
        preview.VerticalAlignment = VerticalAlignment.Top;
        panel.Children.Add(preview);
    }

    private static void RemovePreview(Shape? preview)
    {
        if (preview?.Parent is Panel panel) panel.Children.Remove(preview);
    }

    /// <summary>Olvida el arrastre de un comentario, quita su figura y suelta el ratón, en ese orden. El documento no cambia.</summary>
    /// <returns>Falso si no se arrastraba nada.</returns>
    private bool CancelMove()
    {
        if (_moveBorder is not { } border) return false;
        var preview = _movePreview;
        _movePreview = null;
        _moveBorder = null;
        _moveDoc = null;
        _movePage = null;
        _moveInfo = null;
        _moveDragging = false;
        RemovePreview(preview);
        border.ReleaseMouseCapture();
        return true;
    }

    private void CancelDrawing()
    {
        var (border, preview) = (_drawBorder, _drawPreview);
        _drawPreview = null;
        _drawBorder = null;
        _drawPage = null;
        _drawDoc = null;
        _drawPoints.Clear();
        RemovePreview(preview);
        border?.ReleaseMouseCapture();
    }

    /// <summary>El párrafo vuelve adonde estaba.</summary>
    private bool CancelTextDrag()
    {
        if (_dragText is not { } block) return false;
        var page = _dragTextPage;
        _dragText = null;
        _dragTextPage = null;
        _dragTextElement = null;
        page?.Guides.Clear();
        block.IsDragging = false;
        block.MoveTo(_dragTextOrigin.X, _dragTextOrigin.Y);
        Mouse.Capture(null);
        return true;
    }

    private void CancelTextSelection()
    {
        var border = _dragBorder;
        _dragBorder = null;
        border?.ReleaseMouseCapture();
    }

    /// <summary>
    /// Termina, sin aplicarlo, lo que se esté arrastrando sobre la página. Va antes de todo lo que cambia lo que se ve debajo: el zoom, la página, la pestaña, la herramienta o el
    /// propio documento. Las medidas de un arrastre son las de la página como estaba al empezar.
    /// </summary>
    private void CancelGestures()
    {
        CancelMove();
        CancelDrawing();
        CancelTextSelection();
        CancelTextDrag();
        CancelImageDrag();
    }

    /// <summary>Esc: cancela el arrastre de un comentario o de un párrafo. Las herramientas de dibujo y las imágenes tienen el suyo.</summary>
    private bool CancelDragWithEsc()
    {
        if (CancelMove()) StatusText.Text = L.T("El comentario quedó donde estaba.");
        else if (CancelTextDrag()) StatusText.Text = L.T("El párrafo quedó donde estaba.");
        else return false;
        return true;
    }

    /// <summary>Otra ventana se quedó con el ratón, o la página salió de la pantalla: soltar el botón ya no se va a saber.</summary>
    private void Page_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (e.OriginalSource != sender) return; // el aviso de algo que está dentro de la página
        if (sender == _moveBorder) CancelMove();
        if (sender == _drawBorder) CancelDrawing();
        if (sender == _dragBorder) CancelTextSelection();
    }

    // Los marcos de párrafos e imágenes sueltan el ratón antes de aplicar el cambio: con el botón ya suelto no se perdió nada.
    private void TextGrip_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) CancelTextDrag();
    }

    private void ImageOverlay_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) CancelImageDrag();
    }

    /// <summary>La página cambió de tamaño en pantalla sin pasar por <see cref="ApplyZoom"/> (al girarla, por ejemplo).</summary>
    private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender == _moveBorder) CancelMove();
        if (sender == _drawBorder) CancelDrawing();
    }

    private void ApplyZoom(ViewModels.DocumentViewModel doc, double zoom)
    {
        CancelGestures();
        doc.SetZoom(zoom);
    }
}
