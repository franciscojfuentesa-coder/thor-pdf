using System.Buffers.Binary;
using System.Text;
using ThorPdf.Core.Pages;

namespace ThorPdf.Core.Ipc;

public sealed record OpenDocumentRequest(byte[] Data, string? Password);

/// <summary>
/// Abrir el PDF leyéndolo del disco a medida que se necesita, en vez de recibirlo entero: <see cref="Handle"/> es un
/// identificador de solo lectura de ese único archivo, que la ventana duplicó en el proceso del motor (el motor sigue
/// sin poder abrir archivos por su ruta). Así un PDF de cientos de MB no ocupa su tamaño en memoria.
/// </summary>
public sealed record OpenFileHandleRequest(long Handle, long Length, string? Password);

public readonly record struct PageSize(float WidthPt, float HeightPt);

/// <summary>Gira una página del documento abierto en cuartos de vuelta (−1, 1 o 2), sin guardar todavía.</summary>
public sealed record RotatePageRequest(int PageIndex, int QuarterTurns);

/// <summary>Tipo de campo al identificar formularios a partir de cuadros dibujados.</summary>
public enum FormFieldKind { Text = 0, CheckBox = 1, Radio = 2 }

/// <summary>
/// Campo propuesto (identificado en la página o dibujado por el usuario). X, Y, W y H son relativos a la página tal
/// como se ve (0..1, origen arriba a la izquierda). En una opción, <see cref="Group"/> es la pregunta («Horario
/// preferido») y <see cref="Option"/> la respuesta («Mañana»).
/// </summary>
public sealed record FormFieldProposal(FormFieldKind Kind, float X, float Y, float W, float H, string Name,
    string Group = "", string Option = "", bool Required = false, int Page = 0);

/// <summary>
/// Párrafo de texto editable de una página (Editar → Editar texto). X, Y, W y H son relativos a la página tal como se
/// ve (0..1, origen arriba a la izquierda). <see cref="Id"/> es su orden en la página: se vuelve a calcular al editar
/// y se compara con <see cref="Text"/> para no tocar otro párrafo si la página cambió.
/// </summary>
public sealed record TextBlockInfo(int Id, float X, float Y, float W, float H, string Text, string FontName, float FontSize,
    uint Rgb, bool Bold, bool Italic, int Lines, bool MixedStyles);

/// <summary>
/// Editar un párrafo. <see cref="FallbackFont"/> es el archivo de una fuente de Windows (lo lee la ventana: el motor no
/// tiene acceso a archivos) que se incrusta solo si la fuente original no tiene todas las letras nuevas.
/// </summary>
public sealed record ReplaceTextRequest(int PageIndex, int BlockId, string OriginalText, string NewText,
    string FallbackName = "", byte[]? FallbackFont = null, bool PushBelow = true)
{
    /// <summary>La fuente de reemplazo solo para las letras que faltan: el resto del párrafo conserva la suya.</summary>
    public bool OnlyMissing { get; init; }
}

/// <summary>Pregunta, antes de escribir, si la fuente de un párrafo tiene las letras de un texto. No cambia nada.</summary>
public sealed record CheckLettersRequest(int PageIndex, int BlockId, string Text);

/// <summary>Las letras que faltan, sin repetir (vacío: ninguna), y si la fuente viene incompleta dentro del PDF: solo con las letras que se usaron.</summary>
public sealed record CheckLettersResult(string Missing, bool Partial);

/// <summary>Resultado de editar un párrafo: fuente usada si la original no tenía las letras, y líneas antes y después.</summary>
public sealed record TextEditResult(string SubstituteFont, int OriginalLines, int NewLines, bool Undoable = true,
    int MovedBelow = 0, bool NoRoom = false, int UndoDepth = 0);

/// <summary>Reemplazar una imagen por otra (JPG, PNG…), que se ajusta sin deformarse al mismo recuadro.</summary>
public sealed record ReplaceImageRequest(int PageIndex, int Id, PageImageInfo From, byte[] Data);

/// <summary>Mover un párrafo: su esquina superior izquierda va a (X, Y), relativos a la página tal como se ve.</summary>
public sealed record MoveTextRequest(int PageIndex, int BlockId, string OriginalText, float X, float Y, bool PushBelow = true);

/// <summary>
/// Escribir texto nuevo en la página desde (X, Y) con el ancho W (relativos). El estilo es el de un párrafo cercano
/// (<see cref="StyleBlockId"/>, −1 si no hay) y, si su fuente no tiene las letras, la de Windows que envía la ventana.
/// </summary>
public sealed record AddTextRequest(int PageIndex, float X, float Y, float W, string Text, float FontSize, uint Rgb,
    int StyleBlockId = -1, string FallbackName = "", byte[]? FallbackFont = null, bool PushBelow = true)
{
    public bool OnlyMissing { get; init; }
}

/// <summary>Poner una imagen nueva con su esquina superior izquierda en (X, Y) y como máximo el ancho MaxW (relativos).</summary>
public sealed record AddImageRequest(int PageIndex, float X, float Y, float MaxW, byte[] Data, bool PushBelow = true);

/// <summary>Resultado de mover o agregar algo: si se corrió lo de abajo, si no cupo y si la imagen se achicó para caber.</summary>
public sealed record PlaceResult(bool Undoable, int MovedBelow = 0, bool NoRoom = false, bool Shrunk = false, string SubstituteFont = "",
    int UndoDepth = 0);

/// <summary>Imagen movible de una página (Editar → Imágenes), relativa a la página tal como se ve (0..1).</summary>
/// <param name="Angle">Cuánto está girada, en grados y como las agujas del reloj, tal como se ve (−180 a 180).</param>
/// <param name="Opacity">De 0 (invisible) a 1 (sin transparencia).</param>
public sealed record PageImageInfo(int Id, float X, float Y, float W, float H, float Angle = 0, float Opacity = 1);

/// <summary>
/// Girar, recortar o hacer transparente una imagen, sin mover lo demás. El recorte va en partes de su recuadro (0 a 1), tal como se ve, y se aplica
/// antes que el giro.
/// </summary>
/// <param name="Turn">Cuánto girar desde como está, en grados y como las agujas del reloj, alrededor de su centro.</param>
/// <param name="Opacity">La transparencia nueva, o −1 para dejarla como está.</param>
public sealed record AdjustImageRequest(int PageIndex, PageImageInfo From, float Turn = 0, float Opacity = -1, float Left = 0, float Top = 0, float Right = 0, float Bottom = 0);

/// <summary>Una imagen copiada de un documento: sus datos y cómo se veía (tamaño, giro e inclinación, en puntos y con el eje Y hacia arriba).</summary>
/// <param name="IsJpeg">El JPEG original tal cual; si no, los píxeles BGRA comprimidos sin pérdida (zlib).</param>
public sealed record ImageContent(bool IsJpeg, int Width, int Height, byte[] Data, float A, float B, float C, float D, float Opacity);

/// <summary>Poner una imagen copiada con su centro en (X, Y), relativos a la página tal como se ve. Si no cabe, se achica.</summary>
public sealed record PasteImageRequest(int PageIndex, float X, float Y, ImageContent Image);

/// <summary>Mover o cambiar el tamaño de una imagen: de dónde estaba (para comprobar que es la misma) a dónde va.</summary>
public sealed record MoveImageRequest(int PageIndex, int Id, PageImageInfo From, float X, float Y, float W, float H, bool PushBelow = true);

/// <summary>Campos a crear, cada uno en su página (puede haber varias).</summary>
public sealed record AddFormFieldsRequest(FormFieldProposal[] Fields);

/// <summary>
/// CanAssemble: el autor permite reorganizar páginas (sin cifrar, o con permiso de modificar/ensamblar).
/// CanAnnotate: el autor permite añadir comentarios (sin cifrar, o con permiso de anotar).
/// CanCopy: el autor permite copiar el contenido (sin cifrar, con ese permiso o abierto con la contraseña de permisos). Sin él no se convierte.
/// CanPrint, CanPrintSharp: el autor permite imprimir, y hacerlo en alta calidad.
/// </summary>
public sealed record DocumentInfo(int PageCount, PageSize[] Pages, bool CanAssemble = true, bool CanAnnotate = true,
    bool CanFillForms = true, FormKind Form = FormKind.None, bool IsEncrypted = false, bool IsSigned = false, bool CanCopy = true,
    bool CanPrint = true, bool CanPrintSharp = true);

/// <summary>
/// Proteger con contraseña (AES-256). OpenPassword vacío: se abre sin contraseña pero con los permisos indicados.
/// PermissionsPassword vacío: el motor genera una aleatoria (los permisos no se podrán cambiar después).
/// </summary>
public sealed record ProtectRequest(string OpenPassword, string PermissionsPassword, bool AllowPrint, bool AllowCopy,
    bool AllowModify, bool AllowAnnotate, bool AllowAssemble, bool AllowFillForms);

/// <summary>Tipo de formulario del documento. XFA (formularios dinámicos) no se admite: el motor se compila sin XFA.</summary>
public enum FormKind
{
    None = 0,
    AcroForm = 1,
    Xfa = 2,
}

/// <summary>Tipos de campo (valores de PDFium).</summary>
public enum FormFieldType
{
    Unknown = 0,
    PushButton = 1,
    CheckBox = 2,
    RadioButton = 3,
    ComboBox = 4,
    ListBox = 5,
    Text = 6,
    Signature = 7,
}

/// <summary>Un control (widget) de un campo de formulario. Flags: bits del campo (1 = solo lectura, 2 = obligatorio, 4096 = varias líneas).</summary>
public sealed record FormFieldInfo(int PageIndex, int Index, FormFieldType Type, int Flags, string Name, string Label, string Value,
    bool IsChecked, string ExportValue, string[] Options, int SelectedIndex, HitRect Bounds);

public sealed record FormFieldList(FormFieldInfo[] Items, bool Truncated);

public enum FormFieldAction
{
    SetText = 0,
    SetChecked = 1,
    SelectOption = 2,
}

public sealed record SetFormFieldRequest(int PageIndex, int Index, FormFieldAction Action, string Text, bool Checked, int OptionIndex);

/// <summary>Tipos de marcado de texto (valores de subtipo de anotación de PDFium).</summary>
public enum MarkupKind
{
    Highlight = 9,
    Underline = 10,
    StrikeOut = 12,
    /// <summary>Quita el resaltado de la zona (resaltado «transparente»).</summary>
    EraseHighlight = 1000,
}

public enum ShapeKind
{
    Rectangle = 0,
    Ellipse = 1,
    Arrow = 2,
    Line = 3,
}

public enum StampKind
{
    Approved = 0,
    Reviewed = 1,
    Confidential = 2,
    Draft = 3,
    Rejected = 4,
    Urgent = 5,
}

/// <summary>Dibujo a mano alzada: trazos con puntos relativos (0–1, página sin girar).</summary>
public sealed record AddInkRequest(int PageIndex, uint Rgb, float Width, RelPoint[][] Strokes, AnnotationMark? Mark = null);

public readonly record struct RelPoint(float X, float Y);

/// <summary>Forma entre dos puntos relativos (para la flecha, de (X1,Y1) a la punta (X2,Y2)).</summary>
public sealed record AddShapeRequest(int PageIndex, ShapeKind Kind, uint Rgb, float Width, float X1, float Y1, float X2, float Y2, AnnotationMark? Mark = null);

/// <summary>
/// Firma manuscrita (imagen vectorial de trazos) dentro del recuadro (X1,Y1)-(X2,Y2) relativo a la página sin girar.
/// Los puntos de los trazos van de 0 a 1 dentro del recuadro (origen arriba a la izquierda). No es una firma digital.
/// </summary>
public sealed record AddSignatureRequest(int PageIndex, uint Rgb, float Width, float X1, float Y1, float X2, float Y2, RelPoint[][] Strokes, AnnotationMark? Mark = null);

/// <summary>Sello centrado en el punto relativo (X, Y).</summary>
public sealed record AddStampRequest(int PageIndex, StampKind Kind, uint Rgb, float X, float Y, bool English = false, AnnotationMark? Mark = null);

/// <summary>Un comentario del documento. Rgb = -1 si no tiene color propio. Bounds relativos a la página sin girar.</summary>
public sealed record AnnotationInfo(int PageIndex, int Index, int Subtype, int Rgb, string Contents, HitRect Bounds)
{
    public string Author { get; init; } = "";

    /// <summary>Fechas tal como están en el PDF (D:AAAAMMDDHHmmSS±HH'mm').</summary>
    public string Modified { get; init; } = "";
    public string Created { get; init; } = "";

    /// <summary>Estado que otra nota le pone a la que responde (Completed, Accepted, Marked…); vacío si no es un estado.</summary>
    public string State { get; init; } = "";
    public string StateModel { get; init; } = "";

    /// <summary>Número del comentario de la misma página al que responde (-1: a ninguno).</summary>
    public int ReplyTo { get; init; } = -1;

    /// <summary>No es una respuesta: forma parte del mismo comentario (por ejemplo, tachado y texto que lo reemplaza).</summary>
    public bool Grouped { get; init; }

    /// <summary>Marcas del PDF: 2 oculta, 64 solo lectura, 128 bloqueada, 512 contenido bloqueado.</summary>
    public int Flags { get; init; }

    /// <summary>El texto tiene formato propio (negritas, colores…) de otro lector: al cambiarlo se pierde.</summary>
    public bool HasFormat { get; init; }

    /// <summary>Solo viene el principio del texto.</summary>
    public bool Incomplete { get; init; }

    /// <summary>Cuadro de texto: tamaño de la letra tal como se ve (0: no se sabe).</summary>
    public float FontSize { get; init; }

    /// <summary>Cuadro de texto que dibujó otro programa: al cambiarlo, THOR lo dibuja a su manera.</summary>
    public bool ForeignDrawing { get; init; }

    public bool IsHidden => (Flags & 2) != 0;

    /// <summary>Su autor no permite moverlo ni eliminarlo.</summary>
    public bool IsLocked => (Flags & (64 | 128)) != 0;

    /// <summary>Su autor no permite cambiar el texto.</summary>
    public bool IsTextLocked => (Flags & (64 | 512)) != 0;

    /// <summary>Huella del texto: el motor comprueba con ella que el pedido es para este comentario y no para otro.</summary>
    public uint Check => TextCheck(Contents);

    public static uint TextCheck(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        uint hash = 2166136261;
        foreach (char c in text.AsSpan(0, Math.Min(text.Length, 400))) hash = unchecked((hash ^ c) * 16777619);
        return hash | 1; // 0 significa «sin comprobar»
    }
}

public sealed record AnnotationListResult(AnnotationInfo[] Items, bool Truncated);

public sealed record DeleteAnnotationRequest(int PageIndex, int Index, int Subtype, uint Check = 0);

/// <summary>Quién hizo una anotación, cuándo (fecha de PDF) y su identificador. Los tres pueden ir vacíos.</summary>
public sealed record AnnotationMark(string Author, string When, string Id);

/// <summary>
/// Respuesta al comentario <paramref name="Index"/> o, si <paramref name="State"/> no va vacío, un estado que se le pone: Completed,
/// Accepted, Rejected, Cancelled o None (reabierto).
/// </summary>
public sealed record AddReplyRequest(int PageIndex, int Index, int Subtype, uint Check, string Text, string State, AnnotationMark? Mark = null)
{
    public static bool IsState(string state) => state is "Completed" or "Accepted" or "Rejected" or "Cancelled" or "None";
}

