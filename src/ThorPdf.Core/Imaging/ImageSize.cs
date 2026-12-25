namespace ThorPdf.Core.Imaging;

/// <summary>Cuántos píxeles mide una página a cierta resolución.</summary>
public static class ImageSize
{
    public const int MinDpi = 36, MaxDpi = 1200;

    /// <returns>El tamaño y la resolución que de verdad resulta: menor que la pedida si la imagen pasaría del máximo que puede dibujar el motor.</returns>
    public static (int Width, int Height, double Dpi) Of(double widthPt, double heightPt, int dpi)
    {
        double scale = dpi / 72.0, pixels = widthPt * scale * heightPt * scale;
        if (pixels > Limits.MaxBitmapPixels) scale *= Math.Sqrt(Limits.MaxBitmapPixels / pixels);
        scale = Math.Min(scale, Limits.MaxBitmapDimension / Math.Max(widthPt, heightPt));
        int w = Math.Max(1, (int)(widthPt * scale + 1e-6)), h = Math.Max(1, (int)(heightPt * scale + 1e-6));
        return (w, h, scale * 72);
    }
}
