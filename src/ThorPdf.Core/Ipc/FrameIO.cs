using System.Buffers.Binary;

namespace ThorPdf.Core.Ipc;

/// <summary>Tipos de mensaje del protocolo broker ↔ trabajador.</summary>
public enum MessageType : byte
{
    Hello = 1,
    OpenDocument = 10,
    DocumentInfo = 11,
    RenderPage = 20,
    PageBitmap = 21,
    ExtractText = 30,
    PageText = 31,
    CloseDocument = 40,
    SelfTest = 50,
    SelfTestResult = 51,
    GetOutline = 60,
    Outline = 61,
    GetProperties = 62,
    Properties = 63,
    SearchPage = 64,
    SearchHits = 65,
    SelectText = 66,
    TextSelection = 67,
    GetLinks = 68,
    PageLinks = 69,
    ListAttachments = 70,
    Attachments = 71,
    GetAttachment = 72,
    AttachmentData = 73,
    LoadSource = 74,
    SourceInfo = 75,
    BuildDocument = 76,
    BuiltDocument = 77,
    RenderSourcePage = 78,
    CompressDocument = 79,
    CompressedDocument = 80,
    AddMarkup = 81,
    AddNote = 82,
    UndoAnnotation = 83,
    SaveDocument = 84,
    SavedDocument = 85,
    AnnotationUndone = 86,
    AddInk = 87,
    AddShape = 88,
    AddStamp = 89,
    ListAnnotations = 90,
    AnnotationList = 91,
    DeleteAnnotation = 92,
    ListFormFields = 93,
    FormFields = 94,
    SetFormField = 95,
    AddSignature = 96,
    ListPageAnnotations = 97,
    MoveAnnotation = 98,
    InspectHidden = 99,
    HiddenReport = 100,
    Sanitize = 101,
    SanitizedDocument = 102,
    Protect = 103,
    ProtectedDocument = 104,
    RemoveProtection = 105,
    UnprotectedDocument = 106,
    /// <summary>Contraseña de permisos (propietario) para cambiar o quitar la protección. Respuesta: Ok.</summary>
    UnlockOwner = 107,
    AddFreeText = 108,
    Redact = 109,
    RedactedDocument = 110,
    ImagesToPdf = 111,
    ImagesPdf = 112,
    OcrPage = 113,
    OcrPageResult = 114,
    Translate = 115,
    Translated = 116,
    GetPageLayout = 117,
    PageLayout = 118,
    RotatePage = 119,
    PageRotated = 120,
    DetectFormFields = 121,
    FormFieldsDetected = 122,
    AddFormFields = 123,
    FormFieldsAdded = 124,
    GetTextBlocks = 125,
    TextBlocks = 126,
    ReplaceTextBlock = 127,
    TextReplaced = 128,
    UndoTextEdit = 129,
    GetImages = 130,
    Images = 131,
    MoveImage = 132,
    ImageMoved = 133,
    DeleteImage = 134,
    ReplaceImage = 135,
    MoveTextBlock = 136,
    AddText = 137,
    AddImage = 138,
    OpenFileHandle = 140,
    Placed = 139,
    /// <summary>Cambia el texto de una nota conservando lo demás. Respuesta: Ok.</summary>
    EditAnnotation = 141,
    /// <summary>Quita de verdad los comentarios eliminados que todavía se podían recuperar. Respuesta: cuántos eran.</summary>
    PurgeAnnotations = 142,
    AnnotationsPurged = 143,
    /// <summary>Responde a un comentario o le pone un estado. Respuesta: Ok.</summary>
    AddReply = 144,
    /// <summary>
    /// Comprueba el archivo recién escrito (identificador de solo lectura) contra lo último que generó el motor. Respuesta: Ok, o
    /// Error con <see cref="WorkerErrorCode.VerificationFailed"/>.
    /// </summary>
    VerifyFile = 145,
    /// <summary>Qué tienen las páginas elegidas que un documento nuevo no conserva (la carga es la de BuildDocument). Respuesta: Losses.</summary>
    InspectLosses = 146,
    Losses = 147,
    /// <summary>Cambia el color de una nota conservando lo demás. Respuesta: Ok.</summary>
    RecolorAnnotation = 148,
    /// <summary>Pone el mismo estado a varios comentarios, todos o ninguno. Respuesta: Ok.</summary>
    SetStates = 149,
    /// <summary>Suelta los documentos que se cargaron para combinar. Respuesta: Ok.</summary>
    ReleaseSources = 150,
    /// <summary>Gira, recorta o hace transparente una imagen. Respuesta: Placed.</summary>
    AdjustImage = 151,
    /// <summary>Una imagen con sus datos, para copiarla a otro documento (la carga es la de DeleteImage). Respuesta: ImageContent.</summary>
    GetImageContent = 152,
    ImageContent = 153,
    /// <summary>Pone en la página una imagen copiada. Respuesta: Placed.</summary>
    PasteImage = 154,
    /// <summary>Cuánto pesaría el documento comprimido así, sin comprimirlo (la carga es la de CompressDocument). Respuesta: CompressEstimate.</summary>
    EstimateCompression = 155,
    CompressEstimate = 156,
    /// <summary>Cambiar un cuadro de texto ya puesto. Respuesta: Ok.</summary>
    EditFreeText = 157,
    /// <summary>Qué letras de un texto no tiene la fuente de un párrafo, antes de cambiarlo. Respuesta: LettersChecked.</summary>
    CheckLetters = 158,
    LettersChecked = 159,
    /// <summary>Lo que se ve en una página, con estilos, líneas e imágenes, para convertirla (la carga es la de ExtractText). Respuesta: PageContent.</summary>
    GetPageContent = 160,
    PageContent = 161,
    /// <summary>Dibuja una parte de la página, con o sin texto y sin fondo. Respuesta: PageBitmap.</summary>
    RenderPart = 162,
    /// <summary>
    /// CompressDocument empieza el trabajo y cada ContinueCompression hace un trozo corto, para informar el avance y poder cancelar entre uno y otro.
    /// Respuesta de los dos: CompressProgress, y al final CompressedDocument.
    /// </summary>
    ContinueCompression = 163,
    CompressProgress = 164,
    /// <summary>Abandona la compresión en curso. Respuesta: Ok.</summary>
    CancelCompression = 165,
    // Respuestas genéricas en valores altos, separadas de las solicitudes (antes 90/99/100 chocaban con mensajes nuevos).
    Ok = 250,
    Error = 251,
    Shutdown = 252,
}