/// <summary>Texto nuevo de una nota (u otro comentario con texto propio). <paramref name="When"/>: fecha del cambio, en formato PDF.</summary>
public sealed record EditAnnotationRequest(int PageIndex, int Index, int Subtype, uint Check, string Text, string When = "");

/// <summary>Color nuevo de una nota. <paramref name="When"/>: fecha del cambio, en formato PDF.</summary>
public sealed record RecolorAnnotationRequest(int PageIndex, int Index, int Subtype, uint Check, uint Rgb, string When = "");

/// <summary>Un comentario entre varios, con lo necesario para comprobar que sigue siendo el mismo.</summary>
public readonly record struct CommentRef(int PageIndex, int Index, int Subtype, uint Check);

/// <summary>El mismo estado para varios comentarios: se aplica a todos o a ninguno, y se deshace de una vez.</summary>
public sealed record SetStatesRequest(CommentRef[] Items, string Text, string State, AnnotationMark? Mark = null);

/// <summary>
/// Guardar. <paramref name="AllowSignatureLoss"/>: el usuario aceptó que la firma digital deje de ser válida si no hay otra forma.
/// <paramref name="QuarterTurns"/>: giro que se aplica a todas las páginas solo en lo guardado (el documento abierto no cambia).
/// </summary>
public sealed record SaveDocumentRequest(bool AllowSignatureLoss = false, int QuarterTurns = 0);

/// <summary>Datos ocultos encontrados: campos de información con valor (nombre: valor), adjuntos, scripts, comentarios, índice.</summary>
public sealed record HiddenDataReport(string[] InfoFields, int Attachments, int Scripts, int Comments, int OutlineItems, bool HasForm)
{
    /// <summary>Metadatos XMP en el catálogo.</summary>
    public bool HasXmp { get; init; }

    /// <summary>Datos privados de aplicaciones (/PieceInfo) en el documento o sus páginas.</summary>
    public int PrivateData { get; init; }

    /// <summary>Campos de formulario con algo escrito o marcado.</summary>
    public int FilledFields { get; init; }

    /// <summary>Firmas digitales (campos de firma con valor).</summary>
    public int Signatures { get; init; }

    /// <summary>Capas (grupos de contenido opcional) y cuántas están ocultas al abrir.</summary>
    public int Layers { get; init; }
    public int HiddenLayers { get; init; }

    /// <summary>Páginas (índices desde 0) cuyo contenido usa capas.</summary>
    public int[] LayerPages { get; init; } = [];

    /// <summary>Quedó una parte del archivo sin mirar: lo que no aparece aquí puede estar igual.</summary>
    public bool Incomplete { get; init; }

    /// <summary>Lo que no se pudo analizar o no se revisa, en frases para el usuario.</summary>
    public string[] NotAnalyzed { get; init; } = [];
}

/// <summary>Qué hacer con el formulario al limpiar.</summary>
public enum FormCleanup
{
    /// <summary>Conservar campos y valores (solo se quitan sus scripts).</summary>
    Keep = 0,
    /// <summary>Vaciar los campos: se borra lo escrito y lo marcado (y las firmas), el formulario sigue rellenable.</summary>
    ClearValues = 1,
    /// <summary>Fijar lo escrito en la página y quitar el formulario.</summary>
    Flatten = 2,
}

/// <summary>Qué quitar además de lo que siempre se quita (información, XMP, adjuntos, scripts y acciones del documento).</summary>
public sealed record SanitizeRequest(bool RemoveComments, bool KeepOutline, FormCleanup Form = FormCleanup.Keep, bool RasterizeLayerPages = false);

/// <summary>Documento resultante (limpieza u ocultación) y notas para el usuario: verificación y lo que no se revisó.</summary>
public sealed record ProcessedDocument(byte[] Pdf, string[] Notes)
{
    /// <summary>De qué trata cada nota, en el mismo orden. Vacío si no se clasificaron.</summary>
    public NoteSection[] Sections { get; init; } = [];

    /// <summary>Hasta dónde llegó la comprobación del resultado. Solo una completa puede traer notas de lo comprobado.</summary>
    public Verification Verification { get; init; }
}

/// <summary>Resultado de comprobar una copia limpiada u ocultada.</summary>
public enum Verification
{
    /// <summary>La operación no comprueba nada de esto (por ejemplo, comprimir).</summary>
    None = 0,
    /// <summary>Se revisó todo lo que THOR busca y no se encontró nada.</summary>
    Complete = 1,
    /// <summary>Una parte no se pudo revisar: no se sabe si quedó algo.</summary>
    Partial = 2,
    /// <summary>Se encontraron restos o no se pudo abrir la copia para revisarla.</summary>
    Failed = 3,
}

/// <summary>Partes del informe de limpieza u ocultación, en el orden en que se muestran.</summary>
public enum NoteSection
{
    /// <summary>Algo que el usuario debe mirar antes de compartir el archivo.</summary>
    Attention = 0,
    Removed = 1,
    Kept = 2,
    /// <summary>Lo que se buscó en el resultado y no está.</summary>
    Checked = 3,
    NotReviewed = 4,
}

/// <summary>
/// Lo que tienen las páginas elegidas y un documento nuevo (organizar, dividir, combinar, comprimir) no conserva. La contraseña, la
/// firma y el formulario se saben desde que se abre el documento.
/// </summary>
/// <param name="Attachments">Archivos adjuntos del documento. Los puestos como comentario en una página sí se conservan.</param>
/// <param name="Links">Enlaces que llevan a otra página del documento.</param>
/// <param name="HiddenLayers">Hay capas ocultas en esas páginas: en el documento nuevo su contenido queda a la vista.</param>
/// <param name="Tagged">Estructura para lectores de pantalla.</param>
/// <param name="SourceOutline">Alguno de los archivos agregados tiene índice (el del documento abierto sí se conserva).</param>
public sealed record DocumentLosses(int Attachments = 0, int Links = 0, bool HiddenLayers = false, bool Tagged = false, bool SourceOutline = false);

/// <summary>Mueve o cambia de tamaño un comentario: nuevo recuadro relativo (página sin girar).</summary>
public sealed record MoveAnnotationRequest(int PageIndex, int Index, int Subtype, float X1, float Y1, float X2, float Y2);

/// <summary>Rectángulo en coordenadas relativas de la página sin girar (0–1, origen arriba a la izquierda).</summary>
public readonly record struct RelRect(float X, float Y, float Width, float Height);

/// <summary>
/// Marcado del texto entre dos puntos relativos (0–1, página sin girar), los mismos de la selección por arrastre.
/// El motor calcula los rectángulos ajustados al texto.
/// </summary>
public sealed record AddMarkupRequest(int PageIndex, MarkupKind Kind, uint Rgb, float X1, float Y1, float X2, float Y2, AnnotationMark? Mark = null);

/// <summary>Nota adhesiva en el punto (X, Y) relativo de la página sin girar.</summary>
public sealed record AddNoteRequest(int PageIndex, float X, float Y, uint Rgb, string Text, string Author = "", string Id = "", string When = "");

/// <summary>
/// OCR de una página. Languages: códigos de Tesseract unidos por «+» (spa, eng). SkipIfText: no tocar páginas que
/// ya tienen texto (lo normal: solo se reconocen las escaneadas). Sin ella, el texto de un OCR anterior se reemplaza.
/// </summary>
public sealed record OcrPageRequest(int PageIndex, string Languages, bool SkipIfText);

/// <summary>Qué se hizo con la página.</summary>
public enum OcrOutcome : byte
{
    Read = 0,
    /// <summary>Ya tenía texto digital.</summary>
    HasText = 1,
    /// <summary>Ya tenía el texto de un OCR, y no se pidió o no se pudo reemplazar.</summary>
    AlreadyRead = 2,
    /// <summary>No tiene imágenes ni dibujos: no hay nada que reconocer.</summary>
    Nothing = 3,
}

/// <param name="Confidence">Qué tan segura fue la lectura, de 0 a 100, en promedio.</param>
public sealed record OcrPageResult(int Words, OcrOutcome Outcome, byte Confidence = 0);

/// <summary>Traducción local. Pair: «en-es» o «es-en».</summary>
public sealed record TranslateRequest(string Pair, string Text);

public sealed record TranslateResult(string Text);

/// <summary>
/// Palabra con su caja en coordenadas relativas de la página tal como se ve (0–1, origen arriba a la izquierda) y el
/// tamaño de letra en puntos. Se usa para reconstruir tablas y párrafos al convertir.
/// </summary>
public readonly record struct LayoutWord(string Text, float X0, float Y0, float X1, float Y1, float FontSize);

/// <summary>Palabras de una página y su tamaño visible en puntos (ancho y alto ya girados según /Rotate).</summary>
public sealed record PageLayout(float WidthPt, float HeightPt, LayoutWord[] Words);

/// <summary>Tamaño de página al crear un PDF desde imágenes.</summary>
public enum ImagePageSize
{
    A4 = 0,
    Letter = 1,
    /// <summary>Página del tamaño de la imagen (según su resolución), como máximo del tamaño de un A4.</summary>
    Image = 2,
    /// <summary>El oficio de Chile, 216 × 330 mm.</summary>
    Oficio = 3,
}

/// <summary>Cómo va la hoja.</summary>
public enum ImagePageSide
{
    /// <summary>La de cada imagen: acostada si es más ancha que alta.</summary>
    Automatic = 0,
    Portrait = 1,
    Landscape = 2,
}

/// <summary>Imágenes (bytes de cada archivo) para crear un PDF, una página por imagen (o por cuadro de un TIFF).</summary>
public sealed record ImagesToPdfRequest(byte[][] Images, ImagePageSize PageSize, float MarginPt)
{
    public ImagePageSide Side { get; init; }

    /// <summary>Cuartos de vuelta a la derecha de cada imagen (0 a 3), además de los que diga su orientación. Null: ninguno.</summary>
    public byte[]? Turns { get; init; }
}

/// <summary>Zona a ocultar de forma permanente: rectángulo en 0..1 de la página tal como se ve (sin girar la vista).</summary>
public readonly record struct RedactArea(int PageIndex, float X1, float Y1, float X2, float Y2);

public sealed record RedactRequest(RedactArea[] Areas);

/// <summary>
/// Cuadro de texto libre. X, Y: esquina superior izquierda (0..1 de la página sin girar). Width: ancho máximo de las
/// líneas como fracción del ancho de la página; el texto se reparte en líneas que caben en ese ancho.
/// </summary>
public sealed record AddFreeTextRequest(int PageIndex, float X, float Y, float Width, float FontSize, uint Rgb, string Text, AnnotationMark? Mark = null)
{
    /// <summary>Fuente de Windows con las letras que Helvetica no tiene (la lee la ventana). Solo se usa su contorno: no se incrusta.</summary>
    public byte[]? FallbackFont { get; init; }
}

/// <summary>
/// Cambiar un cuadro de texto ya puesto, en su mismo lugar. <see cref="Check"/> es la huella del texto que vio el usuario. El motor conserva el autor,
/// la fecha de creación, las respuestas y el ancho.
/// </summary>
public sealed record EditFreeTextRequest(int PageIndex, int Index, uint Check, string Text, float FontSize, uint Rgb, string When)
{
    public byte[]? FallbackFont { get; init; }
}

/// <summary>Rotación en cuartos de vuelta en sentido horario (0..3).</summary>
public sealed record RenderPageRequest(int PageIndex, int PixelWidth, int PixelHeight, int Rotation, ReadingMode Mode = ReadingMode.Original,
    CommentView Comments = CommentView.AsInFile);

/// <summary>Cómo se ven los comentarios. Solo lo pide el visor: al imprimir, exportar o guardar van como están en el archivo.</summary>
public enum CommentView
{
    AsInFile = 0,

    /// <summary>Una conversación es un solo ícono, con una marca verde si está resuelta.</summary>
    Threads = 1,

    /// <summary>Igual, pero sin los comentarios resueltos.</summary>
    HideResolved = 2,

    /// <summary>Sin ningún comentario. Los campos de formulario y los enlaces siguen a la vista.</summary>
    Hidden = 3,
}

/// <summary>Aspecto de las páginas en pantalla. Solo lo pide el visor: nunca al imprimir, exportar, reconocer texto ni guardar.</summary>
public enum ReadingMode
{
    Original = 0,
    Sepia = 1,
    Dark = 2,
    Gray = 3,
}

/// <summary>
/// Mapa de bits BGRx de 32 bits, con stride = ancho * 4. Los píxeles empiezan en <see cref="Offset"/>
/// dentro de <see cref="Pixels"/>: así el broker usa la carga recibida sin copiarla.
/// </summary>
public sealed record PageBitmap(int Width, int Height, byte[] Pixels, int Offset = 0)
{
    public int ByteCount => Width * Height * 4;
}

public sealed record ExtractTextRequest(int PageIndex);

public sealed record PageText(string Text);

public sealed record WorkerError(WorkerErrorCode Code, string Message);

public enum WorkerErrorCode
{
    Unknown = 0,
    InvalidRequest = 1,
    NoDocument = 2,
    FileCorrupt = 3,
    PasswordRequired = 4,
    UnsupportedSecurity = 5,
    PageError = 6,
    OutOfMemory = 7,
    /// <summary>El autor del PDF no permite modificarlo ni reorganizar sus páginas.</summary>
    AssemblyNotAllowed = 8,
    /// <summary>Guardar así invalidaría la firma digital: hace falta que el usuario lo acepte.</summary>
    SignatureAtRisk = 9,
    /// <summary>El archivo escrito no es lo que se esperaba: no debe reemplazar a ninguno.</summary>
    VerificationFailed = 10,
}

/// <summary>Entrada del índice. PageIndex = -1 si no apunta a una página del documento.</summary>
public sealed record OutlineItem(int Level, string Title, int PageIndex);

public sealed record DocumentOutline(OutlineItem[] Items);

public sealed record PropertyEntry(string Name, string Value);

public sealed record DocumentProperties(PropertyEntry[] Entries);

/// <param name="IgnoreAccents">«pagina» encuentra «página». La «ñ» sigue siendo otra letra.</param>
/// <param name="Excerpts">De cuántas coincidencias se pide también el texto que las rodea (0: de ninguna).</param>
public sealed record SearchPageRequest(int PageIndex, string Query, bool MatchCase, bool WholeWord, bool IgnoreAccents = false, int Excerpts = 0);

/// <summary>Rectángulo de una coincidencia, normalizado a la página sin rotar (0..1, origen arriba a la izquierda).</summary>
public readonly record struct HitRect(int Match, float X, float Y, float Width, float Height);

/// <summary>El texto que rodea a una coincidencia, en una línea, y dónde está ella dentro.</summary>
public sealed record SearchExcerpt(string Text, int Start, int Length);

/// <param name="Excerpts">Los de las primeras coincidencias, en el mismo orden.</param>
public sealed record SearchHits(int MatchCount, HitRect[] Rects, SearchExcerpt[] Excerpts)
{
    public SearchHits(int matchCount, HitRect[] rects) : this(matchCount, rects, [])
    {
    }
}

/// <summary>Selección por arrastre: dos puntos normalizados (0..1) sobre la página sin rotar.</summary>
public sealed record SelectTextRequest(int PageIndex, float X1, float Y1, float X2, float Y2);

public sealed record TextSelection(string Text, HitRect[] Rects);

public enum LinkKind
{
    /// <summary>Salto a una página de este documento.</summary>
    Internal = 0,
    /// <summary>Dirección web u otra URI. Solo se abre tras confirmación.</summary>
    Uri = 1,
    /// <summary>Acción que lanzaría un archivo o programa, o apunta a otro documento. Nunca se ejecuta.</summary>
    Blocked = 2,
}

