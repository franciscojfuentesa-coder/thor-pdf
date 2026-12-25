using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Imaging;

/// <summary>Lo que salió al buscar un tamaño.</summary>
/// <param name="Fits">Cabe en el máximo pedido. Si no, <paramref name="Best"/> es lo más pequeño que se logró.</param>
public sealed record CompressOutcome<T>(T Best, CompressRequest Used, bool Fits, int Attempts);

/// <summary>
/// Llegar a un tamaño comprimiendo solo imágenes. Son pocos pasos, de mejor a peor, y se busca por mitades: a lo más <see cref="MaxAttempts"/> intentos,
/// midiendo cada archivo de verdad. Nunca convierte páginas en fotos: si no cabe, se dice.
/// </summary>
public static class CompressPlan
{
    public static readonly CompressRequest[] Steps =
        [new(200, 85, Again: true), new(150, 75, Again: true), new(120, 68, Again: true), new(100, 60, Again: true), new(85, 50, Again: true), new(72, 40, Again: true)];

    public const int MaxAttempts = 3;

    /// <param name="lowest">Hasta qué paso se puede bajar la calidad.</param>
    /// <param name="attempt">Comprime con esos valores. Puede lanzar para cancelar.</param>
    /// <returns>El de mejor calidad que cabe, o el más pequeño si ninguno cabe.</returns>
    public static async Task<CompressOutcome<T>> FitAsync<T>(long maxBytes, int lowest, Func<CompressRequest, Task<T>> attempt, Func<T, long> size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(lowest);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(lowest, Steps.Length);
        CompressOutcome<T>? best = null;
        int low = 0, high = lowest;
        for (int attempts = 1; low <= high; attempts++)
        {
            int step = (low + high) / 2;
            var made = await attempt(Steps[step]);
            long bytes = size(made);
            bool fits = bytes <= maxBytes;
            // Si cabe, es de mejor calidad que el anterior que cabía: la búsqueda solo vuelve hacia arriba.
            if (best is null || fits || (!best.Fits && bytes < size(best.Best))) best = new CompressOutcome<T>(made, Steps[step], fits, attempts);
            else best = best with { Attempts = attempts };
            if (fits) high = step - 1;
            else low = step + 1;
        }
        return best!;
    }
}