/// <summary>Error de protocolo: la otra parte envió datos inválidos. Se trata como hostil.</summary>
public sealed class ProtocolException(string message) : Exception(message);

/// <summary>
/// Tramas binarias: [longitud uint32 LE][tipo byte][carga]. La longitud se valida
/// contra un máximo antes de reservar memoria.
/// </summary>
public static class FrameIO
{
    public const int HeaderSize = 5;

    public static async Task WriteAsync(Stream stream, MessageType type, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var header = new byte[HeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(header, checked((uint)payload.Length));
        header[4] = (byte)type;
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        if (!payload.IsEmpty)
        {
            await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        }
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Lee una trama. Devuelve null si el otro extremo cerró la conexión limpiamente antes de la cabecera.</summary>
    public static async Task<(MessageType Type, byte[] Payload)?> ReadAsync(Stream stream, int maxPayloadBytes, CancellationToken ct)
    {
        if (await ReadHeaderAsync(stream, maxPayloadBytes, ct).ConfigureAwait(false) is not { } header) return null;
        return (header.Type, await ReadPayloadAsync(stream, header.Length, ct).ConfigureAwait(false));
    }

    /// <summary>Clave en <see cref="Exception.Data"/>: cuántos bytes hacían falta cuando el destino no los pudo reservar.</summary>
    public const string NeededBytes = "ThorPdf.NeededBytes";

    /// <summary>Pide todo el espacio antes de escribir. Si no lo hay, el error lleva cuánto se necesitaba.</summary>
    public static void Reserve(Stream target, long length)
    {
        ArgumentNullException.ThrowIfNull(target);
        try
        {
            target.SetLength(length);
        }
        catch (IOException ex)
        {
            ex.Data[NeededBytes] = length;
            throw;
        }
    }

    /// <summary>
    /// Como <see cref="ReadAsync"/>, pero una trama del tipo <paramref name="bulk"/> se escribe por partes en
    /// <paramref name="target"/> a medida que llega, sin tenerla entera en memoria. Si el destino falla (un disco lleno), se sigue
    /// leyendo hasta el final y se descarta: así el canal queda sincronizado y el motor, útil para reintentar.
    /// </summary>
    /// <param name="progress">Se llama con cada parte: guardar en una unidad lenta no es estar colgado.</param>
    public static async Task<(MessageType Type, byte[] Payload, Exception? TargetError)?> ReadIntoAsync(Stream stream, int maxPayloadBytes, MessageType bulk,
        Stream target, Action? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (await ReadHeaderAsync(stream, maxPayloadBytes, ct).ConfigureAwait(false) is not { } header) return null;
        if (header.Type != bulk) return (header.Type, await ReadPayloadAsync(stream, header.Length, ct).ConfigureAwait(false), null);
        Exception? failed = null;
        try
        {
            // El tamaño se conoce desde el principio: si no cabe, se sabe antes de escribir nada.
            if (target.CanSeek) Reserve(target, target.Position + header.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failed = ex;
        }
        byte[] part = System.Buffers.ArrayPool<byte>.Shared.Rent(1 << 20);
        try
        {
            for (long left = header.Length; left > 0;)
            {
                int read = await stream.ReadAsync(part.AsMemory(0, (int)Math.Min(part.Length, left)), ct).ConfigureAwait(false);
                if (read == 0) throw new EndOfStreamException();
                left -= read;
                try
                {
                    if (failed is null) await target.WriteAsync(part.AsMemory(0, read), ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failed = ex;
                }
                progress?.Invoke();
            }
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(part, clearArray: true); // lleva partes del documento
        }
        return (header.Type, [], failed);
    }

    private static async Task<(MessageType Type, int Length)?> ReadHeaderAsync(Stream stream, int maxPayloadBytes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var header = new byte[HeaderSize];
        int read = await stream.ReadAtLeastAsync(header, HeaderSize, throwOnEndOfStream: false, ct).ConfigureAwait(false);
        if (read == 0)
        {
            return null;
        }
        if (read < HeaderSize)
        {
            throw new ProtocolException("Trama truncada.");
        }

        uint length = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (length > (uint)maxPayloadBytes)
        {
            throw new ProtocolException($"Trama de {length} bytes supera el máximo permitido.");
        }

        var type = (MessageType)header[4];
        if (!Enum.IsDefined(type))
        {
            throw new ProtocolException($"Tipo de mensaje desconocido: {header[4]}.");
        }

        return (type, (int)length);
    }

    private static async Task<byte[]> ReadPayloadAsync(Stream stream, int length, CancellationToken ct)
    {
        if (length == 0) return [];
        var payload = PayloadPool.Rent(length);
        await stream.ReadExactlyAsync(payload, ct).ConfigureAwait(false);
        return payload;
    }
}
