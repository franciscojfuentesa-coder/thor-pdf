using System.IO;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Sandbox;

namespace ThorPdf.App.Engine;

/// <summary>El motor aislado terminó, se colgó o respondió algo inválido. El documento debe reabrirse.</summary>
public sealed class EngineFaultedException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Error que el motor informó de forma controlada.</summary>
public sealed class EngineErrorException(WorkerErrorCode code, string message) : Exception(L.M(message))
{
    public WorkerErrorCode Code { get; } = code;
}

/// <summary>
/// Lado broker de un trabajador de render. Un cliente = un documento = un proceso aislado,
/// de modo que un PDF malicioso que tumbe su motor no afecta a las demás pestañas.
/// Todas las respuestas se validan como entrada no confiable.
/// </summary>
public sealed class RenderClient : IAsyncDisposable
{
    private readonly SandboxedProcess _process;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Proceso del motor (para medir su memoria).</summary>
    public int ProcessId => _process.ProcessId;

    /// <summary>No hay ninguna solicitud en curso con el motor.</summary>
    public bool IsIdle => _gate.CurrentCount > 0;
    private bool _faulted;

    public WorkerHello Hello { get; }
    public IReadOnlyList<string> IsolationNotes => _process.Notes;
    public bool IsAppContainer => _process.IsAppContainer;
    public bool IsFaulted => _faulted;

    private RenderClient(SandboxedProcess process, WorkerHello hello)
    {
        _process = process;
        Hello = hello;
    }

    /// <summary>Configuración normal: aislamiento completo.</summary>
    public static SandboxOptions DefaultOptions() => new()
    {
        UseAppContainer = Environment.GetEnvironmentVariable("THORPDF_UNSAFE_NO_APPCONTAINER") != "1",
        LessPrivileged = Environment.GetEnvironmentVariable("THORPDF_LPAC") == "1",
        MemoryLimitBytes = Limits.WorkerMemoryLimitBytes,
    };

    public static Task<RenderClient> StartAsync(string? probeDirectory, CancellationToken ct) =>
        StartAsync(probeDirectory, DefaultOptions(), selfMitigations: true, ct);