/// <summary>Enlace de una página. Rect normalizado a la página sin rotar.</summary>
public sealed record PageLink(LinkKind Kind, HitRect Rect, int TargetPage, string Target);

public sealed record PageLinks(PageLink[] Links);

public sealed record AttachmentInfo(int Index, string Name, long Size);

public sealed record AttachmentList(AttachmentInfo[] Items);

/// <summary>Documento adicional cargado en el trabajador para combinar. SourceId empieza en 1 (0 es el documento abierto).</summary>
public sealed record SourceInfo(int SourceId, int PageCount, PageSize[] Pages, bool IsEncrypted = false, bool IsSigned = false, bool HasForm = false);

/// <summary>Compresión: resolución máxima de las imágenes (ppp) y calidad JPEG (20–95).</summary>
/// <param name="Again">Volver a comprimir también las que ya son JPEG con una resolución razonable. Pierden otra vez, así que solo si se pide.</param>
/// <param name="MaxBytes">Tamaño que no se debe pasar, sin bajar de esa resolución y calidad; 0 si no se pidió.</param>
public sealed record CompressRequest(int MaxDpi, int Quality, bool Again = false, long MaxBytes = 0);

public enum CompressPhase
{
    Reading,
    Images,
    Checking,
}

/// <summary>Por dónde va la compresión: páginas leídas, imágenes comprimidas o páginas comprobadas. Son cuentas de verdad, no estimaciones.</summary>
public sealed record CompressProgress(CompressPhase Phase, int Done, int Total);

/// <summary>Resultado de comprimir: imágenes que cambiaron, páginas donde alguna se dejó como estaba porque se notaba, y el PDF.</summary>
/// <param name="Page">La página donde más se nota el cambio, para compararla; −1 si no cambió ninguna.</param>
public sealed record CompressResult(int ImagesRecompressed, int PagesReverted, byte[] Pdf, int Page = -1);

/// <summary>Estimación: bytes que se ahorrarían e imágenes que cambiarían. Sale de comprimir unas pocas.</summary>
public sealed record CompressEstimate(long Saved, int Images);

/// <summary>Miniatura de una página de un documento cargado para combinar (Source ≥ 1).</summary>
public sealed record SourceRenderRequest(int Source, RenderPageRequest Page);

/// <summary>
/// Página que formará parte del documento nuevo: origen, índice y giro adicional en cuartos de vuelta (0–3). Con <paramref name="Shape"/> además se recorta o
/// cambia de tamaño, antes de ese giro. Una página en blanco no tiene origen y su tamaño va en <paramref name="Shape"/>.
/// </summary>
public sealed record PagePick(int Source, int PageIndex, int QuarterTurns, PageShape? Shape = null)
{
    public const int BlankSource = -1;

    public bool IsBlank => Source == BlankSource;

    public static PagePick Blank(float widthPt, float heightPt) => new(BlankSource, 0, 0, PageShape.Blank(widthPt, heightPt));
}

/// <summary>Receta de un documento nuevo: las páginas en el orden final.</summary>
/// <param name="KeepSources">Los demás documentos cargados se siguen usando: se sueltan después, con <see cref="MessageType.ReleaseSources"/>.</param>
public sealed record BuildDocumentRequest(PagePick[] Pages, bool KeepSources = false);

/// <summary>Saludo del trabajador: informa qué mitigaciones logró aplicar sobre sí mismo.</summary>
public sealed record WorkerHello(int ProtocolVersion, string[] AppliedMitigations, string[] FailedMitigations);

/// <summary>Resultado de la autoprueba del sandbox: cada línea es "PASA|FALLA: descripción".</summary>
public sealed record SelfTestResult(string[] Checks);

/// <summary>
/// Codificación binaria de los mensajes. Todo decodificador valida rangos y rechaza
/// bytes sobrantes: una carga que no encaja exactamente se considera hostil.
/// </summary>
public static partial class MessageCodec
{
    public const int ProtocolVersion = 1;

    // ---------- Codificación ----------

    public static byte[] Encode(OpenDocumentRequest m)
    {
        ArgumentNullException.ThrowIfNull(m);
        // Capacidad reservada de antemano: evita realojar y copiar un documento grande varias veces.
        return WriteSensitive(m.Data.Length + 64 + (m.Password?.Length ?? 0) * 3, w =>
        {
            w.Write(m.Data.Length);
            w.Write(m.Data);
            w.Write(m.Password is not null);
            if (m.Password is not null) WriteSecret(w, m.Password);
        }, m.Password is not null);
    }

    public static byte[] Encode(DocumentInfo m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return Write(w =>
        {
            w.Write(m.PageCount);
            foreach (var p in m.Pages)
            {
                w.Write(p.WidthPt);
                w.Write(p.HeightPt);
            }
            w.Write((byte)((m.CanAssemble ? 1 : 0) | (m.CanAnnotate ? 2 : 0) | (m.CanFillForms ? 4 : 0) | ((int)m.Form << 3) | (m.IsEncrypted ? 32 : 0) |
                           (m.IsSigned ? 64 : 0) | (m.CanCopy ? 128 : 0)));
            w.Write((byte)((m.CanPrint ? 1 : 0) | (m.CanPrintSharp ? 2 : 0)));
        });
    }

    public static byte[] Encode(RenderPageRequest m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return Write(w =>
        {
            w.Write(m.PageIndex);
            w.Write(m.PixelWidth);
            w.Write(m.PixelHeight);
            w.Write(m.Rotation);
            w.Write((int)m.Mode);
            w.Write((int)m.Comments);
        });
    }

    /// <summary>Cabecera de un mapa de bits: ancho y alto (int32 LE). Los píxeles van a continuación.</summary>
    public const int PageBitmapHeaderSize = 8;

