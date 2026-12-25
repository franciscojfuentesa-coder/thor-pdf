namespace ThorPdf.Core.Pages;

/// <summary>Un recuadro de la página tal como se ve, desde arriba a la izquierda. La unidad la pone quien lo usa: puntos de pantalla o fracciones.</summary>
public readonly record struct PlaceBox(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
    public double CenterX => Left + Width / 2;
    public double CenterY => Top + Height / 2;
}

/// <summary>Línea que muestra con qué quedó alineada una imagen.</summary>
public readonly record struct GuideLine(double X1, double Y1, double X2, double Y2);

/// <summary>Las cuentas de acomodar una imagen con el mouse, los dedos o el teclado: cambiar su tamaño, recortarla y alinearla. Sin nada de Windows.</summary>
public static class ImagePlacing
{
    /// <summary>
    /// El recuadro al arrastrar una esquina (<paramref name="west"/> y <paramref name="north"/> dicen cuál): la opuesta no se mueve. Conservando la
    /// proporción manda el lado que más creció.
    /// </summary>
    public static PlaceBox Resize(PlaceBox from, bool west, bool north, double dx, double dy, bool keepRatio, double min)
    {
        double width = Math.Max(min, from.Width + (west ? -dx : dx)), height = Math.Max(min, from.Height + (north ? -dy : dy));
        if (keepRatio && from.Width > 0 && from.Height > 0)
        {
            double scale = Math.Max(width / from.Width, height / from.Height);
            (width, height) = (from.Width * scale, from.Height * scale);
        }
        return new PlaceBox(west ? from.Right - width : from.Left, north ? from.Bottom - height : from.Top, width, height);
    }

    /// <summary>El recorte al arrastrar una esquina de lo que quedaría: nunca sale de la imagen entera ni la deja sin nada.</summary>
    public static PlaceBox Crop(PlaceBox whole, PlaceBox from, bool west, bool north, double dx, double dy, double min)
    {
        double left = from.Left, top = from.Top, right = from.Right, bottom = from.Bottom;
        if (west) left = Math.Clamp(left + dx, whole.Left, Math.Max(whole.Left, right - min));
        else right = Math.Clamp(right + dx, Math.Min(whole.Right, left + min), whole.Right);
        if (north) top = Math.Clamp(top + dy, whole.Top, Math.Max(whole.Top, bottom - min));
        else bottom = Math.Clamp(bottom + dy, Math.Min(whole.Bottom, top + min), whole.Bottom);
        return new PlaceBox(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// Acerca el recuadro a la alineación más próxima, por separado a lo ancho y a lo alto: sus bordes y su centro con los de los demás, y el centro de la
    /// página. El umbral va en la misma unidad que los recuadros: en puntos de pantalla se siente igual con cualquier ampliación.
    /// </summary>
    public static (PlaceBox Box, List<GuideLine> Guides) Align(PlaceBox moving, IReadOnlyList<PlaceBox> others, double pageWidth, double pageHeight, double threshold)
    {
        var guides = new List<GuideLine>(2);
        var page = new PlaceBox(0, 0, pageWidth, pageHeight);
        double[] mineX = [moving.Left, moving.CenterX, moving.Right], mineY = [moving.Top, moving.CenterY, moving.Bottom];
        double shiftX = 0, shiftY = 0, nearX = threshold, nearY = threshold, atX = 0, atY = 0;
        PlaceBox? withX = null, withY = null;

        Try(mineX[1], page.CenterX, page, ref nearX, ref shiftX, ref atX, ref withX);
        Try(mineY[1], page.CenterY, page, ref nearY, ref shiftY, ref atY, ref withY);
        foreach (var other in others)
        {
            foreach (double mine in mineX)
            {
                foreach (double theirs in (ReadOnlySpan<double>)[other.Left, other.CenterX, other.Right]) Try(mine, theirs, other, ref nearX, ref shiftX, ref atX, ref withX);
            }
            foreach (double mine in mineY)
            {
                foreach (double theirs in (ReadOnlySpan<double>)[other.Top, other.CenterY, other.Bottom]) Try(mine, theirs, other, ref nearY, ref shiftY, ref atY, ref withY);
            }
        }

        var box = moving with { Left = moving.Left + shiftX, Top = moving.Top + shiftY };
        if (withX is { } x) guides.Add(new GuideLine(atX, Math.Min(x.Top, box.Top), atX, Math.Max(x.Bottom, box.Bottom)));
        if (withY is { } y) guides.Add(new GuideLine(Math.Min(y.Left, box.Left), atY, Math.Max(y.Right, box.Right), atY));
        return (box, guides);

        static void Try(double mine, double theirs, PlaceBox other, ref double near, ref double shift, ref double at, ref PlaceBox? with)
        {
            double distance = Math.Abs(theirs - mine);
            if (distance >= near) return;
            (near, shift, at, with) = (distance, theirs - mine, theirs, other);
        }
    }

    /// <summary>Un ángulo entre −180 y 180 grados.</summary>
    public static double Normal(double degrees)
    {
        degrees -= 360 * Math.Round(degrees / 360);
        return degrees == -180 ? 180 : degrees;
    }

    /// <summary>La imagen está inclinada: no quedó en un cuarto de vuelta exacto, y su marco es más grande que ella.</summary>
    public static bool IsTilted(double degrees) => Math.Abs(degrees - 90 * Math.Round(degrees / 90)) > 0.05;
}
