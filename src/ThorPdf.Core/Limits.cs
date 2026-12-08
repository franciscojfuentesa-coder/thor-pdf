namespace ThorPdf.Core;

/// <summary>
/// Límites duros aplicados a toda entrada no confiable. El broker y el trabajador
/// los comprueban por separado (defensa en profundidad).
/// </summary>
public static class Limits
{
    /// <summary>Tamaño máximo de un documento que se acepta abrir (512 MiB).</summary>
    public const int MaxDocumentBytes = 512 * 1024 * 1024;

    /// <summary>Tamaño máximo de una trama IPC: documento + margen para cabeceras.</summary>
    public const int MaxFramePayloadBytes = MaxDocumentBytes + 64 * 1024;

    /// <summary>Trama máxima que el broker acepta de un trabajador (mapa de bits más grande + margen).</summary>
    public const int MaxResponsePayloadBytes = MaxBitmapPixels * 4 + 64 * 1024;

    /// <summary>Número máximo de páginas aceptado en un documento.</summary>
    public const int MaxPages = 100_000;

    /// <summary>Lado máximo de un mapa de bits renderizado, en píxeles.</summary>
    public const int MaxBitmapDimension = 16_384;

    /// <summary>Píxeles máximos por mapa de bits (aprox. 8000 x 8000).</summary>
    public const int MaxBitmapPixels = 64_000_000;

    /// <summary>Longitud máxima de una contraseña de documento, en caracteres.</summary>
    public const int MaxPasswordChars = 1_024;

    /// <summary>Caracteres máximos de texto extraído por página.</summary>
    public const int MaxPageTextChars = 2_000_000;

    /// <summary>Longitud máxima de un mensaje de error o de estado.</summary>
    public const int MaxMessageChars = 8_192;

    /// <summary>Tamaño máximo de página aceptado, en puntos (200 pulgadas, límite de ISO 32000).</summary>
    public const float MaxPageSizePoints = 14_400f;

    /// <summary>Memoria máxima del proceso trabajador (Job Object).</summary>
    public const long WorkerMemoryLimitBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>Tiempo máximo de una solicitud al trabajador antes de terminarlo.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Tiempo máximo para abrir un documento grande.</summary>
    public static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(60);
}
