using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Imaging;

/// <summary>El tamaño de la hoja y el lugar de la imagen en ella, en puntos y tal como se ve. Nunca se recorta ni se deforma.</summary>
public readonly record struct ImagePageLayout(double PageWidth, double PageHeight, double X, double Y, double Width, double Height)
{
    private const double A4W = 595.28, A4H = 841.89, LetterW = 612, LetterH = 792, OficioW = 612, OficioH = 935.43;

    /// <param name="imageW">Ancho de la imagen ya girada, en puntos según su resolución.</param>
    /// <param name="imageH">Alto, igual.</param>
    public static ImagePageLayout Of(double imageW, double imageH, ImagePageSize size, ImagePageSide side, double margin)
    {
        if (size == ImagePageSize.Image)
        {
            // Tamaño real según su resolución, sin pasar de un A4 (las fotos de teléfono dirían 1,4 m de ancho).
            bool lying = imageW > imageH;
            double s = Math.Min(1, Math.Min((lying ? A4H : A4W) / imageW, (lying ? A4W : A4H) / imageH));
            return new ImagePageLayout(imageW * s + 2 * margin, imageH * s + 2 * margin, margin, margin, imageW * s, imageH * s);
        }
        var (w, h) = size switch { ImagePageSize.Letter => (LetterW, LetterH), ImagePageSize.Oficio => (OficioW, OficioH), _ => (A4W, A4H) };
        if (side switch { ImagePageSide.Portrait => false, ImagePageSide.Landscape => true, _ => imageW > imageH }) (w, h) = (h, w);
        double scale = Math.Min(Math.Max(10, w - 2 * margin) / imageW, Math.Max(10, h - 2 * margin) / imageH);
        return new ImagePageLayout(w, h, (w - imageW * scale) / 2, (h - imageH * scale) / 2, imageW * scale, imageH * scale);
    }
}
