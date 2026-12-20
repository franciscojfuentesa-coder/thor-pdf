using ThorPdf.Core.Ipc;

namespace ThorPdf.App.ViewModels;

/// <summary>Imagen movible marcada sobre la página en Editar → Imágenes (se arrastra o se cambia de tamaño).</summary>
public sealed class ImageOverlay : ObservableObject
{
    public ImageOverlay(PageImageInfo info, int pageIndex)
    {
        Info = info;
        PageIndex = pageIndex;
    }

    public PageImageInfo Info { get; }
    public int PageIndex { get; }

    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    private double _left, _top, _width, _height;
    public double Left { get => _left; set => Set(ref _left, value); }
    public double Top { get => _top; set => Set(ref _top, value); }
    public double Width { get => _width; set => Set(ref _width, Math.Max(4, value)); }
    public double Height { get => _height; set => Set(ref _height, Math.Max(4, value)); }

    public void Layout(double displayWidth, double displayHeight)
    {
        Left = Info.X * displayWidth;
        Top = Info.Y * displayHeight;
        Width = Info.W * displayWidth;
        Height = Info.H * displayHeight;
    }
}