    public static async Task<RenderClient> StartAsync(string? probeDirectory, SandboxOptions options, bool selfMitigations, CancellationToken ct)
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "ThorPdf.Worker.exe");
        var args = new List<string>();
        if (probeDirectory is not null) { args.Add("--probe"); args.Add(probeDirectory); }
        if (!selfMitigations) args.Add("--no-self-mitigations");

        var process = await Task.Run(() => SandboxedProcess.Start(exe, args, options), ct).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var received = await FrameIO.ReadAsync(process.FromWorker, Limits.MaxResponsePayloadBytes, timeout.Token).ConfigureAwait(false);
            if (received is not { } frame)
            {
                string code = process.TryGetExitCode(2000) is { } c ? L.M(SandboxedProcess.DescribeExitCode(c)) : L.T("desconocido");
                throw new EngineFaultedException(
                    L.F($"El motor de render terminó al iniciar (código de salida {code}). Use Seguridad → Diagnóstico para identificar la causa."));
            }
            if (frame.Type != MessageType.Hello)
            {
                throw new EngineFaultedException(L.T("El motor de render envió un saludo inesperado."));
            }
            return new RenderClient(process, MessageCodec.DecodeHello(frame.Payload));
        }
        catch (Exception ex) when (ex is OperationCanceledException or ProtocolException or IOException)
        {
            string code = process.TryGetExitCode(2000) is { } c ? L.M(SandboxedProcess.DescribeExitCode(c)) : L.T("sigue en ejecución");
            process.Dispose();
            throw new EngineFaultedException(L.F($"El motor de render no respondió al iniciar (código de salida {code})."), ex);
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    public async Task<DocumentInfo> OpenAsync(byte[] data, string? password, CancellationToken ct)
    {
        var (type, payload) = await SendSensitiveAsync(MessageType.OpenDocument,
            MessageCodec.Encode(new OpenDocumentRequest(data, password)), Limits.OpenTimeout, ct, Limits.MaxResponsePayloadBytes).ConfigureAwait(false);
        Expect(type, MessageType.DocumentInfo);
        return MessageCodec.DecodeDocumentInfo(payload);
    }

    /// <summary>
    /// Abre el PDF desde el disco: el motor recibe un identificador de solo lectura de ese archivo y lo lee por partes,
    /// sin copiarlo entero a su memoria.
    /// </summary>
    public async Task<DocumentInfo> OpenFileAsync(Microsoft.Win32.SafeHandles.SafeFileHandle file, long length, string? password, CancellationToken ct)
    {
        long handle = _process.ShareReadOnly(file);
        var (type, payload) = await SendSensitiveAsync(MessageType.OpenFileHandle,
            MessageCodec.Encode(new OpenFileHandleRequest(handle, length, password)), Limits.OpenTimeout, ct, Limits.MaxResponsePayloadBytes).ConfigureAwait(false);
        Expect(type, MessageType.DocumentInfo);
        return MessageCodec.DecodeDocumentInfo(payload);
    }

    public async Task<PageBitmap> RenderAsync(RenderPageRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.RenderPage, MessageCodec.Encode(request), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.PageBitmap);
        return MessageCodec.DecodePageBitmap(payload, request);
    }

    /// <summary>Lo que se ve en una página, con sus estilos, líneas e imágenes, para convertirla.</summary>
    public async Task<PageContent> GetPageContentAsync(int pageIndex, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.GetPageContent, MessageCodec.Encode(new ExtractTextRequest(pageIndex)), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.PageContent);
        return MessageCodec.DecodePageContent(payload);
    }

    /// <summary>Una parte de la página, con fondo transparente (BGRA).</summary>
    public async Task<PageBitmap> RenderPartAsync(RenderPartRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.RenderPart, MessageCodec.Encode(request), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.PageBitmap);
        return MessageCodec.DecodePageBitmap(payload, new RenderPageRequest(request.PageIndex, request.PixelWidth, request.PixelHeight, 0));
    }

    public async Task AddMarkupAsync(AddMarkupRequest request, CancellationToken ct)
    {
        var (type, _) = await ChangeAsync(MessageType.AddMarkup, () => MessageCodec.Encode(request), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.Ok);
    }

    public async Task AddNoteAsync(AddNoteRequest request, CancellationToken ct)
    {
        var (type, _) = await ChangeAsync(MessageType.AddNote, () => MessageCodec.Encode(request), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.Ok);
    }

    /// <summary>Un cambio en el documento que responde «Ok».</summary>
    private async Task SendOkAsync(MessageType type, byte[] payload, CancellationToken ct)
    {
        var (reply, _) = await ChangeAsync(type, () => payload, Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(reply, MessageType.Ok);
    }

    public Task AddInkAsync(AddInkRequest request, CancellationToken ct) => SendOkAsync(MessageType.AddInk, MessageCodec.Encode(request), ct);

    public Task AddShapeAsync(AddShapeRequest request, CancellationToken ct) => SendOkAsync(MessageType.AddShape, MessageCodec.Encode(request), ct);

    public Task AddSignatureAsync(AddSignatureRequest request, CancellationToken ct) => SendOkAsync(MessageType.AddSignature, MessageCodec.Encode(request), ct);

    // Con la fuente aparte: así todos los cambios que la usan comparten una sola copia en la memoria.
    public async Task AddFreeTextAsync(AddFreeTextRequest request, CancellationToken ct)
    {
        var (reply, _) = await ChangeAsync(MessageType.AddFreeText, () => MessageCodec.Encode(request), Limits.RequestTimeout, ct, request.FallbackFont).ConfigureAwait(false);
        Expect(reply, MessageType.Ok);
    }

    public async Task EditFreeTextAsync(EditFreeTextRequest request, CancellationToken ct)
    {
        var (reply, _) = await ChangeAsync(MessageType.EditFreeText, () => MessageCodec.Encode(request), Limits.RequestTimeout, ct, request.FallbackFont).ConfigureAwait(false);
        Expect(reply, MessageType.Ok);
    }

    public Task AddStampAsync(AddStampRequest request, CancellationToken ct) => SendOkAsync(MessageType.AddStamp, MessageCodec.Encode(request), ct);

    public async Task<byte[]> ProtectAsync(ProtectRequest request, CancellationToken ct)
    {
        var (type, payload) = await SendSensitiveAsync(MessageType.Protect, MessageCodec.Encode(request), Limits.BuildTimeout, ct, Limits.MaxDocumentBytes).ConfigureAwait(false);
        Expect(type, MessageType.ProtectedDocument);
        return payload;
    }

    /// <summary>Traducción local: la primera vez en cada dirección carga y verifica el modelo (unos segundos).</summary>
    public async Task<string> TranslateAsync(TranslateRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.Translate, MessageCodec.Encode(request), Limits.BuildTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.Translated);
        return MessageCodec.DecodeTranslateResult(payload).Text;
    }

    /// <summary>OCR de una página: puede tardar varios segundos por página (300 ppp).</summary>
    public async Task<OcrPageResult> OcrPageAsync(OcrPageRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.OcrPage, MessageCodec.Encode(request), Limits.BuildTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.OcrPageResult);
        return MessageCodec.DecodeOcrPageResult(payload);
    }

    public async Task<byte[]> ImagesToPdfAsync(ImagesToPdfRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.ImagesToPdf, MessageCodec.Encode(request), Limits.BuildTimeout, ct, Limits.MaxDocumentBytes).ConfigureAwait(false);
        Expect(type, MessageType.ImagesPdf);
        return payload;
    }

    public async Task<ProcessedDocument> RedactAsync(RedactRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.Redact, MessageCodec.Encode(request), Limits.BuildTimeout, ct, Limits.MaxFramePayloadBytes).ConfigureAwait(false);
        Expect(type, MessageType.RedactedDocument);
        return MessageCodec.DecodeProcessedDocument(payload);
    }

    public async Task UnlockOwnerAsync(string password, CancellationToken ct)
    {
        var (type, _) = await SendSensitiveAsync(MessageType.UnlockOwner, MessageCodec.EncodePassword(password), Limits.RequestTimeout, ct, Limits.MaxResponsePayloadBytes).ConfigureAwait(false);
        Expect(type, MessageType.Ok);
    }

    /// <summary>Envía una trama que lleva una contraseña y la borra de memoria en cuanto se envió.</summary>
    private async Task<(MessageType Type, byte[] Payload)> SendSensitiveAsync(MessageType type, byte[] frame, TimeSpan timeout, CancellationToken ct, int maxReply)
    {
        try
        {
            return await RequestAsync(type, frame, timeout, ct, maxReply).ConfigureAwait(false);
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(frame);
        }
    }

    public async Task<byte[]> RemoveProtectionAsync(CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.RemoveProtection, ReadOnlyMemory<byte>.Empty, Limits.BuildTimeout, ct, Limits.MaxDocumentBytes).ConfigureAwait(false);
        Expect(type, MessageType.UnprotectedDocument);
        return payload;
    }

    public async Task<HiddenDataReport> InspectHiddenAsync(CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.InspectHidden, ReadOnlyMemory<byte>.Empty, Limits.OpenTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.HiddenReport);
        return MessageCodec.DecodeHiddenReport(payload);
    }

    public async Task<ProcessedDocument> SanitizeAsync(SanitizeRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.Sanitize, MessageCodec.Encode(request), Limits.BuildTimeout, ct, Limits.MaxFramePayloadBytes).ConfigureAwait(false);
        Expect(type, MessageType.SanitizedDocument);
        return MessageCodec.DecodeProcessedDocument(payload);
    }

    public async Task<AnnotationListResult> ListPageAnnotationsAsync(int pageIndex, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.ListPageAnnotations, MessageCodec.EncodeIndex(pageIndex), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.AnnotationList);
        return MessageCodec.DecodeAnnotationList(payload);
    }

    public Task MoveAnnotationAsync(MoveAnnotationRequest request, CancellationToken ct) =>
        SendOkAsync(MessageType.MoveAnnotation, MessageCodec.Encode(request), ct);

    public Task EditAnnotationAsync(EditAnnotationRequest request, CancellationToken ct) =>
        SendOkAsync(MessageType.EditAnnotation, MessageCodec.Encode(request), ct);

    public Task AddReplyAsync(AddReplyRequest request, CancellationToken ct) =>
        SendOkAsync(MessageType.AddReply, MessageCodec.Encode(request), ct);

    public Task RecolorAnnotationAsync(RecolorAnnotationRequest request, CancellationToken ct) =>
        SendOkAsync(MessageType.RecolorAnnotation, MessageCodec.Encode(request), ct);

    public async Task SetStatesAsync(SetStatesRequest request, CancellationToken ct)
    {
        byte[] payload = MessageCodec.Encode(request);
        var (type, _) = await ChangeAsync(MessageType.SetStates, () => payload, Limits.BuildTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.Ok);
    }

    /// <summary>Hace otra vez un cambio que se deshizo: el documento está como cuando se hizo, así que el mismo pedido da lo mismo.</summary>
    /// <returns>Si fue un cambio en la página, cuántos se pueden deshacer; si no, 0.</returns>
    public async Task<int> RedoAsync(ChangeStep step, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(step.Type, step.Encode(), Limits.BuildTimeout, ct, change: step).ConfigureAwait(false);
        switch (type)
        {
            case MessageType.TextReplaced:
                return MessageCodec.DecodeTextEditResult(payload).UndoDepth;
            case MessageType.Placed:
                return MessageCodec.DecodePlaceResult(payload).UndoDepth;
            case MessageType.ImageMoved:
                return MessageCodec.DecodeIndex(payload, 31);
            default:
                Expect(type, MessageType.Ok);
                return 0;
        }
    }

    public Task DeleteAnnotationAsync(DeleteAnnotationRequest request, CancellationToken ct) =>
        SendOkAsync(MessageType.DeleteAnnotation, MessageCodec.Encode(request), ct);

    public async Task<FormFieldList> ListFormFieldsAsync(CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.ListFormFields, ReadOnlyMemory<byte>.Empty, Limits.OpenTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.FormFields);
        return MessageCodec.DecodeFormFieldList(payload);
    }

    public Task SetFormFieldAsync(SetFormFieldRequest request, CancellationToken ct) =>
        SendOkAsync(MessageType.SetFormField, MessageCodec.Encode(request), ct);

    public async Task<AnnotationListResult> ListAnnotationsAsync(CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.ListAnnotations, ReadOnlyMemory<byte>.Empty, Limits.OpenTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.AnnotationList);
        return MessageCodec.DecodeAnnotationList(payload);
    }

    /// <summary>Gira una página del documento abierto (cambio pendiente hasta guardar) y devuelve su tamaño nuevo.</summary>
    public async Task<PageSize> RotatePageAsync(RotatePageRequest request, CancellationToken ct)
    {
        var (type, payload) = await ChangeAsync(MessageType.RotatePage, () => MessageCodec.Encode(request), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.PageRotated);
        return MessageCodec.DecodePageSize(payload);
    }

    /// <summary>Párrafos editables de una página (editar texto).</summary>
    public async Task<TextBlockInfo[]> GetTextBlocksAsync(int pageIndex, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.GetTextBlocks, MessageCodec.EncodeIndex(pageIndex), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.TextBlocks);
        return MessageCodec.DecodeTextBlocks(payload);
    }

    /// <summary>Qué letras del texto no tiene la fuente del párrafo. No cambia nada.</summary>
    public async Task<CheckLettersResult> CheckLettersAsync(CheckLettersRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.CheckLetters, MessageCodec.Encode(request), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.LettersChecked);
        return MessageCodec.DecodeCheckLettersResult(payload);
    }

    /// <summary>Reemplaza el texto de un párrafo en el documento abierto (cambio pendiente hasta guardar).</summary>
    public async Task<TextEditResult> ReplaceTextBlockAsync(ReplaceTextRequest request, CancellationToken ct)
    {
        var (type, payload) = await ChangeAsync(MessageType.ReplaceTextBlock, () => MessageCodec.Encode(request), Limits.BuildTimeout, ct, request.FallbackFont).ConfigureAwait(false);
        Expect(type, MessageType.TextReplaced);
        return MessageCodec.DecodeTextEditResult(payload);
    }

    /// <summary>Imágenes movibles de una página.</summary>
    public async Task<PageImageInfo[]> GetImagesAsync(int pageIndex, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.GetImages, MessageCodec.EncodeIndex(pageIndex), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.Images);
        return MessageCodec.DecodeImages(payload);
    }

    /// <summary>Mueve o cambia el tamaño de una imagen; devuelve si se puede deshacer.</summary>
    public async Task<PlaceResult> MoveImageAsync(MoveImageRequest request, CancellationToken ct) =>
        await PlaceAsync(MessageType.MoveImage, () => MessageCodec.Encode(request), ct).ConfigureAwait(false);

    public async Task<PlaceResult> MoveTextBlockAsync(MoveTextRequest request, CancellationToken ct) =>
        await PlaceAsync(MessageType.MoveTextBlock, () => MessageCodec.Encode(request), ct).ConfigureAwait(false);

    public async Task<PlaceResult> AddTextAsync(AddTextRequest request, CancellationToken ct) =>
        await PlaceAsync(MessageType.AddText, () => MessageCodec.Encode(request), ct, request.FallbackFont).ConfigureAwait(false);

    public async Task<PlaceResult> AddImageAsync(AddImageRequest request, CancellationToken ct) =>
        await PlaceAsync(MessageType.AddImage, () => MessageCodec.Encode(request), ct, request.Data).ConfigureAwait(false);

    /// <summary>Gira, recorta o hace transparente una imagen.</summary>
    public async Task<PlaceResult> AdjustImageAsync(AdjustImageRequest request, CancellationToken ct) =>
        await PlaceAsync(MessageType.AdjustImage, () => MessageCodec.Encode(request), ct).ConfigureAwait(false);

    /// <summary>Los datos de una imagen, para copiarla a otro documento. No cambia nada.</summary>
    public async Task<ImageContent> GetImageContentAsync(int pageIndex, PageImageInfo image, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.GetImageContent, MessageCodec.EncodeImageRef(pageIndex, image), Limits.BuildTimeout, ct, Limits.MaxImageBytes + 1024).ConfigureAwait(false);
        Expect(type, MessageType.ImageContent);
        return MessageCodec.DecodeImageContent(payload);
    }

    public async Task<PlaceResult> PasteImageAsync(PasteImageRequest request, CancellationToken ct) =>
        await PlaceAsync(MessageType.PasteImage, () => MessageCodec.Encode(request), ct, request.Image.Data).ConfigureAwait(false);

    private async Task<PlaceResult> PlaceAsync(MessageType request, Func<ReadOnlyMemory<byte>> body, CancellationToken ct, byte[]? shared = null)
    {
        var (type, payload) = await ChangeAsync(request, body, Limits.BuildTimeout, ct, shared).ConfigureAwait(false);
        Expect(type, MessageType.Placed);
        return MessageCodec.DecodePlaceResult(payload);
    }

    /// <summary>Devuelve cuántos cambios se pueden deshacer (0: no se puede).</summary>
    public async Task<int> DeleteImageAsync(int pageIndex, PageImageInfo image, CancellationToken ct)
    {
        var (type, payload) = await ChangeAsync(MessageType.DeleteImage, () => MessageCodec.EncodeImageRef(pageIndex, image), Limits.BuildTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.ImageMoved);
        return MessageCodec.DecodeIndex(payload, 31);
    }

    /// <summary>Devuelve cuántos cambios se pueden deshacer (0: no se puede).</summary>
    public async Task<int> ReplaceImageAsync(ReplaceImageRequest request, CancellationToken ct)
    {
        var (type, payload) = await ChangeAsync(MessageType.ReplaceImage, () => MessageCodec.Encode(request), Limits.BuildTimeout, ct, request.Data).ConfigureAwait(false);
        Expect(type, MessageType.ImageMoved);
        return MessageCodec.DecodeIndex(payload, 31);
    }

    /// <summary>Deshace la última edición de texto: el motor vuelve a la copia previa y devuelve el documento.</summary>
    public async Task<DocumentInfo> UndoTextEditAsync(CancellationToken ct)
    {
        var (type, payload) = await ChangeAsync(MessageType.UndoTextEdit, () => ReadOnlyMemory<byte>.Empty, Limits.OpenTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.DocumentInfo);
        return MessageCodec.DecodeDocumentInfo(payload);
    }

    /// <summary>Campos propuestos a partir de los cuadros dibujados en una página (identificar formularios).</summary>
    public async Task<FormFieldProposal[]> DetectFormFieldsAsync(int pageIndex, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.DetectFormFields, MessageCodec.EncodeIndex(pageIndex), Limits.BuildTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.FormFieldsDetected);
        return MessageCodec.DecodeFormFields(payload);
    }

    /// <summary>El documento completo con los campos agregados (el visor lo vuelve a cargar como cambio pendiente).</summary>
    public async Task<byte[]> AddFormFieldsAsync(AddFormFieldsRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.AddFormFields, MessageCodec.Encode(request), Limits.BuildTimeout, ct, Limits.MaxDocumentBytes).ConfigureAwait(false);
        Expect(type, MessageType.FormFieldsAdded);
        return payload;
    }

    /// <summary>Deshace la última operación de comentarios en el motor y devuelve la página afectada.</summary>
    public async Task<int> UndoAnnotationAsync(CancellationToken ct)
    {
        var (type, payload) = await ChangeAsync(MessageType.UndoAnnotation, () => ReadOnlyMemory<byte>.Empty, Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.AnnotationUndone);
        return MessageCodec.DecodeIndex(payload, Limits.MaxPages);
    }

    /// <summary>El documento con los comentarios añadidos (actualización incremental generada en el motor).</summary>
    public Task<byte[]> SaveWithChangesAsync(CancellationToken ct) => SaveWithChangesAsync(new SaveDocumentRequest(AllowSignatureLoss: true), ct);

    /// <summary>Si guardar invalidaría la firma digital y no se aceptó, el motor responde SignatureAtRisk y no guarda.</summary>
    public async Task<byte[]> SaveWithChangesAsync(SaveDocumentRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.SaveDocument, MessageCodec.Encode(request), Limits.BuildTimeout, ct, Limits.MaxDocumentBytes).ConfigureAwait(false);
        Expect(type, MessageType.SavedDocument);
        return payload;
    }

    /// <summary>
    /// Como <see cref="SaveWithChangesAsync(SaveDocumentRequest, CancellationToken)"/>, pero va directo al archivo a medida que llega:
    /// la ventana no tiene el documento entero en memoria. Lanza el error del destino si no se pudo escribir; el motor sigue bien.
    /// </summary>
    public async Task SaveToAsync(SaveDocumentRequest request, Stream target, CancellationToken ct)
    {
        var (type, _) = await RequestAsync(MessageType.SaveDocument, MessageCodec.Encode(request), Limits.BuildTimeout, ct, Limits.MaxDocumentBytes,
            bulk: (MessageType.SavedDocument, target)).ConfigureAwait(false);
        Expect(type, MessageType.SavedDocument);
    }

    /// <summary>
    /// El motor lee del disco el archivo que se acaba de escribir y comprueba que sea lo último que generó. Lanza
    /// <see cref="EngineErrorException"/> con <see cref="WorkerErrorCode.VerificationFailed"/> si no.
    /// </summary>
    public async Task VerifyFileAsync(Microsoft.Win32.SafeHandles.SafeFileHandle file, long length, CancellationToken ct)
    {
        long handle;
        try
        {
            handle = _process.ShareReadOnly(file);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // El motor cayó después de generar el archivo: aquí es donde se descubre.
            if (_process.TryGetExitCode(100) is not null) Fault();
            throw new EngineFaultedException(L.T("El motor de render se cerró inesperadamente."), ex);
        }
        var (type, _) = await RequestAsync(MessageType.VerifyFile, MessageCodec.Encode(new OpenFileHandleRequest(handle, length, null)), Limits.BuildTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.Ok);
    }

    /// <summary>
    /// Comprime el documento abierto en el motor aislado y devuelve el PDF nuevo con sus estadísticas. El motor lo hace por trozos cortos: entre uno y otro se atienden las
    /// páginas que se están leyendo, y ahí se mira la cancelación.
    /// </summary>
    public async Task<CompressResult> CompressAsync(CompressRequest request, CancellationToken ct, Action<CompressProgress>? progress = null)
    {
        ct.ThrowIfCancellationRequested();
        var (type, payload) = await RequestAsync(MessageType.CompressDocument, MessageCodec.Encode(request), Limits.BuildTimeout, CancellationToken.None).ConfigureAwait(false);
        while (type == MessageType.CompressProgress)
        {
            progress?.Invoke(MessageCodec.DecodeCompressProgress(payload));
            if (ct.IsCancellationRequested)
            {
                var (ended, _) = await RequestAsync(MessageType.CancelCompression, ReadOnlyMemory<byte>.Empty, Limits.RequestTimeout, CancellationToken.None).ConfigureAwait(false);
                Expect(ended, MessageType.Ok);
                ct.ThrowIfCancellationRequested();
            }
            (type, payload) = await RequestAsync(MessageType.ContinueCompression, ReadOnlyMemory<byte>.Empty, Limits.BuildTimeout, CancellationToken.None,
                Limits.MaxDocumentBytes + MessageCodec.CompressHeaderSize).ConfigureAwait(false);
        }
        Expect(type, MessageType.CompressedDocument);
        return MessageCodec.DecodeCompressResult(payload);
    }

    /// <summary>Cuánto se ahorraría comprimiendo así. Es una estimación: el motor solo prueba con unas pocas imágenes.</summary>
    public async Task<CompressEstimate> EstimateCompressionAsync(CompressRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.EstimateCompression, MessageCodec.Encode(request), Limits.BuildTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.CompressEstimate);
        return MessageCodec.DecodeCompressEstimate(payload);
    }

    public async Task<PageBitmap> RenderSourcePageAsync(SourceRenderRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.RenderSourcePage, MessageCodec.Encode(request), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.PageBitmap);
        return MessageCodec.DecodePageBitmap(payload, request.Page);
    }

    public async Task<PageLayout> GetPageLayoutAsync(int pageIndex, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.GetPageLayout,
            MessageCodec.Encode(new ExtractTextRequest(pageIndex)), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.PageLayout);
        return MessageCodec.DecodePageLayout(payload);
    }

    public async Task<string> ExtractTextAsync(int pageIndex, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.ExtractText,
            MessageCodec.Encode(new ExtractTextRequest(pageIndex)), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.PageText);
        return MessageCodec.DecodePageText(payload).Text;
    }

    public async Task<DocumentOutline> GetOutlineAsync(int pageCount, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.GetOutline, ReadOnlyMemory<byte>.Empty, Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.Outline);
        return MessageCodec.DecodeOutline(payload, pageCount);
    }

    public async Task<DocumentProperties> GetPropertiesAsync(CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.GetProperties, ReadOnlyMemory<byte>.Empty, Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.Properties);
        return MessageCodec.DecodeProperties(payload);
    }

    public async Task<SearchHits> SearchPageAsync(SearchPageRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.SearchPage, MessageCodec.Encode(request), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.SearchHits);
        return MessageCodec.DecodeSearchHits(payload);
    }

    public async Task<TextSelection> SelectTextAsync(SelectTextRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.SelectText, MessageCodec.Encode(request), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.TextSelection);
        return MessageCodec.DecodeTextSelection(payload);
    }

    public async Task<PageLinks> GetLinksAsync(int pageIndex, int pageCount, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.GetLinks, MessageCodec.EncodeIndex(pageIndex), Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.PageLinks);
        return MessageCodec.DecodePageLinks(payload, pageCount);
    }

    public async Task<AttachmentList> ListAttachmentsAsync(CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.ListAttachments, ReadOnlyMemory<byte>.Empty, Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.Attachments);
        return MessageCodec.DecodeAttachments(payload);
    }

    /// <summary>Contenido de un adjunto como bytes opacos: el broker solo lo guarda donde el usuario elija.</summary>
    public async Task<byte[]> GetAttachmentAsync(int index, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.GetAttachment, MessageCodec.EncodeIndex(index), Limits.OpenTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.AttachmentData);
        if (payload.Length > Limits.MaxAttachmentBytes) throw new EngineFaultedException(L.T("El motor devolvió un adjunto demasiado grande."));
        return payload;
    }

    public async Task<string[]> RunSelfTestAsync(CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.SelfTest, ReadOnlyMemory<byte>.Empty, Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.SelfTestResult);
        return MessageCodec.DecodeSelfTest(payload).Checks;
    }

    /// <summary>Carga otro PDF en el motor de este documento, para combinarlo. Vive hasta el siguiente <see cref="BuildDocumentAsync"/>, salvo que pida conservarlo.</summary>
    public async Task<SourceInfo> LoadSourceAsync(byte[] data, string? password, CancellationToken ct)
    {
        var (type, payload) = await SendSensitiveAsync(MessageType.LoadSource,
            MessageCodec.Encode(new OpenDocumentRequest(data, password)), Limits.OpenTimeout, ct, Limits.MaxResponsePayloadBytes).ConfigureAwait(false);
        Expect(type, MessageType.SourceInfo);
        return MessageCodec.DecodeSourceInfo(payload);
    }

    /// <summary>Suelta los documentos cargados para combinar: ya no se van a usar.</summary>
    public async Task ReleaseSourcesAsync(CancellationToken ct)
    {
        var (type, _) = await RequestAsync(MessageType.ReleaseSources, ReadOnlyMemory<byte>.Empty, Limits.RequestTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.Ok);
    }

    /// <summary>Lo que un documento nuevo con esas páginas no conservaría, para avisar antes de crearlo.</summary>
    public async Task<DocumentLosses> InspectLossesAsync(PagePick[] pages, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.InspectLosses, MessageCodec.Encode(new BuildDocumentRequest(pages)), Limits.OpenTimeout, ct).ConfigureAwait(false);
        Expect(type, MessageType.Losses);
        return MessageCodec.DecodeLosses(payload);
    }

    /// <summary>Genera un PDF nuevo en el motor aislado y devuelve sus bytes (el motor no escribe en disco).</summary>
    public async Task<byte[]> BuildDocumentAsync(BuildDocumentRequest request, CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.BuildDocument, MessageCodec.Encode(request),
            Limits.BuildTimeout, ct, Limits.MaxDocumentBytes).ConfigureAwait(false);
        Expect(type, MessageType.BuiltDocument);
        return payload;
    }

    // Cambios aplicados, y cuántos eran al generar el último archivo. Solo se tocan con el turno del motor tomado.
    private volatile int _changes, _changesWhenSaved;

    /// <summary>Cuántos cambios aplicó este motor, y el último: para saber si lo deshecho todavía se puede rehacer.</summary>
    public int ChangeCount => _changes;
    public ChangeStep? LastChange { get; private set; }

    /// <summary>Hubo cambios después de generar el último archivo guardado: no están en él.</summary>
    public bool ChangedSinceSave => _changes != _changesWhenSaved;

    /// <summary>El motor aplicó un cambio al documento (en el mismo orden en que los aplica).</summary>
    public event Action<ChangeStep>? Changed;

    /// <summary>Un pedido que cambia el documento abierto: si el motor lo acepta, se anota para poder repetirlo en otro.</summary>
    /// <param name="shared">Los datos grandes que el pedido conserva (imagen, fuente): se cuentan una vez aunque los usen varios.</param>
    private Task<(MessageType Type, byte[] Payload)> ChangeAsync(MessageType type, Func<ReadOnlyMemory<byte>> encode, TimeSpan timeout, CancellationToken ct, byte[]? shared = null)
    {
        var payload = encode();
        return RequestAsync(type, payload, timeout, ct, change: new ChangeStep(type, encode, payload.Length - (shared?.LongLength ?? 0) + 200, shared));
    }

    /// <summary>
    /// Se quitaron de verdad los comentarios eliminados: su numeración cambió y ya no se puede deshacer. Llega desde el hilo de
    /// la respuesta.
    /// </summary>
    public event Action? AnnotationsPurged;

    // Hubo comentarios eliminados o reemplazados: antes de generar un archivo hay que quitarlos de verdad.
    private volatile bool _mayHaveDeleted;

    /// <summary>Pedidos que generan un archivo o lo analizan: el motor quitaría los comentarios eliminados por su cuenta.</summary>
    private static bool ProducesFile(MessageType type) => type is MessageType.SaveDocument or MessageType.BuildDocument or MessageType.CompressDocument
        or MessageType.Protect or MessageType.RemoveProtection or MessageType.Sanitize or MessageType.InspectHidden or MessageType.Redact or MessageType.AddFormFields;

    /// <summary>
    /// Quita de verdad los comentarios eliminados y lo anota entre los cambios: así, si el motor cae, al repetirlos la
    /// numeración vuelve a cambiar en el mismo momento.
    /// </summary>
    private async Task PurgeAsync(CancellationToken ct)
    {
        var (type, payload) = await RequestAsync(MessageType.PurgeAnnotations, ReadOnlyMemory<byte>.Empty, Limits.OpenTimeout, ct,
            change: new ChangeStep(MessageType.PurgeAnnotations, () => ReadOnlyMemory<byte>.Empty, 100)).ConfigureAwait(false);
        Expect(type, MessageType.AnnotationsPurged);
        _mayHaveDeleted = false;
        if (MessageCodec.DecodeIndex(payload, int.MaxValue) > 0) AnnotationsPurged?.Invoke();
    }

    /// <summary>Repite un cambio que otro motor ya había aplicado al mismo documento.</summary>
    /// <returns>La página que cambió de tamaño, si el cambio fue un giro.</returns>
    public async Task<(int Page, PageSize Size)?> ReplayAsync(ChangeStep step, CancellationToken ct)
    {
        var payload = step.Encode();
        var (type, reply) = await RequestAsync(step.Type, payload, Limits.BuildTimeout, ct).ConfigureAwait(false);
        return type == MessageType.PageRotated ? (MessageCodec.DecodeRotatePage(payload.ToArray()).PageIndex, MessageCodec.DecodePageSize(reply)) : null;
    }

    private async Task<(MessageType Type, byte[] Payload)> RequestAsync(MessageType type, ReadOnlyMemory<byte> payload, TimeSpan timeout, CancellationToken ct,
        int maxResponseBytes = Limits.MaxResponsePayloadBytes, ChangeStep? change = null, (MessageType Type, Stream Target)? bulk = null)
    {
        if (_mayHaveDeleted && ProducesFile(type)) await PurgeAsync(ct).ConfigureAwait(false);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_faulted) throw new EngineFaultedException(L.T("El motor de este documento se detuvo. Reabra el documento."));

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            try
            {
                await FrameIO.WriteAsync(_process.ToWorker, type, payload, cts.Token).ConfigureAwait(false);
                Exception? targetError = null;
                (MessageType Type, byte[] Payload)? received;
                if (bulk is { } to)
                {
                    var written = await FrameIO.ReadIntoAsync(_process.FromWorker, maxResponseBytes, to.Type, to.Target, () => cts.CancelAfter(timeout), cts.Token).ConfigureAwait(false);
                    received = written is { } w ? (w.Type, w.Payload) : null;
                    targetError = written?.TargetError;
                }
                else
                {
                    received = await FrameIO.ReadAsync(_process.FromWorker, maxResponseBytes, cts.Token).ConfigureAwait(false);
                }
                if (received is not { } frame)
                {
                    Fault();
                    throw new EngineFaultedException(L.T("El motor de render se cerró inesperadamente."));
                }
                if (targetError is not null) throw new TargetException(targetError);
                if (frame.Type == MessageType.Error)
                {
                    var err = MessageCodec.DecodeError(frame.Payload);
                    throw new EngineErrorException(err.Code, err.Message);
                }
                if (type is MessageType.DeleteAnnotation or MessageType.AddMarkup) _mayHaveDeleted = true;
                if (change is not null)
                {
                    LastChange = change;
                    _changes++;
                    Changed?.Invoke(change);
                }
                if (type == MessageType.SaveDocument) _changesWhenSaved = _changes;
                return frame;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                Fault();
                throw new EngineFaultedException(L.T("El motor de render superó el tiempo máximo y fue detenido."));
            }
            catch (OperationCanceledException)
            {
                // Cancelación del usuario a mitad de una trama: el canal queda desincronizado.
                Fault();
                throw;
            }
            catch (Exception ex) when (ex is IOException or ProtocolException)
            {
                Fault();
                throw new EngineFaultedException(L.T("Comunicación inválida con el motor de render; se detuvo por seguridad."), ex);
            }
        }
        catch (TargetException ex)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ex.InnerException!);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Falló el archivo de destino, no el motor: no hay que detenerlo.</summary>
    private sealed class TargetException(Exception inner) : Exception(null, inner);

    private void Expect(MessageType actual, MessageType expected)
    {
        if (actual != expected)
        {
            Fault();
            throw new EngineFaultedException(L.F($"Respuesta inesperada del motor: {actual}."));
        }
    }

    /// <summary>Se dispara una vez cuando el motor deja de ser utilizable (fallo, tiempo excedido o respuesta inválida).</summary>
    public event Action? Faulted;

    private void Fault()
    {
        bool first = !_faulted;
        _faulted = true;
        _process.Dispose();
        if (first) Faulted?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        if (!_faulted)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _gate.WaitAsync(cts.Token).ConfigureAwait(false);
                try
                {
                    await FrameIO.WriteAsync(_process.ToWorker, MessageType.Shutdown, ReadOnlyMemory<byte>.Empty, cts.Token).ConfigureAwait(false);
                }
                finally
                {
                    _gate.Release();
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // El Job Object termina el proceso igualmente.
            }
        }
        _process.Dispose();
        _gate.Dispose();
    }
}
