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

    /// <summary>Entradas máximas del índice (marcadores) de un documento.</summary>
    public const int MaxOutlineItems = 10_000;

    /// <summary>Profundidad máxima del índice; protege frente a estructuras cíclicas.</summary>
    public const int MaxOutlineDepth = 32;

    /// <summary>Longitud máxima de un texto de búsqueda.</summary>
    public const int MaxSearchQueryChars = 256;

    /// <summary>Rectángulos de resaltado máximos por página.</summary>
    public const int MaxSearchRectsPerPage = 20_000;

    /// <summary>Coincidencias por página que llevan el texto que las rodea.</summary>
    public const int MaxSearchExcerptsPerPage = 2_000;

    /// <summary>Longitud máxima de ese texto.</summary>
    public const int MaxSearchExcerptChars = 512;

    /// <summary>Coincidencias en todo un documento: al llegar, la búsqueda se detiene y pide algo más preciso.</summary>
    public const int MaxSearchMatches = 100_000;

    /// <summary>Resultados con texto en la lista; las demás coincidencias se recorren igual con «Siguiente».</summary>
    public const int MaxSearchListed = 5_000;

    /// <summary>Propiedades de documento máximas por respuesta.</summary>
    public const int MaxProperties = 64;

    /// <summary>Enlaces máximos por página.</summary>
    public const int MaxLinksPerPage = 2_000;

    /// <summary>Longitud máxima de una URL de enlace.</summary>
    public const int MaxUriChars = 4_096;

    /// <summary>Adjuntos máximos listados por documento.</summary>
    public const int MaxAttachments = 1_000;

    /// <summary>Tamaño máximo de un adjunto que se puede extraer (200 MiB, dentro de la trama máxima de respuesta).</summary>
    public const int MaxAttachmentBytes = 200 * 1024 * 1024;

    /// <summary>Memoria máxima del proceso trabajador (Job Object).</summary>
    public const long WorkerMemoryLimitBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>Tiempo máximo de una solicitud al trabajador antes de terminarlo.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Tiempo máximo para abrir un documento grande.</summary>
    public static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Rectángulos por anotación de marcado (resaltar, subrayar, tachar).</summary>
    public const int MaxMarkupRects = 2_000;

    /// <summary>Trazos por dibujo a mano alzada y puntos por trazo.</summary>
    public const int MaxInkStrokes = 64;
    public const int MaxInkPoints = 5_000;

    /// <summary>Firma manuscrita: trazos y puntos en total.</summary>
    public const int MaxSignatureStrokes = 200;
    public const int MaxSignaturePoints = 50_000;

    /// <summary>Campos de formulario que se listan y opciones por campo.</summary>
    public const int MaxFormFields = 5_000;

    /// <summary>Párrafos editables por página y largo máximo de un párrafo (editar texto).</summary>
    public const int MaxTextBlocks = 3_000;
    public const int MaxTextBlockChars = 20_000;
    public const int MaxFontBytes = 40 * 1024 * 1024;

    /// <summary>Imagen que reemplaza a otra en una página (Editar → Imágenes → Reemplazar).</summary>
    public const int MaxImageBytes = 100 * 1024 * 1024;

    /// <summary>Al comprimir: resolución de las imágenes, en ppp, y calidad JPEG.</summary>
    public const int MinCompressDpi = 50, MaxCompressDpi = 600, MinCompressQuality = 20, MaxCompressQuality = 95;

    /// <summary>Campos propuestos o creados de una vez en una página (identificar formularios).</summary>
    public const int MaxProposedFields = 2_000;

    /// <summary>Largo máximo del nombre de un campo creado por THOR (y de su grupo u opción).</summary>
    public const int MaxFieldNameChars = 120;
    public const int MaxFieldOptions = 1_000;
    public const int MaxFieldValueChars = 20_000;

    /// <summary>Comentarios que se listan en el panel (todo el documento).</summary>
    public const int MaxListedAnnotations = 20_000;

    /// <summary>Comentarios que se resuelven de una vez.</summary>
    public const int MaxBatchComments = 5_000;

    /// <summary>Largo máximo del texto de una nota.</summary>
    public const int MaxNoteChars = 100_000;

    /// <summary>
    /// Texto de comentarios que se envía de una vez al listar el documento. Pasado este total, de los que siguen solo va el
    /// principio (<see cref="Ipc.AnnotationInfo.Incomplete"/>): al abrir uno se lee entero.
    /// </summary>
    public const int MaxListedNoteChars = 16_000_000;

    /// <summary>Nombre del autor de una nota.</summary>
    public const int MaxAuthorChars = 200;

    /// <summary>Cuadro de texto libre: su apariencia se guarda como trazos vectoriales, así que se limita el tamaño.</summary>
    public const int MaxFreeTextChars = 2_000;

    /// <summary>Zonas a ocultar (redacción) en una sola operación.</summary>
    public const int MaxRedactAreas = 2_000;

    /// <summary>Crear PDF desde imágenes: cantidad de imágenes y píxeles por imagen ya decodificada.</summary>
    public const int MaxImagesPerPdf = 500;

    /// <summary>Texto máximo por traducción (unas 6-8 páginas de texto corrido).</summary>
    public const int MaxTranslateChars = 30_000;

    /// <summary>Palabras con posición por página para convertir a Excel, Word o PowerPoint.</summary>
    public const int MaxLayoutWords = 40_000;
    public const int MaxLayoutWordChars = 256;

    /// <summary>Líneas, fondos, dibujos e imágenes que se entregan de una página al convertirla, y estilos de letra distintos.</summary>
    public const int MaxContentShapes = 20_000;
    public const int MaxContentStyles = 2_000;
    public const int MaxFontNameChars = 256;
    public const long MaxImagePixels = 120_000_000;

    /// <summary>Lado máximo de una imagen que se recorta o se copia entre documentos.</summary>
    public const int MaxImageSide = 60_000;
    public const float MinFreeTextSize = 6;
    public const float MaxFreeTextSize = 72;

    /// <summary>Documentos adicionales (para combinar) que puede cargar un trabajador a la vez.</summary>
    public const int MaxSources = 64;

    /// <summary>Tiempo máximo para generar un documento nuevo (organizar, combinar, dividir).</summary>
    public static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(5);
}
