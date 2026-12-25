namespace ThorPdf.Core.Reading;

/// <summary>Cómo se eligió el tamaño: un porcentaje fijo o encajado, que se calcula de nuevo si la ventana mide otra cosa.</summary>
public enum ZoomFit
{
    None = 0,
    Width = 1,
    Whole = 2,
}

/// <summary>
/// Un lugar de lectura que no depende del tamaño de la ventana: qué página toca el borde superior de la vista y en qué parte de ella.
/// </summary>
/// <param name="Page">Página, desde 1.</param>
/// <param name="Top">Parte de la página que ya quedó arriba del borde (0: se ve justo desde su comienzo; 1: ya pasó entera; negativo: se ve el margen de arriba).</param>
/// <param name="Left">Centro de la vista a lo ancho, como parte del total (0,5: centrada).</param>
/// <param name="Mode">Modo de vista (continua, una, dos, libro).</param>
/// <param name="Rotation">Giro de la vista, en cuartos de vuelta.</param>
public sealed record ReadingPlace(int Page, double Top, double Left, double Zoom, ZoomFit Fit, int Mode, int Rotation)
{
    /// <summary>Lo más alto que se guarda: el margen que queda sobre la página cuando se ve desde su comienzo.</summary>
    public const double Highest = -0.1;

    /// <summary>
    /// Viene de un archivo que cualquiera pudo cambiar: se acepta solo si tiene sentido para un documento de esa cantidad de páginas.
    /// </summary>
    public bool IsValid(int pageCount) =>
        Page >= 1 && Page <= pageCount && double.IsFinite(Top) && Top is >= Highest and <= 1 && double.IsFinite(Left) && Left is >= 0 and <= 1 &&
        double.IsFinite(Zoom) && Zoom is >= 0.01 and <= 64 && Enum.IsDefined(Fit) && Mode is >= 0 and <= 3 && Rotation is >= 0 and <= 3;

    /// <summary>Páginas de distancia, contando la parte de cada una.</summary>
    public double DistanceTo(ReadingPlace other) => Math.Abs(Page + Top - other.Page - other.Top);
}