    /// <summary>
    /// Reserva la carga completa de un mapa de bits y escribe su cabecera. El trabajador dibuja
    /// los píxeles directamente a partir de <see cref="PageBitmapHeaderSize"/>, sin copias intermedias.
    /// </summary>
    public static byte[] AllocatePageBitmap(int width, int height, byte[]? reuse = null)
    {
        int length = PageBitmapHeaderSize + checked(width * height * 4);
        var payload = reuse?.Length == length ? reuse : GC.AllocateUninitializedArray<byte>(length);
        BinaryPrimitives.WriteInt32LittleEndian(payload, width);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4), height);
        return payload;
    }

    public static byte[] Encode(PageBitmap m)
    {
        ArgumentNullException.ThrowIfNull(m);
        var payload = AllocatePageBitmap(m.Width, m.Height);
        Array.Copy(m.Pixels, m.Offset, payload, PageBitmapHeaderSize, Math.Min(m.Pixels.Length - m.Offset, m.ByteCount));
        return payload;
    }

    public static byte[] Encode(ExtractTextRequest m) => Write(w => w.Write(m.PageIndex));

    public static byte[] Encode(PageText m) => Write(w => WriteString(w, m.Text));

    public static byte[] Encode(WorkerError m) => Write(w =>
    {
        w.Write((int)m.Code);
        WriteString(w, Truncate(m.Message, Limits.MaxMessageChars));
    });

    public static byte[] Encode(WorkerHello m) => Write(w =>
    {
        w.Write(m.ProtocolVersion);
        WriteStrings(w, m.AppliedMitigations);
        WriteStrings(w, m.FailedMitigations);
    });

    public static byte[] Encode(SelfTestResult m) => Write(w => WriteStrings(w, m.Checks));

    public static byte[] Encode(DocumentOutline m) => Write(w =>
    {
        w.Write(m.Items.Length);
        foreach (var i in m.Items)
        {
            w.Write(i.Level);
            WriteString(w, Truncate(i.Title, Limits.MaxMessageChars));
            w.Write(i.PageIndex);
        }
    });

    public static byte[] Encode(DocumentProperties m) => Write(w =>
    {
        w.Write(m.Entries.Length);
        foreach (var e in m.Entries)
        {
            WriteString(w, Truncate(e.Name, Limits.MaxMessageChars));
            WriteString(w, Truncate(e.Value, Limits.MaxMessageChars));
        }
    });

    public static byte[] Encode(SearchPageRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        WriteString(w, m.Query);
        w.Write(m.MatchCase);
        w.Write(m.WholeWord);
        w.Write(m.IgnoreAccents);
        w.Write(m.Excerpts);
    });

    public static byte[] Encode(SearchHits m) => Write(w =>
    {
        w.Write(m.MatchCount);
        w.Write(m.Rects.Length);
        foreach (var r in m.Rects)
        {
            w.Write(r.Match);
            w.Write(r.X);
            w.Write(r.Y);
            w.Write(r.Width);
            w.Write(r.Height);
        }
        w.Write(m.Excerpts.Length);
        foreach (var e in m.Excerpts)
        {
            WriteString(w, e.Text);
            w.Write(e.Start);
            w.Write(e.Length);
        }
    });

    public static byte[] Encode(SelectTextRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.X1); w.Write(m.Y1); w.Write(m.X2); w.Write(m.Y2);
    });

    public static byte[] Encode(TextSelection m) => Write(w =>
    {
        WriteString(w, m.Text);
        WriteRects(w, m.Rects);
    });

    public static byte[] Encode(PageLinks m) => Write(w =>
    {
        w.Write(m.Links.Length);
        foreach (var l in m.Links)
        {
            w.Write((int)l.Kind);
            WriteRect(w, l.Rect);
            w.Write(l.TargetPage);
            WriteString(w, Truncate(l.Target, Limits.MaxUriChars));
        }
    });

    public static byte[] Encode(AttachmentList m) => Write(w =>
    {
        w.Write(m.Items.Length);
        foreach (var a in m.Items)
        {
            w.Write(a.Index);
            WriteString(w, Truncate(a.Name, Limits.MaxMessageChars));
            w.Write(a.Size);
        }
    });

    public static byte[] EncodeIndex(int index) => Write(w => w.Write(index));

    // ---------------------------------------------------------------- Editar texto

    public static byte[] EncodeTextBlocks(TextBlockInfo[] blocks) => Write(w =>
    {
        w.Write(blocks.Length);
        foreach (var b in blocks)
        {
            w.Write(b.Id);
            w.Write(b.X); w.Write(b.Y); w.Write(b.W); w.Write(b.H);
            WriteString(w, Truncate(b.Text, Limits.MaxTextBlockChars));
            WriteString(w, Truncate(b.FontName, 120));
            w.Write(b.FontSize);
            w.Write(b.Rgb);
            w.Write(b.Bold);
            w.Write(b.Italic);
            w.Write(b.Lines);
            w.Write(b.MixedStyles);
        }
    });

    public static TextBlockInfo[] DecodeTextBlocks(byte[] payload) => Read(payload, r =>
    {
        int count = r.ReadInt32();
        Require(count >= 0 && count <= Limits.MaxTextBlocks, "Demasiados párrafos.");
        var blocks = new TextBlockInfo[count];
        for (int i = 0; i < count; i++)
        {
            int id = r.ReadInt32();
            float x = r.ReadSingle(), y = r.ReadSingle(), w = r.ReadSingle(), h = r.ReadSingle();
            Require(IsUnit(x) && IsUnit(y) && IsUnit(w) && IsUnit(h), "Párrafo fuera de la página.");
            string text = ReadString(r, Limits.MaxTextBlockChars);
            string font = ReadString(r, 120);
            float size = r.ReadSingle();
            Require(float.IsFinite(size) && size > 0 && size < 2000, "Tamaño de letra inválido.");
            uint rgb = r.ReadUInt32();
            Require(rgb <= 0xFFFFFF, "Color inválido.");
            blocks[i] = new TextBlockInfo(id, x, y, w, h, text, font, size, rgb, r.ReadBoolean(), r.ReadBoolean(), r.ReadInt32(), r.ReadBoolean());
        }
        return blocks;
    });

    public static byte[] Encode(ReplaceTextRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.BlockId);
        WriteString(w, m.OriginalText);
        WriteString(w, m.NewText);
        WriteString(w, Truncate(m.FallbackName, 120));
        byte[] font = m.FallbackFont ?? [];
        w.Write(font.Length);
        w.Write(font);
        w.Write(m.PushBelow);
        w.Write(m.OnlyMissing);
    });

    public static byte[] Encode(CheckLettersRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.BlockId);
        WriteString(w, m.Text);
    });

    public static CheckLettersRequest DecodeCheckLetters(byte[] payload) => Read(payload, r =>
    {
        var m = new CheckLettersRequest(r.ReadInt32(), r.ReadInt32(), ReadString(r, Limits.MaxTextBlockChars));
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Página fuera de rango.");
        Require(m.BlockId >= 0 && m.BlockId < Limits.MaxTextBlocks, "Párrafo fuera de rango.");
        return m;
    });

    public static byte[] Encode(CheckLettersResult m) => Write(w =>
    {
        WriteString(w, m.Missing);
        w.Write(m.Partial);
    });

    public static CheckLettersResult DecodeCheckLettersResult(byte[] payload) =>
        Read(payload, r => new CheckLettersResult(ReadString(r, Limits.MaxTextBlockChars), r.ReadBoolean()));

    public static ReplaceTextRequest DecodeReplaceText(byte[] payload) => Read(payload, r =>
    {
        int page = r.ReadInt32(), block = r.ReadInt32();
        string original = ReadString(r, Limits.MaxTextBlockChars), text = ReadString(r, Limits.MaxTextBlockChars), fallback = ReadString(r, 120);
        int length = r.ReadInt32();
        Require(length >= 0 && length <= Limits.MaxFontBytes && length <= r.BaseStream.Length - r.BaseStream.Position, "Fuente de tamaño inválido.");
        var m = new ReplaceTextRequest(page, block, original, text, fallback, r.ReadBytes(length), r.ReadBoolean()) { OnlyMissing = r.ReadBoolean() };
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Página fuera de rango.");
        Require(m.BlockId >= 0 && m.BlockId < Limits.MaxTextBlocks, "Párrafo fuera de rango.");
        return m;
    });

    public static byte[] Encode(TextEditResult m) => Write(w =>
    {
        WriteString(w, Truncate(m.SubstituteFont, 120));
        w.Write(m.OriginalLines);
        w.Write(m.NewLines);
        w.Write(m.Undoable);
        w.Write(m.MovedBelow);
        w.Write(m.NoRoom);
        w.Write(m.UndoDepth);
    });

    public static TextEditResult DecodeTextEditResult(byte[] payload) => Read(payload, r =>
        new TextEditResult(ReadString(r, 120), r.ReadInt32(), r.ReadInt32(), r.ReadBoolean(), r.ReadInt32(), r.ReadBoolean(), r.ReadInt32()));

    public static byte[] Encode(ReplaceImageRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.Id);
        w.Write(m.From.Id); w.Write(m.From.X); w.Write(m.From.Y); w.Write(m.From.W); w.Write(m.From.H);
        w.Write(m.Data.Length);
        w.Write(m.Data);
    });

    public static ReplaceImageRequest DecodeReplaceImage(byte[] payload) => Read(payload, r =>
    {
        int page = r.ReadInt32(), id = r.ReadInt32();
        var from = new PageImageInfo(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        Require(page >= 0 && page < Limits.MaxPages && id >= 0 && id < Limits.MaxTextBlocks, "Imagen fuera de rango.");
        Require(IsUnit(from.X) && IsUnit(from.Y) && IsUnit(from.W) && IsUnit(from.H), "Imagen fuera de la página.");
        int length = r.ReadInt32();
        Require(length > 0 && length <= Limits.MaxImageBytes && length <= r.BaseStream.Length - r.BaseStream.Position, "Imagen de tamaño inválido.");
        return new ReplaceImageRequest(page, id, from, r.ReadBytes(length));
    });

    /// <summary>Quitar una imagen: la misma forma que mover, sin destino.</summary>
    public static byte[] EncodeImageRef(int pageIndex, PageImageInfo image) => Write(w =>
    {
        w.Write(pageIndex);
        w.Write(image.Id); w.Write(image.X); w.Write(image.Y); w.Write(image.W); w.Write(image.H);
    });

    public static (int PageIndex, PageImageInfo Image) DecodeImageRef(byte[] payload) => Read(payload, r =>
    {
        int page = r.ReadInt32();
        var image = new PageImageInfo(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        Require(page >= 0 && page < Limits.MaxPages && image.Id >= 0 && image.Id < Limits.MaxTextBlocks, "Imagen fuera de rango.");
        Require(IsUnit(image.X) && IsUnit(image.Y) && IsUnit(image.W) && IsUnit(image.H), "Imagen fuera de la página.");
        return (page, image);
    });

    // ---------------------------------------------------------------- Mover párrafos y agregar texto o imágenes

    private static bool NearPage(float v) => float.IsFinite(v) && v >= -0.5f && v <= 1.5f;

    public static byte[] Encode(MoveTextRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.BlockId);
        WriteString(w, m.OriginalText);
        w.Write(m.X); w.Write(m.Y);
        w.Write(m.PushBelow);
    });

    public static MoveTextRequest DecodeMoveText(byte[] payload) => Read(payload, r =>
    {
        var m = new MoveTextRequest(r.ReadInt32(), r.ReadInt32(), ReadString(r, Limits.MaxTextBlockChars), r.ReadSingle(), r.ReadSingle(), r.ReadBoolean());
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Página fuera de rango.");
        Require(m.BlockId >= 0 && m.BlockId < Limits.MaxTextBlocks, "Párrafo fuera de rango.");
        Require(NearPage(m.X) && NearPage(m.Y), "Posición inválida.");
        return m;
    });

    public static byte[] Encode(AddTextRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.X); w.Write(m.Y); w.Write(m.W);
        WriteString(w, m.Text);
        w.Write(m.FontSize);
        w.Write(m.Rgb);
        w.Write(m.StyleBlockId);
        WriteString(w, Truncate(m.FallbackName, 120));
        byte[] font = m.FallbackFont ?? [];
        w.Write(font.Length);
        w.Write(font);
        w.Write(m.PushBelow);
        w.Write(m.OnlyMissing);
    });

    public static AddTextRequest DecodeAddText(byte[] payload) => Read(payload, r =>
    {
        int page = r.ReadInt32();
        float x = r.ReadSingle(), y = r.ReadSingle(), width = r.ReadSingle();
        string text = ReadString(r, Limits.MaxTextBlockChars);
        float size = r.ReadSingle();
        uint rgb = r.ReadUInt32();
        int style = r.ReadInt32();
        string fallback = ReadString(r, 120);
        int length = r.ReadInt32();
        Require(length >= 0 && length <= Limits.MaxFontBytes && length <= r.BaseStream.Length - r.BaseStream.Position, "Fuente de tamaño inválido.");
        var m = new AddTextRequest(page, x, y, width, text, size, rgb & 0xFFFFFF, style, fallback, r.ReadBytes(length), r.ReadBoolean()) { OnlyMissing = r.ReadBoolean() };
        Require(page >= 0 && page < Limits.MaxPages, "Página fuera de rango.");
        Require(IsUnit(x) && IsUnit(y) && float.IsFinite(width) && width >= 0.01f && width <= 1, "Posición inválida.");
        Require(float.IsFinite(size) && size >= 4 && size <= 200, "Tamaño de letra inválido.");
        Require(style >= -1 && style < Limits.MaxTextBlocks, "Párrafo fuera de rango.");
        return m;
    });

    public static byte[] Encode(AddImageRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.X); w.Write(m.Y); w.Write(m.MaxW);
        w.Write(m.Data.Length);
        w.Write(m.Data);
        w.Write(m.PushBelow);
    });

    public static AddImageRequest DecodeAddImage(byte[] payload) => Read(payload, r =>
    {
        int page = r.ReadInt32();
        float x = r.ReadSingle(), y = r.ReadSingle(), maxW = r.ReadSingle();
        int length = r.ReadInt32();
        Require(length > 0 && length <= Limits.MaxImageBytes && length <= r.BaseStream.Length - r.BaseStream.Position, "Imagen de tamaño inválido.");
        var m = new AddImageRequest(page, x, y, maxW, r.ReadBytes(length), r.ReadBoolean());
        Require(page >= 0 && page < Limits.MaxPages, "Página fuera de rango.");
        Require(IsUnit(x) && IsUnit(y) && float.IsFinite(maxW) && maxW >= 0.02f && maxW <= 1, "Posición inválida.");
        return m;
    });

    public static byte[] Encode(PlaceResult m) => Write(w =>
    {
        w.Write(m.Undoable);
        w.Write(m.MovedBelow);
        w.Write(m.NoRoom);
        w.Write(m.Shrunk);
        WriteString(w, Truncate(m.SubstituteFont, 120));
        w.Write(m.UndoDepth);
    });

    public static PlaceResult DecodePlaceResult(byte[] payload) => Read(payload, r =>
        new PlaceResult(r.ReadBoolean(), r.ReadInt32(), r.ReadBoolean(), r.ReadBoolean(), ReadString(r, 120), r.ReadInt32()));

    // ---------------------------------------------------------------- Mover imágenes

    public static byte[] EncodeImages(PageImageInfo[] images) => Write(w =>
    {
        w.Write(images.Length);
        foreach (var i in images)
        {
            w.Write(i.Id); w.Write(i.X); w.Write(i.Y); w.Write(i.W); w.Write(i.H); w.Write(i.Angle); w.Write(i.Opacity);
        }
    });

    public static PageImageInfo[] DecodeImages(byte[] payload) => Read(payload, r =>
    {
        int count = r.ReadInt32();
        Require(count >= 0 && count <= Limits.MaxTextBlocks, "Demasiadas imágenes.");
        var list = new PageImageInfo[count];
        for (int i = 0; i < count; i++)
        {
            list[i] = new PageImageInfo(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            Require(IsUnit(list[i].X) && IsUnit(list[i].Y) && IsUnit(list[i].W) && IsUnit(list[i].H), "Imagen fuera de la página.");
            Require(list[i].Angle is >= -180 and <= 180 && IsUnit(list[i].Opacity), "Imagen inválida.");
        }
        return list;
    });

    public static byte[] Encode(AdjustImageRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.From.Id); w.Write(m.From.X); w.Write(m.From.Y); w.Write(m.From.W); w.Write(m.From.H);
        w.Write(m.Turn); w.Write(m.Opacity); w.Write(m.Left); w.Write(m.Top); w.Write(m.Right); w.Write(m.Bottom);
    });

    public static AdjustImageRequest DecodeAdjustImage(byte[] payload) => Read(payload, r =>
    {
        int page = r.ReadInt32();
        var image = new PageImageInfo(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        Require(page >= 0 && page < Limits.MaxPages && image.Id >= 0 && image.Id < Limits.MaxTextBlocks, "Imagen fuera de rango.");
        Require(IsUnit(image.X) && IsUnit(image.Y) && IsUnit(image.W) && IsUnit(image.H), "Imagen fuera de la página.");
        var m = new AdjustImageRequest(page, image, r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        Require(m.Turn is >= -360 and <= 360, "Giro inválido.");
        Require(m.Opacity == -1 || IsUnit(m.Opacity), "Transparencia inválida.");
        Require(IsUnit(m.Left) && IsUnit(m.Top) && IsUnit(m.Right) && IsUnit(m.Bottom) && m.Left + m.Right <= 0.99f && m.Top + m.Bottom <= 0.99f, "Recorte inválido.");
        return m;
    });

    private static void WriteImage(BinaryWriter w, ImageContent m)
    {
        w.Write(m.IsJpeg);
        w.Write(m.Width); w.Write(m.Height);
        w.Write(m.A); w.Write(m.B); w.Write(m.C); w.Write(m.D); w.Write(m.Opacity);
        w.Write(m.Data.Length);
        w.Write(m.Data);
    }

    private static ImageContent ReadImage(BinaryReader r)
    {
        bool jpeg = r.ReadBoolean();
        int width = r.ReadInt32(), height = r.ReadInt32();
        Require(width is > 0 and <= Limits.MaxImageSide && height is > 0 and <= Limits.MaxImageSide && (long)width * height <= Limits.MaxBitmapPixels, "Imagen de tamaño inválido.");
        float a = r.ReadSingle(), b = r.ReadSingle(), c = r.ReadSingle(), d = r.ReadSingle(), opacity = r.ReadSingle();
        Require(Length(a, b) && Length(c, d) && Math.Abs((double)a * d - (double)b * c) > 1e-3 && IsUnit(opacity), "Imagen de tamaño inválido.");
        int length = r.ReadInt32();
        Require(length > 0 && length <= Limits.MaxImageBytes && length <= r.BaseStream.Length - r.BaseStream.Position, "Imagen de tamaño inválido.");
        return new ImageContent(jpeg, width, height, r.ReadBytes(length), a, b, c, d, opacity);

        static bool Length(float x, float y) => float.IsFinite(x) && float.IsFinite(y) && Math.Abs(x) <= 100_000 && Math.Abs(y) <= 100_000;
    }

    public static byte[] Encode(ImageContent m) => Write(w => WriteImage(w, m));

    public static ImageContent DecodeImageContent(byte[] payload) => Read(payload, ReadImage);

    public static byte[] Encode(PasteImageRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.X); w.Write(m.Y);
        WriteImage(w, m.Image);
    });

    public static PasteImageRequest DecodePasteImage(byte[] payload) => Read(payload, r =>
    {
        int page = r.ReadInt32();
        float x = r.ReadSingle(), y = r.ReadSingle();
        Require(page >= 0 && page < Limits.MaxPages && IsUnit(x) && IsUnit(y), "Posición inválida.");
        return new PasteImageRequest(page, x, y, ReadImage(r));
    });

    public static byte[] Encode(MoveImageRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.Id);
        w.Write(m.From.Id); w.Write(m.From.X); w.Write(m.From.Y); w.Write(m.From.W); w.Write(m.From.H);
        w.Write(m.X); w.Write(m.Y); w.Write(m.W); w.Write(m.H);
        w.Write(m.PushBelow);
    });

    public static MoveImageRequest DecodeMoveImage(byte[] payload) => Read(payload, r =>
    {
        int page = r.ReadInt32(), id = r.ReadInt32();
        var from = new PageImageInfo(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        var m = new MoveImageRequest(page, id, from, r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadBoolean());
        Require(page >= 0 && page < Limits.MaxPages && id >= 0 && id < Limits.MaxTextBlocks, "Imagen fuera de rango.");
        // La imagen puede quedar en parte fuera de la página, pero no lejos ni sin tamaño.
        static bool Near(float v) => float.IsFinite(v) && v >= -1f && v <= 2f;
        Require(Near(m.X) && Near(m.Y) && float.IsFinite(m.W) && float.IsFinite(m.H) && m.W > 0.001f && m.H > 0.001f && m.W <= 3f && m.H <= 3f,
            "Tamaño o posición inválidos.");
        Require(IsUnit(from.X) && IsUnit(from.Y) && IsUnit(from.W) && IsUnit(from.H), "Imagen fuera de la página.");
        return m;
    });

    // ---------------------------------------------------------------- Identificar formularios

    public static byte[] EncodeFormFields(FormFieldProposal[] fields) => Write(w => WriteFields(w, fields));

    public static FormFieldProposal[] DecodeFormFields(byte[] payload) => Read(payload, ReadFields);

    public static byte[] Encode(AddFormFieldsRequest m) => Write(w => WriteFields(w, m.Fields));

    public static AddFormFieldsRequest DecodeAddFormFields(byte[] payload) => Read(payload, r =>
    {
        var fields = ReadFields(r);
        Require(fields.Length > 0, "No hay campos para crear.");
        return new AddFormFieldsRequest(fields);
    });

    private static void WriteFields(BinaryWriter w, FormFieldProposal[] fields)
    {
        w.Write(fields.Length);
        foreach (var f in fields)
        {
            w.Write((int)f.Kind);
            w.Write(f.X);
            w.Write(f.Y);
            w.Write(f.W);
            w.Write(f.H);
            WriteString(w, Truncate(f.Name, Limits.MaxFieldNameChars));
            WriteString(w, Truncate(f.Group, Limits.MaxFieldNameChars));
            WriteString(w, Truncate(f.Option, Limits.MaxFieldNameChars));
            w.Write(f.Required);
            w.Write(f.Page);
        }
    }

    private static FormFieldProposal[] ReadFields(BinaryReader r)
    {
        int count = r.ReadInt32();
        Require(count >= 0 && count <= Limits.MaxProposedFields, "Demasiados campos.");
        var fields = new FormFieldProposal[count];
        for (int i = 0; i < count; i++)
        {
            var kind = (FormFieldKind)r.ReadInt32();
            Require(Enum.IsDefined(kind), "Tipo de campo desconocido.");
            float x = r.ReadSingle(), y = r.ReadSingle(), w = r.ReadSingle(), h = r.ReadSingle();
            Require(IsUnit(x) && IsUnit(y) && IsUnit(w) && IsUnit(h) && x + w <= 1.0001f && y + h <= 1.0001f && w > 0 && h > 0,
                "Campo fuera de la página.");
            string name = ReadString(r, Limits.MaxFieldNameChars);
            string group = ReadString(r, Limits.MaxFieldNameChars);
            string option = ReadString(r, Limits.MaxFieldNameChars);
            bool required = r.ReadBoolean();
            int page = r.ReadInt32();
            Require(page >= 0 && page < Limits.MaxPages, "Página fuera de rango.");
            fields[i] = new FormFieldProposal(kind, x, y, w, h, name, group, option, required, page);
        }
        return fields;
    }

    /// <summary>Girar una página del documento abierto (cambio pendiente hasta guardar).</summary>
    public static byte[] Encode(RotatePageRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.QuarterTurns);
    });

    public static byte[] Encode(PageSize m) => Write(w =>
    {
        w.Write(m.WidthPt);
        w.Write(m.HeightPt);
    });

    public static byte[] Encode(SourceInfo m) => Write(w =>
    {
        w.Write(m.SourceId);
        w.Write(m.PageCount);
        w.Write(m.IsEncrypted);
        w.Write(m.IsSigned);
        w.Write(m.HasForm);
        foreach (var p in m.Pages)
        {
            w.Write(p.WidthPt);
            w.Write(p.HeightPt);
        }
    });

    public static byte[] Encode(SourceRenderRequest m) => Write(w =>
    {
        w.Write(m.Source);
        w.Write(MessageCodec.Encode(m.Page));
    });

    public static byte[] Encode(AddMarkupRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write((int)m.Kind);
        w.Write(m.Rgb);
        w.Write(m.X1);
        w.Write(m.Y1);
        w.Write(m.X2);
        w.Write(m.Y2);
        WriteMark(w, m.Mark);
    });

    public static AddMarkupRequest DecodeAddMarkup(byte[] payload) => Read(payload, r =>
    {
        var m = new AddMarkupRequest(r.ReadInt32(), (MarkupKind)r.ReadInt32(), r.ReadUInt32(),
            r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), ReadMark(r));
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Página fuera de rango.");
        Require(Enum.IsDefined(m.Kind), "Tipo de marcado desconocido.");
        Require(m.Rgb <= 0xFFFFFF, "Color inválido.");
        Require(IsUnit(m.X1) && IsUnit(m.Y1) && IsUnit(m.X2) && IsUnit(m.Y2), "Puntos fuera de la página.");
        return m;
    });

    public static byte[] Encode(AddNoteRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.X);
        w.Write(m.Y);
        w.Write(m.Rgb);
        WriteString(w, m.Text);
        WriteString(w, m.Author);
        WriteString(w, m.Id);
        WriteString(w, m.When);
    });

    /// <summary>Idiomas de OCR incluidos en THOR PDF.</summary>
    public static readonly string[] OcrLanguages = ["spa", "eng"];

    public static byte[] Encode(OcrPageRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        WriteString(w, m.Languages);
        w.Write(m.SkipIfText);
    });

    public static OcrPageRequest DecodeOcrPage(byte[] payload) => Read(payload, r =>
    {
        var m = new OcrPageRequest(r.ReadInt32(), ReadString(r, 32), r.ReadBoolean());
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Página fuera de rango.");
        string[] parts = m.Languages.Split('+');
        Require(parts.Length is >= 1 and <= 2 && parts.All(p => OcrLanguages.Contains(p)) && parts.Distinct().Count() == parts.Length, "Idioma de OCR inválido.");
        return m;
    });

    public static readonly string[] TranslatePairs = ["en-es", "es-en"];

    public static byte[] Encode(TranslateRequest m) => Write(64 + m.Text.Length * 3, w =>
    {
        WriteString(w, m.Pair);
        WriteString(w, m.Text);
    });

    public static TranslateRequest DecodeTranslate(byte[] payload) => Read(payload, r =>
    {
        var m = new TranslateRequest(ReadString(r, 8), ReadString(r, Limits.MaxTranslateChars));
        Require(TranslatePairs.Contains(m.Pair), "Idiomas de traducción inválidos.");
        Require(m.Text.Trim().Length > 0 && !m.Text.Contains('\0'), "Texto vacío o inválido.");
        return m;
    });

    public static byte[] Encode(PageLayout m) => Write(64 + m.Words.Length * 40, w =>
    {
        w.Write(m.WidthPt);
        w.Write(m.HeightPt);
        w.Write(m.Words.Length);
        foreach (var word in m.Words)
        {
            WriteString(w, word.Text);
            w.Write(word.X0); w.Write(word.Y0); w.Write(word.X1); w.Write(word.Y1); w.Write(word.FontSize);
        }
    });

    public static PageLayout DecodePageLayout(byte[] payload) => Read(payload, r =>
    {
        float width = r.ReadSingle(), height = r.ReadSingle();
        Require(float.IsFinite(width) && float.IsFinite(height) && width >= 1 && height >= 1 && width <= 20_000 && height <= 20_000, "Tamaño de página inválido.");
        int count = r.ReadInt32();
        Require(count >= 0 && count <= Limits.MaxLayoutWords, "Demasiadas palabras en la página.");
        var words = new LayoutWord[count];
        for (int i = 0; i < count; i++)
        {
            var word = new LayoutWord(ReadString(r, Limits.MaxLayoutWordChars), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            Require(word.Text.Length > 0 && IsUnit(word.X0) && IsUnit(word.Y0) && IsUnit(word.X1) && IsUnit(word.Y1) &&
                    word.X1 >= word.X0 && word.Y1 >= word.Y0 && float.IsFinite(word.FontSize) && word.FontSize >= 0 && word.FontSize <= 2000,
                "Palabra con posición inválida.");
            words[i] = word;
        }
        return new PageLayout(width, height, words);
    });

    public static byte[] Encode(TranslateResult m) => Write(64 + m.Text.Length * 3, w => WriteString(w, m.Text));

    public static TranslateResult DecodeTranslateResult(byte[] payload) => Read(payload, r => new TranslateResult(ReadString(r, Limits.MaxTranslateChars * 3)));

    public static byte[] Encode(OcrPageResult m) => Write(w =>
    {
        w.Write(m.Words);
        w.Write((byte)m.Outcome);
        w.Write(m.Confidence);
    });

    public static OcrPageResult DecodeOcrPageResult(byte[] payload) => Read(payload, r =>
    {
        var m = new OcrPageResult(r.ReadInt32(), (OcrOutcome)r.ReadByte(), r.ReadByte());
        Require(m.Words >= 0 && m.Words <= 1_000_000 && Enum.IsDefined(m.Outcome) && m.Confidence <= 100, "Resultado de OCR inválido.");
        return m;
    });

    public static byte[] Encode(ImagesToPdfRequest m)
    {
        ArgumentNullException.ThrowIfNull(m);
        long total = m.Images.Sum(i => (long)i.Length);
        return Write((int)Math.Min(total + 64 + m.Images.Length * 4L, int.MaxValue), w =>
        {
            w.Write(m.Images.Length);
            foreach (var image in m.Images)
            {
                w.Write(image.Length);
                w.Write(image);
            }
            w.Write((int)m.PageSize);
            w.Write(m.MarginPt);
            w.Write((byte)m.Side);
            for (int i = 0; i < m.Images.Length; i++) w.Write(m.Turns is { } turns && i < turns.Length ? turns[i] : (byte)0);
        });
    }

    public static ImagesToPdfRequest DecodeImagesToPdf(byte[] payload) => Read(payload, r =>
    {
        int count = r.ReadInt32();
        Require(count > 0 && count <= Limits.MaxImagesPerPdf, "Número de imágenes inválido.");
        var images = new byte[count][];
        for (int i = 0; i < count; i++)
        {
            int length = r.ReadInt32();
            Require(length > 0 && length <= r.BaseStream.Length - r.BaseStream.Position, "Imagen truncada.");
            images[i] = r.ReadBytes(length);
        }
        var size = (ImagePageSize)r.ReadInt32();
        Require(Enum.IsDefined(size), "Tamaño de página inválido.");
        float margin = r.ReadSingle();
        Require(float.IsFinite(margin) && margin >= 0 && margin <= 144, "Margen inválido.");
        var side = (ImagePageSide)r.ReadByte();
        Require(Enum.IsDefined(side), "Orientación inválida.");
        byte[] turns = r.ReadBytes(count);
        Require(turns.Length == count && turns.All(t => t < 4), "Giro inválido.");
        return new ImagesToPdfRequest(images, size, margin) { Side = side, Turns = turns };
    });

    public static byte[] Encode(RedactRequest m) => Write(w =>
    {
        w.Write(m.Areas.Length);
        foreach (var a in m.Areas)
        {
            w.Write(a.PageIndex);
            w.Write(a.X1);
            w.Write(a.Y1);
            w.Write(a.X2);
            w.Write(a.Y2);
        }
    });

    public static RedactRequest DecodeRedact(byte[] payload) => Read(payload, r =>
    {
        int count = r.ReadInt32();
        Require(count > 0 && count <= Limits.MaxRedactAreas, "Número de zonas inválido.");
        var areas = new RedactArea[count];
        for (int i = 0; i < count; i++)
        {
            var a = new RedactArea(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            Require(a.PageIndex >= 0 && a.PageIndex < Limits.MaxPages, "Página fuera de rango.");
            Require(IsUnit(a.X1) && IsUnit(a.Y1) && IsUnit(a.X2) && IsUnit(a.Y2) && a.X2 > a.X1 && a.Y2 > a.Y1, "Zona inválida.");
            areas[i] = a;
        }
        return new RedactRequest(areas);
    });

    public static byte[] Encode(AddFreeTextRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.X);
        w.Write(m.Y);
        w.Write(m.Width);
        w.Write(m.FontSize);
        w.Write(m.Rgb);
        WriteString(w, m.Text);
        WriteMark(w, m.Mark);
        WriteFont(w, m.FallbackFont);
    });

    private static void WriteFont(BinaryWriter w, byte[]? font)
    {
        w.Write(font?.Length ?? 0);
        w.Write(font ?? []);
    }

    private static byte[]? ReadFont(BinaryReader r)
    {
        int length = r.ReadInt32();
        Require(length >= 0 && length <= Limits.MaxFontBytes && length <= r.BaseStream.Length - r.BaseStream.Position, "Fuente de tamaño inválido.");
        return length == 0 ? null : r.ReadBytes(length);
    }

    public static byte[] Encode(EditFreeTextRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.Index);
        w.Write(m.Check);
        WriteString(w, m.Text);
        w.Write(m.FontSize);
        w.Write(m.Rgb);
        WriteString(w, m.When);
        WriteFont(w, m.FallbackFont);
    });

    public static EditFreeTextRequest DecodeEditFreeText(byte[] payload) => Read(payload, r =>
    {
        var m = new EditFreeTextRequest(r.ReadInt32(), r.ReadInt32(), r.ReadUInt32(), ReadString(r, Limits.MaxFreeTextChars), r.ReadSingle(), r.ReadUInt32(),
            ReadString(r, MaxDateChars)) { FallbackFont = ReadFont(r) };
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages && m.Index >= 0, "Comentario fuera de rango.");
        Require(float.IsFinite(m.FontSize) && m.FontSize >= Limits.MinFreeTextSize && m.FontSize <= Limits.MaxFreeTextSize, "Tamaño de letra inválido.");
        Require(m.Rgb <= 0xFFFFFF, "Color inválido.");
        Require(m.Text.Trim().Length > 0 && !m.Text.Contains('\0'), "Texto vacío o inválido.");
        return m;
    });

    public static AddFreeTextRequest DecodeAddFreeText(byte[] payload) => Read(payload, r =>
    {
        var m = new AddFreeTextRequest(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadUInt32(),
            ReadString(r, Limits.MaxFreeTextChars), ReadMark(r)) { FallbackFont = ReadFont(r) };
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Página fuera de rango.");
        Require(IsUnit(m.X) && IsUnit(m.Y), "Posición fuera de la página.");
        Require(float.IsFinite(m.Width) && m.Width >= 0.02f && m.Width <= 1, "Ancho inválido.");
        Require(float.IsFinite(m.FontSize) && m.FontSize >= Limits.MinFreeTextSize && m.FontSize <= Limits.MaxFreeTextSize, "Tamaño de letra inválido.");
        Require(m.Rgb <= 0xFFFFFF, "Color inválido.");
        Require(m.Text.Trim().Length > 0 && !m.Text.Contains('\0'), "Texto vacío o inválido.");
        return m;
    });

    public static AddNoteRequest DecodeAddNote(byte[] payload) => Read(payload, r =>
    {
        var m = new AddNoteRequest(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadUInt32(), ReadString(r, Limits.MaxNoteChars),
            ReadString(r, Limits.MaxAuthorChars), ReadString(r, MaxDateChars), ReadString(r, MaxDateChars));
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Página fuera de rango.");
        Require(IsUnit(m.X) && IsUnit(m.Y), "Posición fuera de la página.");
        Require(m.Rgb <= 0xFFFFFF, "Color inválido.");
        Require(!m.Text.Contains('\0') && !m.Author.Contains('\0') && !m.Id.Contains('\0') && !m.When.Contains('\0'), "Texto inválido.");
        return m;
    });

    public static byte[] Encode(AddInkRequest m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return Write(w =>
        {
            w.Write(m.PageIndex);
            w.Write(m.Rgb);
            w.Write(m.Width);
            w.Write(m.Strokes.Length);
            foreach (var stroke in m.Strokes)
            {
                w.Write(stroke.Length);
                foreach (var p in stroke)
                {
                    w.Write(p.X);
                    w.Write(p.Y);
                }
            }
            WriteMark(w, m.Mark);
        });
    }

    public static AddInkRequest DecodeAddInk(byte[] payload) => Read(payload, r =>
    {
        int page = r.ReadInt32();
        uint rgb = r.ReadUInt32();
        float width = r.ReadSingle();
        int strokes = r.ReadInt32();
        Require(page >= 0 && page < Limits.MaxPages, "Página fuera de rango.");
        Require(rgb <= 0xFFFFFF, "Color inválido.");
        Require(IsStrokeWidth(width), "Grosor fuera de rango.");
        Require(strokes >= 1 && strokes <= Limits.MaxInkStrokes, "Número de trazos fuera de rango.");
        var result = new RelPoint[strokes][];
        for (int s = 0; s < strokes; s++)
        {
            int n = r.ReadInt32();
            Require(n >= 2 && n <= Limits.MaxInkPoints, "Número de puntos fuera de rango.");
            Require((long)n * 8 <= r.BaseStream.Length - r.BaseStream.Position, "Trazo incompleto.");
            var points = new RelPoint[n];
            for (int i = 0; i < n; i++)
            {
                var p = new RelPoint(r.ReadSingle(), r.ReadSingle());
                Require(IsUnit(p.X) && IsUnit(p.Y), "Punto fuera de la página.");
                points[i] = p;
            }
            result[s] = points;
        }
        return new AddInkRequest(page, rgb, width, result, ReadMark(r));
    });

    public static byte[] Encode(AddSignatureRequest m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return Write(w =>
        {
            w.Write(m.PageIndex);
            w.Write(m.Rgb);
            w.Write(m.Width);
            w.Write(m.X1);
            w.Write(m.Y1);
            w.Write(m.X2);
            w.Write(m.Y2);
            w.Write(m.Strokes.Length);
            foreach (var stroke in m.Strokes)
            {
                w.Write(stroke.Length);
                foreach (var p in stroke)
                {
                    w.Write(p.X);
                    w.Write(p.Y);
                }
            }
            WriteMark(w, m.Mark);
        });
    }

    public static AddSignatureRequest DecodeAddSignature(byte[] payload) => Read(payload, r =>
    {
        int page = r.ReadInt32();
        uint rgb = r.ReadUInt32();
        float width = r.ReadSingle();
        float x1 = r.ReadSingle(), y1 = r.ReadSingle(), x2 = r.ReadSingle(), y2 = r.ReadSingle();
        int strokes = r.ReadInt32();
        Require(page >= 0 && page < Limits.MaxPages, "Página fuera de rango.");
        Require(rgb <= 0xFFFFFF, "Color inválido.");
        Require(IsStrokeWidth(width), "Grosor fuera de rango.");
        Require(IsUnit(x1) && IsUnit(y1) && IsUnit(x2) && IsUnit(y2) && x2 > x1 && y2 > y1, "Recuadro fuera de la página.");
        Require(strokes >= 1 && strokes <= Limits.MaxSignatureStrokes, "Número de trazos fuera de rango.");
        var result = new RelPoint[strokes][];
        long total = 0;
        for (int s = 0; s < strokes; s++)
        {
            int n = r.ReadInt32();
            total += n;
            Require(n >= 1 && total <= Limits.MaxSignaturePoints, "Número de puntos fuera de rango.");
            Require((long)n * 8 <= r.BaseStream.Length - r.BaseStream.Position, "Trazo incompleto.");
            var points = new RelPoint[n];
            for (int i = 0; i < n; i++)
            {
                var p = new RelPoint(r.ReadSingle(), r.ReadSingle());
                Require(IsUnit(p.X) && IsUnit(p.Y), "Punto fuera del recuadro.");
                points[i] = p;
            }
            result[s] = points;
        }
        return new AddSignatureRequest(page, rgb, width, x1, y1, x2, y2, result, ReadMark(r));
    });

    public static byte[] Encode(AddShapeRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write((int)m.Kind);
        w.Write(m.Rgb);
        w.Write(m.Width);
        w.Write(m.X1);
        w.Write(m.Y1);
        w.Write(m.X2);
        w.Write(m.Y2);
        WriteMark(w, m.Mark);
    });

    public static AddShapeRequest DecodeAddShape(byte[] payload) => Read(payload, r =>
    {
        var m = new AddShapeRequest(r.ReadInt32(), (ShapeKind)r.ReadInt32(), r.ReadUInt32(), r.ReadSingle(),
            r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), ReadMark(r));
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Página fuera de rango.");
        Require(Enum.IsDefined(m.Kind), "Forma desconocida.");
        Require(m.Rgb <= 0xFFFFFF, "Color inválido.");
        Require(IsStrokeWidth(m.Width), "Grosor fuera de rango.");
        Require(IsUnit(m.X1) && IsUnit(m.Y1) && IsUnit(m.X2) && IsUnit(m.Y2), "Puntos fuera de la página.");
        return m;
    });

    public static byte[] Encode(AddStampRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write((int)m.Kind);
        w.Write(m.Rgb);
        w.Write(m.X);
        w.Write(m.Y);
        w.Write(m.English);
        WriteMark(w, m.Mark);
    });

    public static AddStampRequest DecodeAddStamp(byte[] payload) => Read(payload, r =>
    {
        var m = new AddStampRequest(r.ReadInt32(), (StampKind)r.ReadInt32(), r.ReadUInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadBoolean(), ReadMark(r));
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Página fuera de rango.");
        Require(Enum.IsDefined(m.Kind), "Sello desconocido.");
        Require(m.Rgb <= 0xFFFFFF, "Color inválido.");
        Require(IsUnit(m.X) && IsUnit(m.Y), "Posición fuera de la página.");
        return m;
    });

    public static byte[] Encode(AnnotationListResult m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return Write(w =>
        {
            w.Write(m.Truncated);
            w.Write(m.Items.Length);
            foreach (var a in m.Items)
            {
                w.Write(a.PageIndex);
                w.Write(a.Index);
                w.Write(a.Subtype);
                w.Write(a.Rgb);
                WriteString(w, Truncate(a.Contents, Limits.MaxNoteChars));
                w.Write(a.Bounds.X);
                w.Write(a.Bounds.Y);
                w.Write(a.Bounds.Width);
                w.Write(a.Bounds.Height);
                WriteString(w, Truncate(a.Author, Limits.MaxAuthorChars));
                WriteString(w, Truncate(a.Modified, MaxDateChars));
                WriteString(w, Truncate(a.Created, MaxDateChars));
                WriteString(w, Truncate(a.State, MaxDateChars));
                WriteString(w, Truncate(a.StateModel, MaxDateChars));
                w.Write(a.ReplyTo);
                w.Write(a.Grouped);
                w.Write(a.Flags);
                w.Write(a.HasFormat);
                w.Write(a.Incomplete || a.Contents.Length > Limits.MaxNoteChars);
                w.Write(a.FontSize);
                w.Write(a.ForeignDrawing);
            }
        });
    }

    /// <summary>Fechas, identificadores y nombres de estado de los comentarios.</summary>
    private const int MaxDateChars = 64;

    public static AnnotationListResult DecodeAnnotationList(byte[] payload) => Read(payload, r =>
    {
        bool truncated = r.ReadBoolean();
        int count = r.ReadInt32();
        Require(count >= 0 && count <= Limits.MaxListedAnnotations, "Demasiados comentarios.");
        var items = new AnnotationInfo[count];
        for (int i = 0; i < count; i++)
        {
            int page = r.ReadInt32(), index = r.ReadInt32(), subtype = r.ReadInt32(), rgb = r.ReadInt32();
            string contents = ReadString(r, Limits.MaxNoteChars);
            var b = new HitRect(0, r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            Require(page >= 0 && page < Limits.MaxPages && index >= 0 && subtype >= 0 && subtype < 64 && rgb >= -1 && rgb <= 0xFFFFFF,
                "Comentario con datos fuera de rango.");
            Require(float.IsFinite(b.X) && float.IsFinite(b.Y) && float.IsFinite(b.Width) && float.IsFinite(b.Height), "Posición inválida.");
            items[i] = new AnnotationInfo(page, index, subtype, rgb, contents, b)
            {
                Author = ReadString(r, Limits.MaxAuthorChars),
                Modified = ReadString(r, MaxDateChars),
                Created = ReadString(r, MaxDateChars),
                State = ReadString(r, MaxDateChars),
                StateModel = ReadString(r, MaxDateChars),
                ReplyTo = r.ReadInt32(),
                Grouped = r.ReadBoolean(),
                Flags = r.ReadInt32(),
                HasFormat = r.ReadBoolean(),
                Incomplete = r.ReadBoolean(),
                FontSize = r.ReadSingle(),
                ForeignDrawing = r.ReadBoolean(),
            };
            Require(float.IsFinite(items[i].FontSize) && items[i].FontSize >= 0 && items[i].FontSize <= 1000, "Tamaño de letra inválido.");
            Require(items[i].ReplyTo >= -1, "Comentario con datos fuera de rango.");
        }
        return new AnnotationListResult(items, truncated);
    });

    public static byte[] Encode(FormFieldList m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return Write(w =>
        {
            w.Write(m.Truncated);
            w.Write(m.Items.Length);
            foreach (var f in m.Items)
            {
                w.Write(f.PageIndex);
                w.Write(f.Index);
                w.Write((int)f.Type);
                w.Write(f.Flags);
                WriteString(w, Truncate(f.Name, Limits.MaxMessageChars));
                WriteString(w, Truncate(f.Label, Limits.MaxMessageChars));
                WriteString(w, Truncate(f.Value, Limits.MaxFieldValueChars));
                w.Write(f.IsChecked);
                WriteString(w, Truncate(f.ExportValue, Limits.MaxMessageChars));
                w.Write(f.Options.Length);
                foreach (var o in f.Options) WriteString(w, Truncate(o, Limits.MaxMessageChars));
                w.Write(f.SelectedIndex);
                w.Write(f.Bounds.X);
                w.Write(f.Bounds.Y);
                w.Write(f.Bounds.Width);
                w.Write(f.Bounds.Height);
            }
        });
    }

    public static FormFieldList DecodeFormFieldList(byte[] payload) => Read(payload, r =>
    {
        bool truncated = r.ReadBoolean();
        int count = r.ReadInt32();
        Require(count >= 0 && count <= Limits.MaxFormFields, "Demasiados campos.");
        var items = new FormFieldInfo[count];
        for (int i = 0; i < count; i++)
        {
            int page = r.ReadInt32(), index = r.ReadInt32(), type = r.ReadInt32(), flags = r.ReadInt32();
            string name = ReadString(r, Limits.MaxMessageChars);
            string label = ReadString(r, Limits.MaxMessageChars);
            string value = ReadString(r, Limits.MaxFieldValueChars);
            bool isChecked = r.ReadBoolean();
            string export = ReadString(r, Limits.MaxMessageChars);
            int optionCount = r.ReadInt32();
            Require(optionCount >= 0 && optionCount <= Limits.MaxFieldOptions, "Demasiadas opciones.");
            var options = new string[optionCount];
            for (int o = 0; o < optionCount; o++) options[o] = ReadString(r, Limits.MaxMessageChars);
            int selected = r.ReadInt32();
            var b = new HitRect(0, r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            Require(page >= 0 && page < Limits.MaxPages && index >= 0 && Enum.IsDefined((FormFieldType)type) &&
                    selected >= -1 && selected < Math.Max(1, optionCount), "Campo con datos fuera de rango.");
            items[i] = new FormFieldInfo(page, index, (FormFieldType)type, flags, name, label, value, isChecked, export, options, selected, b);
        }
        return new FormFieldList(items, truncated);
    });

    public static byte[] Encode(SetFormFieldRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.Index);
        w.Write((int)m.Action);
        WriteString(w, m.Text);
        w.Write(m.Checked);
        w.Write(m.OptionIndex);
    });

    public static SetFormFieldRequest DecodeSetFormField(byte[] payload) => Read(payload, r =>
    {
        var m = new SetFormFieldRequest(r.ReadInt32(), r.ReadInt32(), (FormFieldAction)r.ReadInt32(),
            ReadString(r, Limits.MaxFieldValueChars), r.ReadBoolean(), r.ReadInt32());
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages && m.Index >= 0 && m.Index < 100_000, "Campo fuera de rango.");
        Require(Enum.IsDefined(m.Action), "Acción desconocida.");
        Require(m.OptionIndex >= -1 && m.OptionIndex < Limits.MaxFieldOptions, "Opción fuera de rango.");
        return m;
    });

    public static byte[] Encode(ProtectRequest m) => WriteSensitive(16 + (m.OpenPassword.Length + m.PermissionsPassword.Length) * 3, w =>
    {
        WriteSecret(w, m.OpenPassword);
        WriteSecret(w, m.PermissionsPassword);
        w.Write((byte)((m.AllowPrint ? 1 : 0) | (m.AllowCopy ? 2 : 0) | (m.AllowModify ? 4 : 0) | (m.AllowAnnotate ? 8 : 0) | (m.AllowAssemble ? 16 : 0) | (m.AllowFillForms ? 32 : 0)));
    }, true);

    public static ProtectRequest DecodeProtect(byte[] payload) => Read(payload, r =>
    {
        string open = ReadString(r, Limits.MaxPasswordChars);
        string owner = ReadString(r, Limits.MaxPasswordChars);
        byte flags = r.ReadByte();
        Require(flags < 64, "Permisos inválidos.");
        Require(!open.Contains('\0') && !owner.Contains('\0'), "Contraseña inválida.");
        return new ProtectRequest(open, owner, (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0, (flags & 16) != 0, (flags & 32) != 0);
    });

    public static byte[] Encode(HiddenDataReport m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return Write(w =>
        {
            w.Write(m.InfoFields.Length);
            foreach (var f in m.InfoFields) WriteString(w, Truncate(f, Limits.MaxMessageChars));
            w.Write(m.Attachments);
            w.Write(m.Scripts);
            w.Write(m.Comments);
            w.Write(m.OutlineItems);
            w.Write(m.HasForm);
            w.Write(m.HasXmp);
            w.Write(m.PrivateData);
            w.Write(m.FilledFields);
            w.Write(m.Signatures);
            w.Write(m.Layers);
            w.Write(m.HiddenLayers);
            w.Write(m.Incomplete);
            var pages = m.LayerPages.Take(Limits.MaxPages).ToArray();
            w.Write(pages.Length);
            foreach (int p in pages) w.Write(p);
            var notes = m.NotAnalyzed.Take(MaxNotes).ToArray();
            w.Write(notes.Length);
            foreach (string n in notes) WriteString(w, Truncate(n, Limits.MaxMessageChars));
        });
    }

    private const int MaxNotes = 32;

    /// <summary>Las notas van truncadas para que todo quepa en una trama (documento máximo + 64 KiB).</summary>
    private const int MaxNoteChars = 600;

    public static byte[] Encode(ProcessedDocument m) => Write(m.Pdf.Length + 4096, w =>
    {
        var notes = m.Notes.Take(MaxNotes).ToArray();
        w.Write(notes.Length);
        for (int i = 0; i < notes.Length; i++)
        {
            w.Write((byte)(i < m.Sections.Length ? (int)m.Sections[i] : NoSection));
            WriteString(w, Truncate(notes[i], MaxNoteChars));
        }
        w.Write((byte)m.Verification);
        w.Write(m.Pdf.Length);
        w.Write(m.Pdf);
    });

    public static ProcessedDocument DecodeProcessedDocument(byte[] payload) => Read(payload, r =>
    {
        int n = r.ReadInt32();
        Require(n >= 0 && n <= MaxNotes, "Demasiadas notas.");
        var notes = new string[n];
        var sections = new List<NoteSection>();
        for (int i = 0; i < n; i++)
        {
            byte section = r.ReadByte();
            Require(section <= (byte)NoteSection.NotReviewed || section == NoSection, "Parte del informe desconocida.");
            if (section != NoSection) sections.Add((NoteSection)section);
            notes[i] = ReadString(r, MaxNoteChars);
        }
        Require(sections.Count == 0 || sections.Count == n, "Informe incompleto.");
        byte verification = r.ReadByte();
        Require(verification <= (byte)Verification.Failed, "Verificación desconocida.");
        // Un informe que dice a la vez «falló» y «se comprobó» daría una garantía falsa: no se acepta.
        Require(verification is (byte)Verification.None or (byte)Verification.Complete || !sections.Contains(NoteSection.Checked), "Informe contradictorio.");
        int length = r.ReadInt32();
        Require(length > 0 && length <= Limits.MaxDocumentBytes && length == r.BaseStream.Length - r.BaseStream.Position, "Documento con tamaño inválido.");
        byte[] pdf = r.ReadBytes(length);
        Require(pdf.AsSpan().StartsWith("%PDF-"u8), "El resultado no es un PDF.");
        return new ProcessedDocument(pdf, notes) { Sections = [.. sections], Verification = (Verification)verification };
    });

    private const byte NoSection = 255;

    public static byte[] Encode(DocumentLosses m) => Write(w =>
    {
        w.Write(m.Attachments);
        w.Write(m.Links);
        w.Write(m.HiddenLayers);
        w.Write(m.Tagged);
        w.Write(m.SourceOutline);
    });

    public static DocumentLosses DecodeLosses(byte[] payload) => Read(payload, r =>
    {
        var m = new DocumentLosses(r.ReadInt32(), r.ReadInt32(), r.ReadBoolean(), r.ReadBoolean(), r.ReadBoolean());
        Require(m.Attachments >= 0 && m.Links >= 0, "Recuentos inválidos.");
        return m;
    });

    public static HiddenDataReport DecodeHiddenReport(byte[] payload) => Read(payload, r =>
    {
        int n = r.ReadInt32();
        Require(n >= 0 && n <= 64, "Demasiados campos de información.");
        var fields = new string[n];
        for (int i = 0; i < n; i++) fields[i] = ReadString(r, Limits.MaxMessageChars);
        var m = new HiddenDataReport(fields, r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadBoolean())
        {
            HasXmp = r.ReadBoolean(),
            PrivateData = r.ReadInt32(),
            FilledFields = r.ReadInt32(),
            Signatures = r.ReadInt32(),
            Layers = r.ReadInt32(),
            HiddenLayers = r.ReadInt32(),
            Incomplete = r.ReadBoolean(),
        };
        int pageCount = r.ReadInt32();
        Require(pageCount >= 0 && pageCount <= Limits.MaxPages, "Demasiadas páginas con capas.");
        var layerPages = new int[pageCount];
        for (int i = 0; i < pageCount; i++)
        {
            layerPages[i] = r.ReadInt32();
            Require(layerPages[i] >= 0 && layerPages[i] < Limits.MaxPages, "Página con capas fuera de rango.");
        }
        int noteCount = r.ReadInt32();
        Require(noteCount >= 0 && noteCount <= MaxNotes, "Demasiadas notas.");
        var notes = new string[noteCount];
        for (int i = 0; i < noteCount; i++) notes[i] = ReadString(r, Limits.MaxMessageChars);
        m = m with { LayerPages = layerPages, NotAnalyzed = notes };
        Require(m.Attachments >= 0 && m.Scripts >= 0 && m.Comments >= 0 && m.OutlineItems >= 0 && m.PrivateData >= 0 && m.FilledFields >= 0 &&
                m.Signatures >= 0 && m.Layers >= 0 && m.HiddenLayers >= 0 && m.HiddenLayers <= m.Layers, "Recuentos inválidos.");
        return m;
    });

    public static byte[] Encode(SanitizeRequest m) => Write(w =>
    {
        w.Write(m.RemoveComments);
        w.Write(m.KeepOutline);
        w.Write((int)m.Form);
        w.Write(m.RasterizeLayerPages);
    });

    public static SanitizeRequest DecodeSanitize(byte[] payload) => Read(payload, r =>
    {
        var m = new SanitizeRequest(r.ReadBoolean(), r.ReadBoolean(), (FormCleanup)r.ReadInt32(), r.ReadBoolean());
        Require(Enum.IsDefined(m.Form), "Opción de formulario inválida.");
        return m;
    });

    public static byte[] Encode(MoveAnnotationRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.Index);
        w.Write(m.Subtype);
        w.Write(m.X1);
        w.Write(m.Y1);
        w.Write(m.X2);
        w.Write(m.Y2);
    });

    public static MoveAnnotationRequest DecodeMoveAnnotation(byte[] payload) => Read(payload, r =>
    {
        var m = new MoveAnnotationRequest(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages && m.Index >= 0 && m.Index < 100_000 && m.Subtype >= 0 && m.Subtype < 64,
            "Comentario fuera de rango.");
        Require(IsUnit(m.X1) && IsUnit(m.Y1) && IsUnit(m.X2) && IsUnit(m.Y2) && m.X2 > m.X1 && m.Y2 > m.Y1, "Recuadro fuera de la página.");
        return m;
    });

    public static byte[] Encode(DeleteAnnotationRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.Index);
        w.Write(m.Subtype);
        w.Write(m.Check);
    });

    private static void WriteMark(BinaryWriter w, AnnotationMark? mark)
    {
        WriteString(w, mark?.Author ?? "");
        WriteString(w, mark?.When ?? "");
        WriteString(w, mark?.Id ?? "");
    }

    private static AnnotationMark? ReadMark(BinaryReader r)
    {
        var mark = new AnnotationMark(ReadString(r, Limits.MaxAuthorChars), ReadString(r, MaxDateChars), ReadString(r, MaxDateChars));
        Require(!mark.Author.Contains('\0') && !mark.When.Contains('\0') && !mark.Id.Contains('\0'), "Texto inválido.");
        return mark is { Author: "", When: "", Id: "" } ? null : mark;
    }

    public static byte[] Encode(AddReplyRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.Index);
        w.Write(m.Subtype);
        w.Write(m.Check);
        WriteString(w, m.Text);
        WriteString(w, m.State);
        WriteMark(w, m.Mark);
    });

    public static AddReplyRequest DecodeAddReply(byte[] payload) => Read(payload, r =>
    {
        var m = new AddReplyRequest(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadUInt32(), ReadString(r, Limits.MaxNoteChars), ReadString(r, MaxDateChars), ReadMark(r));
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages && m.Index >= 0 && m.Index < 100_000 && m.Subtype >= 0 && m.Subtype < 64,
            "Comentario fuera de rango.");
        Require(!m.Text.Contains('\0') && (m.State.Length == 0 ? m.Text.Trim().Length > 0 : AddReplyRequest.IsState(m.State)), "Respuesta inválida.");
        return m;
    });

    public static byte[] Encode(EditAnnotationRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.Index);
        w.Write(m.Subtype);
        w.Write(m.Check);
        WriteString(w, m.Text);
        WriteString(w, m.When);
    });

    public static EditAnnotationRequest DecodeEditAnnotation(byte[] payload) => Read(payload, r =>
    {
        var m = new EditAnnotationRequest(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadUInt32(), ReadString(r, Limits.MaxNoteChars), ReadString(r, MaxDateChars));
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages && m.Index >= 0 && m.Index < 100_000 && m.Subtype >= 0 && m.Subtype < 64,
            "Comentario fuera de rango.");
        Require(!m.Text.Contains('\0') && !m.When.Contains('\0'), "Texto inválido.");
        return m;
    });

    public static byte[] Encode(RecolorAnnotationRequest m) => Write(w =>
    {
        w.Write(m.PageIndex);
        w.Write(m.Index);
        w.Write(m.Subtype);
        w.Write(m.Check);
        w.Write(m.Rgb);
        WriteString(w, m.When);
    });

    public static RecolorAnnotationRequest DecodeRecolorAnnotation(byte[] payload) => Read(payload, r =>
    {
        var m = new RecolorAnnotationRequest(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadUInt32(), r.ReadUInt32(), ReadString(r, MaxDateChars));
        RequireComment(new CommentRef(m.PageIndex, m.Index, m.Subtype, m.Check));
        Require(m.Rgb <= 0xFFFFFF && !m.When.Contains('\0'), "Color inválido.");
        return m;
    });

    private static void RequireComment(CommentRef c) =>
        Require(c.PageIndex >= 0 && c.PageIndex < Limits.MaxPages && c.Index >= 0 && c.Index < 100_000 && c.Subtype >= 0 && c.Subtype < 64, "Comentario fuera de rango.");

    public static byte[] Encode(SetStatesRequest m) => Write(w =>
    {
        w.Write(m.Items.Length);
        foreach (var c in m.Items)
        {
            w.Write(c.PageIndex);
            w.Write(c.Index);
            w.Write(c.Subtype);
            w.Write(c.Check);
        }
        WriteString(w, m.Text);
        WriteString(w, m.State);
        WriteMark(w, m.Mark);
    });

    public static SetStatesRequest DecodeSetStates(byte[] payload) => Read(payload, r =>
    {
        int count = r.ReadInt32();
        Require(count > 0 && count <= Limits.MaxBatchComments, "Cantidad de comentarios fuera de rango.");
        var items = new CommentRef[count];
        var seen = new HashSet<(int, int)>(count);
        for (int i = 0; i < count; i++)
        {
            items[i] = new CommentRef(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadUInt32());
            RequireComment(items[i]);
            Require(seen.Add((items[i].PageIndex, items[i].Index)), "Comentario repetido.");
        }
        var m = new SetStatesRequest(items, ReadString(r, Limits.MaxNoteChars), ReadString(r, MaxDateChars), ReadMark(r));
        Require(!m.Text.Contains('\0') && AddReplyRequest.IsState(m.State), "Estado inválido.");
        return m;
    });

    public static byte[] Encode(SaveDocumentRequest m) => Write(w =>
    {
        w.Write(m.AllowSignatureLoss);
        w.Write(m.QuarterTurns);
    });

    public static SaveDocumentRequest DecodeSaveDocument(byte[] payload) => Read(payload, r =>
    {
        var m = new SaveDocumentRequest(r.ReadBoolean(), r.ReadInt32());
        Require(m.QuarterTurns is >= 0 and <= 3, "Giro inválido.");
        return m;
    });

    public static DeleteAnnotationRequest DecodeDeleteAnnotation(byte[] payload) => Read(payload, r =>
    {
        var m = new DeleteAnnotationRequest(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadUInt32());
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages && m.Index >= 0 && m.Index < 100_000 && m.Subtype >= 0 && m.Subtype < 64,
            "Comentario fuera de rango.");
        return m;
    });

    public static byte[] Encode(CompressRequest m) => Write(w =>
    {
        w.Write(m.MaxDpi);
        w.Write(m.Quality);
        w.Write(m.Again);
        w.Write(m.MaxBytes);
    });

    public static CompressRequest DecodeCompress(byte[] payload) => Read(payload, r =>
    {
        var m = new CompressRequest(r.ReadInt32(), r.ReadInt32(), r.ReadBoolean(), r.ReadInt64());
        Require(m.MaxDpi is >= Limits.MinCompressDpi and <= Limits.MaxCompressDpi, "Resolución fuera de rango.");
        Require(m.Quality is >= Limits.MinCompressQuality and <= Limits.MaxCompressQuality, "Calidad fuera de rango.");
        Require(m.MaxBytes is >= 0 and <= 1L << 40, "Tamaño fuera de rango.");
        return m;
    });

    public static byte[] Encode(CompressProgress m) => Write(w =>
    {
        w.Write((byte)m.Phase);
        w.Write(m.Done);
        w.Write(m.Total);
    });

    public static CompressProgress DecodeCompressProgress(byte[] payload) => Read(payload, r =>
    {
        var m = new CompressProgress((CompressPhase)r.ReadByte(), r.ReadInt32(), r.ReadInt32());
        Require(m.Phase <= CompressPhase.Checking && m.Done >= 0 && m.Total >= m.Done, "Avance inválido.");
        return m;
    });

    public static byte[] Encode(CompressEstimate m) => Write(w =>
    {
        w.Write(m.Saved);
        w.Write(m.Images);
    });

    public static CompressEstimate DecodeCompressEstimate(byte[] payload) => Read(payload, r =>
    {
        var m = new CompressEstimate(r.ReadInt64(), r.ReadInt32());
        Require(m.Saved is >= 0 and <= Limits.MaxDocumentBytes && m.Images >= 0, "Estimación inválida.");
        return m;
    });

    public static byte[] Encode(CompressResult m)
    {
        ArgumentNullException.ThrowIfNull(m);
        var payload = new byte[CompressHeaderSize + m.Pdf.Length];
        BinaryPrimitives.WriteInt32LittleEndian(payload, m.ImagesRecompressed);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4), m.PagesReverted);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(8), m.Page);
        m.Pdf.CopyTo(payload, CompressHeaderSize);
        return payload;
    }

    public static CompressResult DecodeCompressResult(byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        Require(payload.Length > CompressHeaderSize && payload.Length - CompressHeaderSize <= Limits.MaxDocumentBytes, "Resultado de compresión con tamaño inválido.");
        int images = BinaryPrimitives.ReadInt32LittleEndian(payload);
        int reverted = BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(4));
        int page = BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(8));
        Require(images >= 0 && reverted >= 0 && reverted <= Limits.MaxPages && page is >= -1 and < Limits.MaxPages, "Estadísticas de compresión inválidas.");
        return new CompressResult(images, reverted, payload[CompressHeaderSize..], page);
    }

    /// <summary>Lo que va antes del PDF en un <see cref="CompressResult"/>.</summary>
    public const int CompressHeaderSize = 12;

    public static SourceRenderRequest DecodeSourceRender(byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        Require(payload.Length == 4 + 24, "Solicitud de miniatura con tamaño incorrecto.");
        int source = BinaryPrimitives.ReadInt32LittleEndian(payload);
        Require(source >= 1 && source <= Limits.MaxSources, "Documento de origen fuera de rango.");
        return new SourceRenderRequest(source, DecodeRenderPage(payload[4..]));
    }

    public static byte[] Encode(BuildDocumentRequest m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return Write(5 + m.Pages.Length * 13, w =>
        {
            w.Write(m.KeepSources);
            w.Write(m.Pages.Length);
            foreach (var p in m.Pages)
            {
                w.Write(p.Source);
                w.Write(p.PageIndex);
                w.Write(p.QuarterTurns);
                w.Write(p.Shape is not null);
                if (p.Shape is not { } s) continue;
                foreach (float value in (float[])[s.Left, s.Top, s.Right, s.Bottom, s.WidthPt, s.HeightPt]) w.Write(value);
                w.Write(s.Scale);
            }
        });
    }

    public static SourceInfo DecodeSourceInfo(byte[] payload) => Read(payload, r =>
    {
        int id = r.ReadInt32();
        int count = r.ReadInt32();
        bool encrypted = r.ReadBoolean(), signed = r.ReadBoolean(), form = r.ReadBoolean();
        Require(id >= 1 && id <= Limits.MaxSources, "Identificador de documento fuera de rango.");
        Require(count >= 1 && count <= Limits.MaxPages, "Número de páginas fuera de rango.");
        Require((long)count * 8 == r.BaseStream.Length - r.BaseStream.Position, "Tabla de páginas con tamaño incorrecto.");
        return new SourceInfo(id, count, ReadPageSizes(r, count), encrypted, signed, form);
    });

    public static BuildDocumentRequest DecodeBuildDocument(byte[] payload) => Read(payload, r =>
    {
        bool keep = r.ReadBoolean();
        int count = r.ReadInt32();
        Require(count >= 1 && count <= Limits.MaxPages, "Número de páginas fuera de rango.");
        Require((long)count * 13 <= r.BaseStream.Length - r.BaseStream.Position, "Lista de páginas con tamaño incorrecto.");
        var pages = new PagePick[count];
        for (int i = 0; i < count; i++)
        {
            var p = new PagePick(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            if (r.ReadBoolean())
            {
                p = p with { Shape = new PageShape(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadBoolean()) };
                Require(p.Shape.IsValid, "Recorte o tamaño de página fuera de rango.");
            }
            Require(p.IsBlank ? p.Shape is { Resizes: true, Crops: false } && p.PageIndex == 0 : p.Source >= 0 && p.Source <= Limits.MaxSources, "Documento de origen fuera de rango.");
            Require(p.PageIndex >= 0 && p.PageIndex < Limits.MaxPages, "Página fuera de rango.");
            Require(p.QuarterTurns >= 0 && p.QuarterTurns <= 3, "Giro fuera de rango.");
            pages[i] = p;
        }
        return new BuildDocumentRequest(pages, keep);
    });

    private static void WriteRect(BinaryWriter w, HitRect r)
    {
        w.Write(r.Match); w.Write(r.X); w.Write(r.Y); w.Write(r.Width); w.Write(r.Height);
    }

    private static void WriteRects(BinaryWriter w, HitRect[] rects)
    {
        w.Write(rects.Length);
        foreach (var r in rects) WriteRect(w, r);
    }

    public static byte[] Encode(OpenFileHandleRequest m) => Write(w =>
    {
        w.Write(m.Handle);
        w.Write(m.Length);
        w.Write(m.Password is not null);
        if (m.Password is not null) WriteString(w, m.Password);
    });

    public static OpenFileHandleRequest DecodeOpenFileHandle(byte[] payload) => Read(payload, r =>
    {
        long handle = r.ReadInt64();
        long length = r.ReadInt64();
        Require(handle > 0, "Identificador de archivo inválido.");
        Require(length > 0 && length <= Limits.MaxDocumentBytes, "Tamaño de documento fuera de rango.");
        string? password = r.ReadBoolean() ? ReadString(r, Limits.MaxPasswordChars) : null;
        return new OpenFileHandleRequest(handle, length, password);
    });

    // ---------- Decodificación ----------

    public static OpenDocumentRequest DecodeOpenDocument(byte[] payload) => Read(payload, r =>
    {
        int length = r.ReadInt32();
        Require(length > 0 && length <= Limits.MaxDocumentBytes, "Tamaño de documento fuera de rango.");
        Require(length <= r.BaseStream.Length - r.BaseStream.Position, "Documento truncado.");
        byte[] data = r.ReadBytes(length);
        string? password = null;
        if (r.ReadBoolean())
        {
            password = ReadString(r, Limits.MaxPasswordChars);
        }
        return new OpenDocumentRequest(data, password);
    });

    public static DocumentInfo DecodeDocumentInfo(byte[] payload) => Read(payload, r =>
    {
        int count = r.ReadInt32();
        Require(count >= 0 && count <= Limits.MaxPages, "Número de páginas fuera de rango.");
        Require((long)count * 8 + 2 == r.BaseStream.Length - r.BaseStream.Position, "Tabla de páginas con tamaño incorrecto.");
        var pages = ReadPageSizes(r, count);
        byte flag = r.ReadByte();
        Require(((flag >> 3) & 3) <= (int)FormKind.Xfa, "Indicador de permisos inválido.");
        byte print = r.ReadByte();
        Require(print <= 3, "Indicador de impresión inválido.");
        return new DocumentInfo(count, pages, (flag & 1) != 0, (flag & 2) != 0, (flag & 4) != 0, (FormKind)((flag >> 3) & 3), (flag & 32) != 0, (flag & 64) != 0, (flag & 128) != 0,
            (print & 1) != 0, (print & 2) != 0);
    });

    public static RenderPageRequest DecodeRenderPage(byte[] payload) => Read(payload, r =>
    {
        var m = new RenderPageRequest(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), (ReadingMode)r.ReadInt32(), (CommentView)r.ReadInt32());
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Índice de página fuera de rango.");
        Require(IsValidBitmapSize(m.PixelWidth, m.PixelHeight), "Tamaño de mapa de bits fuera de rango.");
        Require(m.Rotation is >= 0 and <= 3, "Rotación inválida.");
        Require(Enum.IsDefined(m.Mode), "Modo de lectura desconocido.");
        Require(Enum.IsDefined(m.Comments), "Vista de comentarios desconocida.");
        return m;
    });

    /// <summary>
    /// Valida un mapa de bits contra lo pedido y lo devuelve sin copiar los píxeles (Offset = cabecera).
    /// </summary>
    public static PageBitmap DecodePageBitmap(byte[] payload, RenderPageRequest expected)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(expected);
        Require(payload.Length >= PageBitmapHeaderSize, "Mapa de bits truncado.");
        int width = BinaryPrimitives.ReadInt32LittleEndian(payload);
        int height = BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(4));
        // Con rotación de 90/270 el trabajador intercambia ancho y alto.
        bool swapped = expected.Rotation % 2 == 1;
        int ew = swapped ? expected.PixelHeight : expected.PixelWidth;
        int eh = swapped ? expected.PixelWidth : expected.PixelHeight;
        Require(width == ew && height == eh, "El mapa de bits no tiene el tamaño solicitado.");
        long bytes = (long)width * height * 4;
        Require(bytes == payload.Length - PageBitmapHeaderSize, "Datos de píxeles con tamaño incorrecto.");
        return new PageBitmap(width, height, payload, PageBitmapHeaderSize);
    }

    public static ExtractTextRequest DecodeExtractText(byte[] payload) => Read(payload, r =>
    {
        var m = new ExtractTextRequest(r.ReadInt32());
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Índice de página fuera de rango.");
        return m;
    });

    public static byte[] EncodePassword(string password) => WriteSensitive(8 + password.Length * 3, w => WriteSecret(w, password), true);

    public static string DecodePassword(byte[] payload) => Read(payload, r =>
    {
        string password = ReadString(r, Limits.MaxPasswordChars);
        Require(password.Length > 0 && !password.Contains('\0'), "Contraseña inválida.");
        return password;
    });

    public static PageText DecodePageText(byte[] payload) => Read(payload, r => new PageText(ReadString(r, Limits.MaxPageTextChars)));

    public static WorkerError DecodeError(byte[] payload) => Read(payload, r =>
    {
        int code = r.ReadInt32();
        var c = Enum.IsDefined((WorkerErrorCode)code) ? (WorkerErrorCode)code : WorkerErrorCode.Unknown;
        return new WorkerError(c, ReadString(r, Limits.MaxMessageChars));
    });

    public static WorkerHello DecodeHello(byte[] payload) => Read(payload, r =>
    {
        int version = r.ReadInt32();
        Require(version == ProtocolVersion, $"Versión de protocolo incompatible: {version}.");
        return new WorkerHello(version, ReadStrings(r), ReadStrings(r));
    });

    public static SelfTestResult DecodeSelfTest(byte[] payload) => Read(payload, r => new SelfTestResult(ReadStrings(r)));

    public static DocumentOutline DecodeOutline(byte[] payload, int pageCount) => Read(payload, r =>
    {
        int count = r.ReadInt32();
        Require(count >= 0 && count <= Limits.MaxOutlineItems, "Índice demasiado grande.");
        var items = new OutlineItem[count];
        for (int i = 0; i < count; i++)
        {
            int level = r.ReadInt32();
            Require(level >= 0 && level < Limits.MaxOutlineDepth, "Nivel de índice fuera de rango.");
            string title = ReadString(r, Limits.MaxMessageChars);
            int page = r.ReadInt32();
            Require(page >= -1 && page < pageCount, "Entrada de índice con página fuera de rango.");
            items[i] = new OutlineItem(level, title, page);
        }
        return new DocumentOutline(items);
    });

    public static DocumentProperties DecodeProperties(byte[] payload) => Read(payload, r =>
    {
        int count = r.ReadInt32();
        Require(count >= 0 && count <= Limits.MaxProperties, "Demasiadas propiedades.");
        var entries = new PropertyEntry[count];
        for (int i = 0; i < count; i++)
        {
            entries[i] = new PropertyEntry(ReadString(r, Limits.MaxMessageChars), ReadString(r, Limits.MaxMessageChars));
        }
        return new DocumentProperties(entries);
    });

    public static SearchPageRequest DecodeSearchPage(byte[] payload) => Read(payload, r =>
    {
        int page = r.ReadInt32();
        Require(page >= 0 && page < Limits.MaxPages, "Índice de página fuera de rango.");
        string query = ReadString(r, Limits.MaxSearchQueryChars);
        Require(query.Length > 0, "Texto de búsqueda vacío.");
        var request = new SearchPageRequest(page, query, r.ReadBoolean(), r.ReadBoolean(), r.ReadBoolean(), r.ReadInt32());
        Require(request.Excerpts is >= 0 and <= Limits.MaxSearchExcerptsPerPage, "Demasiados fragmentos.");
        return request;
    });

    public static SearchHits DecodeSearchHits(byte[] payload) => Read(payload, r =>
    {
        int matches = r.ReadInt32();
        int count = r.ReadInt32();
        Require(matches >= 0 && matches <= Limits.MaxSearchRectsPerPage, "Número de coincidencias fuera de rango.");
        Require(count >= 0 && count <= Limits.MaxSearchRectsPerPage, "Demasiados rectángulos de resaltado.");
        Require((long)count * 20 <= r.BaseStream.Length - r.BaseStream.Position, "Lista de rectángulos con tamaño incorrecto.");
        var rects = new HitRect[count];
        for (int i = 0; i < count; i++)
        {
            var h = new HitRect(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            Require(h.Match >= 0 && h.Match < matches, "Rectángulo asociado a una coincidencia inexistente.");
            Require(IsUnit(h.X) && IsUnit(h.Y) && IsUnit(h.Width) && IsUnit(h.Height) &&
                    h.X + h.Width <= 1.001f && h.Y + h.Height <= 1.001f, "Rectángulo de resaltado fuera de la página.");
            rects[i] = h;
        }
        int texts = r.ReadInt32();
        Require(texts >= 0 && texts <= Math.Min(matches, Limits.MaxSearchExcerptsPerPage), "Demasiados fragmentos.");
        var excerpts = new SearchExcerpt[texts];
        for (int i = 0; i < texts; i++)
        {
            var e = new SearchExcerpt(ReadString(r, Limits.MaxSearchExcerptChars), r.ReadInt32(), r.ReadInt32());
            Require(e.Start >= 0 && e.Length >= 0 && e.Start <= e.Text.Length && e.Length <= e.Text.Length - e.Start, "Fragmento mal formado.");
            excerpts[i] = e;
        }
        return new SearchHits(matches, rects, excerpts);
    });

    private static bool IsUnit(float v) => float.IsFinite(v) && v >= 0f && v <= 1f;

    private static bool IsStrokeWidth(float v) => float.IsFinite(v) && v >= 0.25f && v <= 50f;

    private static HitRect ReadRect(BinaryReader r)
    {
        var h = new HitRect(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        Require(IsUnit(h.X) && IsUnit(h.Y) && IsUnit(h.Width) && IsUnit(h.Height) &&
                h.X + h.Width <= 1.001f && h.Y + h.Height <= 1.001f, "Rectángulo fuera de la página.");
        return h;
    }

    private static HitRect[] ReadRects(BinaryReader r)
    {
        int count = r.ReadInt32();
        Require(count >= 0 && count <= Limits.MaxSearchRectsPerPage, "Demasiados rectángulos.");
        var rects = new HitRect[count];
        for (int i = 0; i < count; i++) rects[i] = ReadRect(r);
        return rects;
    }

    public static SelectTextRequest DecodeSelectText(byte[] payload) => Read(payload, r =>
    {
        var m = new SelectTextRequest(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Índice de página fuera de rango.");
        Require(IsUnit(m.X1) && IsUnit(m.Y1) && IsUnit(m.X2) && IsUnit(m.Y2), "Punto de selección fuera de la página.");
        return m;
    });

    public static TextSelection DecodeTextSelection(byte[] payload) => Read(payload, r =>
        new TextSelection(ReadString(r, Limits.MaxPageTextChars), ReadRects(r)));

    public static PageLinks DecodePageLinks(byte[] payload, int pageCount) => Read(payload, r =>
    {
        int count = r.ReadInt32();
        Require(count >= 0 && count <= Limits.MaxLinksPerPage, "Demasiados enlaces.");
        var links = new PageLink[count];
        for (int i = 0; i < count; i++)
        {
            int kind = r.ReadInt32();
            Require(Enum.IsDefined((LinkKind)kind), "Tipo de enlace desconocido.");
            var rect = ReadRect(r);
            int page = r.ReadInt32();
            string target = ReadString(r, Limits.MaxUriChars);
            if ((LinkKind)kind == LinkKind.Internal) Require(page >= 0 && page < pageCount, "Enlace a una página inexistente.");
            links[i] = new PageLink((LinkKind)kind, rect, page, target);
        }
        return new PageLinks(links);
    });

    public static AttachmentList DecodeAttachments(byte[] payload) => Read(payload, r =>
    {
        int count = r.ReadInt32();
        Require(count >= 0 && count <= Limits.MaxAttachments, "Demasiados adjuntos.");
        var items = new AttachmentInfo[count];
        for (int i = 0; i < count; i++)
        {
            var a = new AttachmentInfo(r.ReadInt32(), ReadString(r, Limits.MaxMessageChars), r.ReadInt64());
            Require(a.Index >= 0 && a.Index < Limits.MaxAttachments, "Índice de adjunto fuera de rango.");
            Require(a.Size >= -1 && a.Size <= Limits.MaxDocumentBytes, "Tamaño de adjunto fuera de rango.");
            items[i] = a;
        }
        return new AttachmentList(items);
    });

    public static int DecodeIndex(byte[] payload, int max) => Read(payload, r =>
    {
        int index = r.ReadInt32();
        Require(index >= 0 && index < max, "Índice fuera de rango.");
        return index;
    });

    public static RotatePageRequest DecodeRotatePage(byte[] payload) => Read(payload, r =>
    {
        var m = new RotatePageRequest(r.ReadInt32(), r.ReadInt32());
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Página fuera de rango.");
        Require(m.QuarterTurns is -1 or 1 or 2, "Giro no válido.");
        return m;
    });

    public static PageSize DecodePageSize(byte[] payload) => Read(payload, r => ReadPageSizes(r, 1)[0]);

    public static void RequireEmpty(byte[] payload) => Require(payload.Length == 0, "Se esperaba un mensaje vacío.");

    // ---------- Utilidades ----------

    public static bool IsValidBitmapSize(int width, int height) =>
        width > 0 && height > 0 &&
        width <= Limits.MaxBitmapDimension && height <= Limits.MaxBitmapDimension &&
        (long)width * height <= Limits.MaxBitmapPixels;

    private static PageSize[] ReadPageSizes(BinaryReader r, int count)
    {
        var pages = new PageSize[count];
        for (int i = 0; i < count; i++)
        {
            float w = r.ReadSingle();
            float h = r.ReadSingle();
            Require(IsValidPageDimension(w) && IsValidPageDimension(h), $"Tamaño de la página {i + 1} inválido.");
            pages[i] = new PageSize(w, h);
        }
        return pages;
    }

    private static bool IsValidPageDimension(float v) => float.IsFinite(v) && v > 0 && v <= Limits.MaxPageSizePoints;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ProtocolException(message);
    }

    private static byte[] Write(Action<BinaryWriter> body) => Write(256, body);

    private static byte[] Write(int capacity, Action<BinaryWriter> body)
    {
        using var ms = new MemoryStream(capacity);
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            body(w);
        }
        return ms.ToArray();
    }

    /// <summary>
    /// Como <see cref="Write(int, Action{BinaryWriter})"/>, pero con contraseñas: la capacidad se reserva de antemano
    /// (para que el búfer no se realoje dejando copias) y el búfer intermedio se borra al terminar.
    /// </summary>
    private static byte[] WriteSensitive(int capacity, Action<BinaryWriter> body, bool sensitive)
    {
        if (!sensitive) return Write(capacity, body);
        var ms = new MemoryStream(capacity);
        try
        {
            using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
            {
                body(w);
            }
            return ms.ToArray();
        }
        finally
        {
            Array.Clear(ms.GetBuffer());
            ms.Dispose();
        }
    }

    /// <summary>Escribe una contraseña y borra la copia temporal en UTF-8.</summary>
    private static void WriteSecret(BinaryWriter w, string s)
    {
        byte[] bytes = StrictUtf8.GetBytes(s);
        try
        {
            w.Write(bytes.Length);
            w.Write(bytes);
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    private static T Read<T>(byte[] payload, Func<BinaryReader, T> body)
    {
        ArgumentNullException.ThrowIfNull(payload);
        using var ms = new MemoryStream(payload, writable: false);
        using var r = new BinaryReader(ms, Encoding.UTF8);
        T result;
        try
        {
            result = body(r);
        }
        catch (EndOfStreamException)
        {
            throw new ProtocolException("Mensaje truncado.");
        }
        catch (DecoderFallbackException)
        {
            throw new ProtocolException("Texto con codificación inválida.");
        }
        Require(ms.Position == ms.Length, "Bytes sobrantes al final del mensaje.");
        return result;
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static void WriteString(BinaryWriter w, string s)
    {
        byte[] bytes = StrictUtf8.GetBytes(s);
        w.Write(bytes.Length);
        w.Write(bytes);
    }

    private static string ReadString(BinaryReader r, int maxChars)
    {
        int byteLength = r.ReadInt32();
        // UTF-8 usa como máximo 3 bytes por carácter UTF-16.
        Require(byteLength >= 0 && (long)byteLength <= (long)maxChars * 3, "Texto demasiado largo.");
        Require(byteLength <= r.BaseStream.Length - r.BaseStream.Position, "Texto truncado.");
        byte[] raw = r.ReadBytes(byteLength);
        string s = StrictUtf8.GetString(raw);
        Array.Clear(raw); // puede ser una contraseña
        Require(s.Length <= maxChars, "Texto demasiado largo.");
        return s;
    }

    private const int MaxListItems = 256;

    private static void WriteStrings(BinaryWriter w, string[] items)
    {
        w.Write(items.Length);
        foreach (var s in items) WriteString(w, Truncate(s, Limits.MaxMessageChars));
    }

    private static string[] ReadStrings(BinaryReader r)
    {
        int count = r.ReadInt32();
        Require(count >= 0 && count <= MaxListItems, "Lista demasiado larga.");
        var items = new string[count];
        for (int i = 0; i < count; i++) items[i] = ReadString(r, Limits.MaxMessageChars);
        return items;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
