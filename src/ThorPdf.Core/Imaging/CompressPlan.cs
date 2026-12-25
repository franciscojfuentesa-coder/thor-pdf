using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Imaging;

/// <summary>
/// Con qué valores se prueba cada imagen. Se prueban todos los que permite lo pedido y queda el más pequeño: bajar la calidad no siempre achica, y así pedir más
/// compresión nunca puede dar un archivo más pesado que pedir menos.
/// </summary>
public static class CompressPlan
{
    /// <summary>De mejor a peor.</summary>
    public static readonly CompressRequest[] Steps =
        [new(200, 85, Again: true), new(150, 75, Again: true), new(120, 68, Again: true), new(100, 60, Again: true), new(85, 50, Again: true), new(72, 40, Again: true)];

    /// <summary>Los valores que se prueban, de mejor a peor; el último es lo pedido, y ninguno baja de ahí.</summary>
    public static CompressRequest[] Ladder(CompressRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var last = request with { MaxBytes = 0 };
        return [.. Steps.Select(s => s with { Again = request.Again }).Where(s => s != last && s.MaxDpi >= request.MaxDpi && s.Quality >= request.Quality), last];
    }
}
