using System.Security.Cryptography;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Worker;

/// <summary>
/// Lo que hace el motor desde que arranca hasta que se cierra: atender de a un pedido. No sabe en qué sistema corre ni cómo quedó aislado,
/// y por eso sirve igual en Windows y en Android.
/// </summary>
internal static class EngineLoop
{
    /// <param name="hello">Lo primero que se envía: versión del protocolo y protecciones aplicadas.</param>
    /// <param name="selfTest">Comprueba el aislamiento del sistema en que corre.</param>
    /// <returns>Código de salida del proceso.</returns>
    public static async Task<int> RunAsync(Stream input, Stream output, WorkerHello hello, Func<SelfTestResult> selfTest)
    {
        using var engine = new PdfEngine();
        var ct = CancellationToken.None;

        await FrameIO.WriteAsync(output, MessageType.Hello, MessageCodec.Encode(hello), ct);

        while (true)
        {
            (MessageType Type, byte[] Payload)? frame;
            try
            {
                frame = await FrameIO.ReadAsync(input, Limits.MaxFramePayloadBytes, ct);
            }
            catch (ProtocolException)
            {
                return 3; // El broker nunca envía tramas inválidas: algo va mal, terminar.
            }
            if (frame is null) return 0; // Broker cerró la tubería.

            var (type, payload) = frame.Value;
            try
            {
                switch (type)
                {
                    case MessageType.OpenFileHandle:
                    {
                        var request = MessageCodec.DecodeOpenFileHandle(payload);
                        CryptographicOperations.ZeroMemory(payload); // la trama puede llevar la contraseña
                        var info = engine.OpenFile(request);
                        await FrameIO.WriteAsync(output, MessageType.DocumentInfo, MessageCodec.Encode(info), ct);
                        break;
                    }
                    case MessageType.OpenDocument:
                    {
                        var request = MessageCodec.DecodeOpenDocument(payload);
                        CryptographicOperations.ZeroMemory(payload); // la trama puede llevar la contraseña
                        var info = engine.Open(request);
                        await FrameIO.WriteAsync(output, MessageType.DocumentInfo, MessageCodec.Encode(info), ct);
                        break;
                    }
                    case MessageType.RenderPage:
                    {
                        var bitmap = engine.RenderToPayload(MessageCodec.DecodeRenderPage(payload));
                        await FrameIO.WriteAsync(output, MessageType.PageBitmap, bitmap, ct);
                        PdfEngine.Recycle(bitmap);
                        break;
                    }
                    case MessageType.ExtractText:
                    {
                        var text = engine.ExtractText(MessageCodec.DecodeExtractText(payload));
                        await FrameIO.WriteAsync(output, MessageType.PageText, MessageCodec.Encode(text), ct);
                        break;
                    }
                    case MessageType.GetPageLayout:
                    {
                        var layout = engine.GetPageLayout(MessageCodec.DecodeExtractText(payload));
                        await FrameIO.WriteAsync(output, MessageType.PageLayout, MessageCodec.Encode(layout), ct);
                        break;
                    }
                    case MessageType.GetPageContent:
                        await FrameIO.WriteAsync(output, MessageType.PageContent, MessageCodec.Encode(engine.GetPageContent(MessageCodec.DecodeExtractText(payload))), ct);
                        break;
                    case MessageType.RenderPart:
                        await FrameIO.WriteAsync(output, MessageType.PageBitmap, engine.RenderPart(MessageCodec.DecodeRenderPart(payload)), ct);
                        break;
                    case MessageType.GetOutline:
                        MessageCodec.RequireEmpty(payload);
                        await FrameIO.WriteAsync(output, MessageType.Outline, MessageCodec.Encode(engine.GetOutline()), ct);
                        break;
                    case MessageType.GetProperties:
                        MessageCodec.RequireEmpty(payload);
                        await FrameIO.WriteAsync(output, MessageType.Properties, MessageCodec.Encode(engine.GetProperties()), ct);
                        break;
                    case MessageType.SearchPage:
                    {
                        var hits = engine.Search(MessageCodec.DecodeSearchPage(payload));
                        await FrameIO.WriteAsync(output, MessageType.SearchHits, MessageCodec.Encode(hits), ct);
                        break;
                    }
                    case MessageType.SelectText:
                    {
                        var sel = engine.SelectText(MessageCodec.DecodeSelectText(payload));
                        await FrameIO.WriteAsync(output, MessageType.TextSelection, MessageCodec.Encode(sel), ct);
                        break;
                    }
                    case MessageType.GetLinks:
                    {
                        var links = engine.GetLinks(MessageCodec.DecodeIndex(payload, Limits.MaxPages));
                        await FrameIO.WriteAsync(output, MessageType.PageLinks, MessageCodec.Encode(links), ct);
                        break;
                    }
                    case MessageType.ListAttachments:
                        MessageCodec.RequireEmpty(payload);
                        await FrameIO.WriteAsync(output, MessageType.Attachments, MessageCodec.Encode(engine.ListAttachments()), ct);
                        break;
                    case MessageType.GetAttachment:
                    {
                        var data = engine.GetAttachment(MessageCodec.DecodeIndex(payload, Limits.MaxAttachments));
                        await FrameIO.WriteAsync(output, MessageType.AttachmentData, data, ct);
                        break;
                    }
                    case MessageType.LoadSource:
                    {
                        var sourceRequest = MessageCodec.DecodeOpenDocument(payload);
                        CryptographicOperations.ZeroMemory(payload);
                        var source = engine.LoadSource(sourceRequest);
                        await FrameIO.WriteAsync(output, MessageType.SourceInfo, MessageCodec.Encode(source), ct);
                        break;
                    }
                    case MessageType.RenderSourcePage:
                    {
                        var bitmap = engine.RenderSourcePage(MessageCodec.DecodeSourceRender(payload));
                        await FrameIO.WriteAsync(output, MessageType.PageBitmap, bitmap, ct);
                        break;
                    }
                    case MessageType.CompressDocument:
                        await FrameIO.WriteAsync(output, MessageType.CompressProgress, MessageCodec.Encode(engine.StartCompression(MessageCodec.DecodeCompress(payload))), ct);
                        break;
                    case MessageType.CancelCompression:
                        MessageCodec.RequireEmpty(payload);
                        engine.CancelCompression();
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.ContinueCompression:
                    {
                        MessageCodec.RequireEmpty(payload);
                        var (progress, result) = engine.ContinueCompression();
                        if (result is null)
                        {
                            await FrameIO.WriteAsync(output, MessageType.CompressProgress, MessageCodec.Encode(progress), ct);
                            break;
                        }
                        engine.ExpectCopy();
                        await SendPdfAsync(output, engine, MessageType.CompressedDocument, MessageCodec.Encode(result), result.Pdf, ct);
                        break;
                    }
                    case MessageType.EstimateCompression:
                        await FrameIO.WriteAsync(output, MessageType.CompressEstimate, MessageCodec.Encode(engine.EstimateCompression(MessageCodec.DecodeCompress(payload))), ct);
                        break;
                    case MessageType.AddMarkup:
                        engine.AddMarkup(MessageCodec.DecodeAddMarkup(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.AddNote:
                        engine.AddNote(MessageCodec.DecodeAddNote(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.AddInk:
                        engine.AddInk(MessageCodec.DecodeAddInk(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.AddShape:
                        engine.AddShape(MessageCodec.DecodeAddShape(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.AddSignature:
                        engine.AddSignature(MessageCodec.DecodeAddSignature(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.Translate:
                        await FrameIO.WriteAsync(output, MessageType.Translated, MessageCodec.Encode(TranslatorEngine.Translate(MessageCodec.DecodeTranslate(payload))), ct);
                        break;
                    case MessageType.OcrPage:
                        await FrameIO.WriteAsync(output, MessageType.OcrPageResult, MessageCodec.Encode(engine.OcrPage(MessageCodec.DecodeOcrPage(payload))), ct);
                        break;
                    case MessageType.ImagesToPdf:
                    {
                        var images = MessageCodec.DecodeImagesToPdf(payload);
                        await FrameIO.WriteAsync(output, MessageType.ImagesPdf, PdfEngine.CreatePdfFromImages(images), ct);
                        break;
                    }
                    case MessageType.Redact:
                    {
                        var redacted = engine.Redact(MessageCodec.DecodeRedact(payload));
                        engine.ExpectCopy();
                        await SendPdfAsync(output, engine, MessageType.RedactedDocument, MessageCodec.Encode(redacted), redacted.Pdf, ct);
                        break;
                    }
                    case MessageType.AddFreeText:
                        engine.AddFreeText(MessageCodec.DecodeAddFreeText(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.EditFreeText:
                        engine.EditFreeText(MessageCodec.DecodeEditFreeText(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.AddStamp:
                        engine.AddStamp(MessageCodec.DecodeAddStamp(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.ListAnnotations:
                        MessageCodec.RequireEmpty(payload);
                        await FrameIO.WriteAsync(output, MessageType.AnnotationList, MessageCodec.Encode(engine.ListAnnotations()), ct);
                        break;
                    case MessageType.Protect:
                    {
                        var protect = MessageCodec.DecodeProtect(payload);
                        CryptographicOperations.ZeroMemory(payload);
                        byte[] locked = engine.Protect(protect);
                        engine.ExpectCopy(encrypted: true, needsPassword: protect.OpenPassword.Length > 0);
                        await SendPdfAsync(output, engine, MessageType.ProtectedDocument, locked, locked, ct);
                        break;
                    }
                    case MessageType.RemoveProtection:
                    {
                        MessageCodec.RequireEmpty(payload);
                        byte[] open = engine.RemoveProtection();
                        engine.ExpectCopy();
                        await SendPdfAsync(output, engine, MessageType.UnprotectedDocument, open, open, ct);
                        break;
                    }
                    case MessageType.UnlockOwner:
                        string ownerPassword = MessageCodec.DecodePassword(payload);
                        CryptographicOperations.ZeroMemory(payload);
                        engine.UnlockOwner(ownerPassword);
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.InspectHidden:
                        MessageCodec.RequireEmpty(payload);
                        await FrameIO.WriteAsync(output, MessageType.HiddenReport, MessageCodec.Encode(engine.InspectHidden()), ct);
                        break;
                    case MessageType.Sanitize:
                    {
                        var clean = engine.Sanitize(MessageCodec.DecodeSanitize(payload));
                        engine.ExpectCopy();
                        await SendPdfAsync(output, engine, MessageType.SanitizedDocument, MessageCodec.Encode(clean), clean.Pdf, ct);
                        break;
                    }
                    case MessageType.ListPageAnnotations:
                        await FrameIO.WriteAsync(output, MessageType.AnnotationList,
                            MessageCodec.Encode(engine.ListPageAnnotations(MessageCodec.DecodeIndex(payload, Limits.MaxPages))), ct);
                        break;
                    case MessageType.MoveAnnotation:
                        engine.MoveAnnotation(MessageCodec.DecodeMoveAnnotation(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.DeleteAnnotation:
                        engine.DeleteAnnotation(MessageCodec.DecodeDeleteAnnotation(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.EditAnnotation:
                        engine.EditAnnotation(MessageCodec.DecodeEditAnnotation(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.AddReply:
                        engine.AddReply(MessageCodec.DecodeAddReply(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.RecolorAnnotation:
                        engine.RecolorAnnotation(MessageCodec.DecodeRecolorAnnotation(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.SetStates:
                        engine.SetStates(MessageCodec.DecodeSetStates(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.PurgeAnnotations:
                        MessageCodec.RequireEmpty(payload);
                        await FrameIO.WriteAsync(output, MessageType.AnnotationsPurged, MessageCodec.EncodeIndex(engine.PurgeAnnotations()), ct);
                        break;
                    case MessageType.ListFormFields:
                        MessageCodec.RequireEmpty(payload);
                        await FrameIO.WriteAsync(output, MessageType.FormFields, MessageCodec.Encode(engine.ListFormFields()), ct);
                        break;
                    case MessageType.SetFormField:
                        engine.SetFormField(MessageCodec.DecodeSetFormField(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.RotatePage:
                        await FrameIO.WriteAsync(output, MessageType.PageRotated, MessageCodec.Encode(engine.RotatePage(MessageCodec.DecodeRotatePage(payload))), ct);
                        break;
                    case MessageType.DetectFormFields:
                        await FrameIO.WriteAsync(output, MessageType.FormFieldsDetected,
                            MessageCodec.EncodeFormFields(engine.DetectFormFields(MessageCodec.DecodeIndex(payload, Limits.MaxPages))), ct);
                        break;
                    case MessageType.AddFormFields:
                        await FrameIO.WriteAsync(output, MessageType.FormFieldsAdded, engine.AddFormFields(MessageCodec.DecodeAddFormFields(payload)), ct);
                        break;
                    case MessageType.GetTextBlocks:
                        await FrameIO.WriteAsync(output, MessageType.TextBlocks,
                            MessageCodec.EncodeTextBlocks(engine.GetTextBlocks(MessageCodec.DecodeIndex(payload, Limits.MaxPages))), ct);
                        break;
                    case MessageType.CheckLetters:
                        await FrameIO.WriteAsync(output, MessageType.LettersChecked, MessageCodec.Encode(engine.CheckLetters(MessageCodec.DecodeCheckLetters(payload))), ct);
                        break;
                    case MessageType.ReplaceTextBlock:
                        await FrameIO.WriteAsync(output, MessageType.TextReplaced,
                            MessageCodec.Encode(engine.ReplaceTextBlock(MessageCodec.DecodeReplaceText(payload))), ct);
                        break;
                    case MessageType.GetImages:
                        await FrameIO.WriteAsync(output, MessageType.Images,
                            MessageCodec.EncodeImages(engine.GetImages(MessageCodec.DecodeIndex(payload, Limits.MaxPages))), ct);
                        break;
                    case MessageType.MoveImage:
                        await FrameIO.WriteAsync(output, MessageType.Placed,
                            MessageCodec.Encode(engine.MoveImage(MessageCodec.DecodeMoveImage(payload))), ct);
                        break;
                    case MessageType.DeleteImage:
                    {
                        var (pageIndex, image) = MessageCodec.DecodeImageRef(payload);
                        await FrameIO.WriteAsync(output, MessageType.ImageMoved, MessageCodec.EncodeIndex(engine.DeleteImage(pageIndex, image) ? engine.UndoDepth : 0), ct);
                        break;
                    }
                    case MessageType.MoveTextBlock:
                        await FrameIO.WriteAsync(output, MessageType.Placed, MessageCodec.Encode(engine.MoveTextBlock(MessageCodec.DecodeMoveText(payload))), ct);
                        break;
                    case MessageType.AddText:
                        await FrameIO.WriteAsync(output, MessageType.Placed, MessageCodec.Encode(engine.AddText(MessageCodec.DecodeAddText(payload))), ct);
                        break;
                    case MessageType.AddImage:
                        await FrameIO.WriteAsync(output, MessageType.Placed, MessageCodec.Encode(engine.AddImage(MessageCodec.DecodeAddImage(payload))), ct);
                        break;
                    case MessageType.AdjustImage:
                        await FrameIO.WriteAsync(output, MessageType.Placed, MessageCodec.Encode(engine.AdjustImage(MessageCodec.DecodeAdjustImage(payload))), ct);
                        break;
                    case MessageType.GetImageContent:
                    {
                        var (pageIndex, image) = MessageCodec.DecodeImageRef(payload);
                        await FrameIO.WriteAsync(output, MessageType.ImageContent, MessageCodec.Encode(engine.GetImageContent(pageIndex, image)), ct);
                        break;
                    }
                    case MessageType.PasteImage:
                        await FrameIO.WriteAsync(output, MessageType.Placed, MessageCodec.Encode(engine.PasteImage(MessageCodec.DecodePasteImage(payload))), ct);
                        break;
                    case MessageType.ReplaceImage:
                        await FrameIO.WriteAsync(output, MessageType.ImageMoved,
                            MessageCodec.EncodeIndex(engine.ReplaceImage(MessageCodec.DecodeReplaceImage(payload)) ? engine.UndoDepth : 0), ct);
                        break;
                    case MessageType.UndoTextEdit:
                        MessageCodec.RequireEmpty(payload);
                        await FrameIO.WriteAsync(output, MessageType.DocumentInfo, MessageCodec.Encode(engine.UndoTextEdit()), ct);
                        break;
                    case MessageType.UndoAnnotation:
                        MessageCodec.RequireEmpty(payload);
                        await FrameIO.WriteAsync(output, MessageType.AnnotationUndone, MessageCodec.EncodeIndex(engine.UndoAnnotation()), ct);
                        break;
                    case MessageType.SaveDocument:
                    {
                        var saveRequest = MessageCodec.DecodeSaveDocument(payload);
                        // Directo desde memoria nativa: con PDF de cientos de MB, una copia más superaba la memoria del motor.
                        using var saved = engine.SaveNativeWithChanges(saveRequest);
                        await SendPdfAsync(output, engine, MessageType.SavedDocument, saved.Memory, saved.Memory, ct);
                        break;
                    }
                    case MessageType.BuildDocument:
                    {
                        using var pdf = engine.BuildDocumentNative(MessageCodec.DecodeBuildDocument(payload));
                        await SendPdfAsync(output, engine, MessageType.BuiltDocument, pdf.Memory, pdf.Memory, ct);
                        break;
                    }
                    case MessageType.ReleaseSources:
                        MessageCodec.RequireEmpty(payload);
                        engine.ReleaseSources();
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.InspectLosses:
                        await FrameIO.WriteAsync(output, MessageType.Losses, MessageCodec.Encode(engine.InspectLosses(MessageCodec.DecodeBuildDocument(payload))), ct);
                        break;
                    case MessageType.VerifyFile:
                        engine.VerifyFile(MessageCodec.DecodeOpenFileHandle(payload));
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.CloseDocument:
                        MessageCodec.RequireEmpty(payload);
                        engine.CloseDocument();
                        await FrameIO.WriteAsync(output, MessageType.Ok, ReadOnlyMemory<byte>.Empty, ct);
                        break;
                    case MessageType.SelfTest:
                        MessageCodec.RequireEmpty(payload);
                        await FrameIO.WriteAsync(output, MessageType.SelfTestResult,
                            MessageCodec.Encode(selfTest()), ct);
                        break;
                    case MessageType.Shutdown:
                        return 0;
                    default:
                        throw new ProtocolException($"Mensaje no admitido por el trabajador: {type}.");
                }
            }
            catch (EngineException ex)
            {
                await FrameIO.WriteAsync(output, MessageType.Error, MessageCodec.Encode(new WorkerError(ex.Code, ex.Message)), ct);
            }
            catch (ProtocolException ex)
            {
                await FrameIO.WriteAsync(output, MessageType.Error,
                    MessageCodec.Encode(new WorkerError(WorkerErrorCode.InvalidRequest, ex.Message)), ct);
            }
            catch (OutOfMemoryException)
            {
                await FrameIO.WriteAsync(output, MessageType.Error,
                    MessageCodec.Encode(new WorkerError(WorkerErrorCode.OutOfMemory, "Memoria insuficiente.")), ct);
            }

            // Las tramas grandes (abrir un PDF de cientos de MB, guardarlo) dejan copias temporales que el motor, casi sin
            // actividad, no liberaría nunca: el archivo quedaba tres veces en memoria. Se sueltan aquí y, si quedó mucha
            // memoria temporal, se devuelve a Windows. El documento abierto vive en memoria nativa de PDFium (una copia).
            payload = null!;
            frame = null;
            MemoryReleaser.ReleaseIfLarge();
        }
    }

    /// <summary>Entrega un PDF y calcula mientras tanto su huella, para reconocerlo después en el disco. No se atiende otro pedido hasta terminar.</summary>
    private static async Task SendPdfAsync(Stream output, PdfEngine engine, MessageType type, ReadOnlyMemory<byte> frame, ReadOnlyMemory<byte> pdf, CancellationToken ct)
    {
        var hash = Task.Run(() => SHA256.HashData(pdf.Span), CancellationToken.None);
        try
        {
            await FrameIO.WriteAsync(output, type, frame, ct);
        }
        finally
        {
            engine.Seal(await hash); // también si falla el envío: hasta aquí se está leyendo esa memoria
        }
    }
}
