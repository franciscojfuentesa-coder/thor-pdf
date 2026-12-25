using System.Buffers.Binary;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.Core.Tests;

public class FrameTests
{
    [Fact]
    public async Task RoundTrip_PreservesTypeAndPayload()
    {
        using var ms = new MemoryStream();
        await FrameIO.WriteAsync(ms, MessageType.RenderPage, new byte[] { 1, 2, 3 }, CancellationToken.None);
        ms.Position = 0;
        var frame = await FrameIO.ReadAsync(ms, 1024, CancellationToken.None);
        Assert.NotNull(frame);
        Assert.Equal(MessageType.RenderPage, frame.Value.Type);
        Assert.Equal(new byte[] { 1, 2, 3 }, frame.Value.Payload);
    }

    [Fact]
    public async Task CleanEndOfStream_ReturnsNull()
    {
        using var ms = new MemoryStream();
        Assert.Null(await FrameIO.ReadAsync(ms, 1024, CancellationToken.None));
    }

    [Fact]
    public async Task OversizedLength_IsRejectedBeforeAllocating()
    {
        var header = new byte[5];
        BinaryPrimitives.WriteUInt32LittleEndian(header, uint.MaxValue);
        header[4] = (byte)MessageType.PageBitmap;
        using var ms = new MemoryStream(header);
        await Assert.ThrowsAsync<ProtocolException>(() => FrameIO.ReadAsync(ms, 1024, CancellationToken.None));
    }

    [Fact]
    public async Task UnknownType_IsRejected()
    {
        using var ms = new MemoryStream(new byte[] { 0, 0, 0, 0, 0xEE });
        await Assert.ThrowsAsync<ProtocolException>(() => FrameIO.ReadAsync(ms, 1024, CancellationToken.None));
    }

    [Fact]
    public async Task TruncatedHeader_IsRejected()
    {
        using var ms = new MemoryStream(new byte[] { 3, 0 });
        await Assert.ThrowsAsync<ProtocolException>(() => FrameIO.ReadAsync(ms, 1024, CancellationToken.None));
    }

    [Fact]
    public async Task TruncatedPayload_Throws()
    {
        using var ms = new MemoryStream(new byte[] { 10, 0, 0, 0, (byte)MessageType.Ok, 1, 2 });
        await Assert.ThrowsAsync<EndOfStreamException>(() => FrameIO.ReadAsync(ms, 1024, CancellationToken.None));
    }

    private static async Task<(MemoryStream Channel, byte[] Document)> SavedAsync()
    {
        byte[] document = new byte[3_000_000];
        new Random(3).NextBytes(document);
        var channel = new MemoryStream();
        await FrameIO.WriteAsync(channel, MessageType.SavedDocument, document, CancellationToken.None);
        await FrameIO.WriteAsync(channel, MessageType.Ok, new byte[] { 7 }, CancellationToken.None);
        channel.Position = 0;
        return (channel, document);
    }

    [Fact]
    public async Task ALargeFrame_GoesStraightToTheFile()
    {
        var (channel, document) = await SavedAsync();
        using var target = new MemoryStream();
        int parts = 0;
        var frame = await FrameIO.ReadIntoAsync(channel, 4_000_000, MessageType.SavedDocument, target, () => parts++, CancellationToken.None);
        Assert.Equal(MessageType.SavedDocument, frame!.Value.Type);
        Assert.Empty(frame.Value.Payload);
        Assert.Null(frame.Value.TargetError);
        Assert.True(parts > 1);
        Assert.Equal(document, target.ToArray());
        // Otra respuesta (un error, por ejemplo) no va al archivo.
        var next = await FrameIO.ReadIntoAsync(channel, 4_000_000, MessageType.SavedDocument, target, null, CancellationToken.None);
        Assert.Equal((MessageType.Ok, 7), (next!.Value.Type, next.Value.Payload.Single()));
        Assert.Equal(document.Length, target.Length);
        Assert.Null(await FrameIO.ReadIntoAsync(channel, 4_000_000, MessageType.SavedDocument, target, null, CancellationToken.None));
    }

    /// <summary>Una unidad que se llena después de cierta cantidad, o que ni siquiera deja reservar el espacio.</summary>
    private sealed class FullDisk(int room, bool reserves) : MemoryStream
    {
        public override void SetLength(long value)
        {
            if (!reserves) throw new IOException("lleno");
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position + buffer.Length > room ? throw new IOException("lleno") : base.WriteAsync(buffer, cancellationToken);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1 << 20, true)]
    public async Task WhenTheFileCannotBeWritten_TheChannelStaysInOrder(int room, bool reserves)
    {
        var (channel, _) = await SavedAsync();
        using var target = new FullDisk(room, reserves);
        var frame = await FrameIO.ReadIntoAsync(channel, 4_000_000, MessageType.SavedDocument, target, null, CancellationToken.None);
        Assert.Equal("lleno", Assert.IsType<IOException>(frame!.Value.TargetError).Message);
        var next = await FrameIO.ReadAsync(channel, 1024, CancellationToken.None);
        Assert.Equal((MessageType.Ok, 7), (next!.Value.Type, next.Value.Payload.Single()));
    }

    [Fact]
    public async Task ALargeFrame_KeepsTheLimits()
    {
        var (channel, _) = await SavedAsync();
        using var target = new MemoryStream();
        await Assert.ThrowsAsync<ProtocolException>(() => FrameIO.ReadIntoAsync(channel, 1024, MessageType.SavedDocument, target, null, CancellationToken.None));
        Assert.Equal(0, target.Length);
        channel.SetLength(2_000_000); // el motor se cortó a medias
        channel.Position = 0;
        await Assert.ThrowsAsync<EndOfStreamException>(() => FrameIO.ReadIntoAsync(channel, 4_000_000, MessageType.SavedDocument, target, null, CancellationToken.None));
    }
}

public class CodecTests
{
    [Fact]
    public void OpenDocument_RoundTrip_WithPassword()
    {
        var m = new OpenDocumentRequest([0x25, 0x50, 0x44, 0x46], "contraseña");
        var back = MessageCodec.DecodeOpenDocument(MessageCodec.Encode(m));
        Assert.Equal(m.Data, back.Data);
        Assert.Equal("contraseña", back.Password);
    }

    [Fact]
    public void AddReply_RoundTrip()
    {
        var reply = new AddReplyRequest(3, 7, 1, 0xFEDC1234, "Sí 😀", "Completed", new AnnotationMark("Ana", "D:20261223230000Z", "id"));
        Assert.Equal(reply, MessageCodec.DecodeAddReply(MessageCodec.Encode(reply)));
        Assert.Equal(reply with { Mark = null }, MessageCodec.DecodeAddReply(MessageCodec.Encode(reply with { Mark = null })));
        byte[] cut = MessageCodec.Encode(reply);
        Assert.ThrowsAny<Exception>(() => MessageCodec.DecodeAddReply(cut.AsSpan(0, cut.Length - 1).ToArray()));
    }

    [Fact]
    public void OpenDocument_RoundTrip_WithoutPassword()
    {
        var back = MessageCodec.DecodeOpenDocument(MessageCodec.Encode(new OpenDocumentRequest([1], null)));
        Assert.Null(back.Password);
    }

    [Fact]
    public void DocumentInfo_RoundTrip()
    {
        var m = new DocumentInfo(2, [new PageSize(595, 842), new PageSize(842, 595)]);
        var back = MessageCodec.DecodeDocumentInfo(MessageCodec.Encode(m));
        Assert.Equal(m.Pages, back.Pages);
        Assert.True(back.CanAssemble);
        Assert.False(MessageCodec.DecodeDocumentInfo(MessageCodec.Encode(m with { CanAssemble = false })).CanAssemble);
    }

    [Fact]
    public void DocumentInfo_InvalidPermissionFlag_IsRejected()
    {
        var payload = MessageCodec.Encode(new DocumentInfo(1, [new PageSize(10, 10)]));
        payload[^1] = 0xFF;
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeDocumentInfo(payload));
    }

    [Theory]
    [InlineData(float.NaN, 100f)]
    [InlineData(100f, float.PositiveInfinity)]
    [InlineData(-1f, 100f)]
    [InlineData(0f, 100f)]
    [InlineData(100f, 20000f)]
    public void DocumentInfo_InvalidPageSize_IsRejected(float w, float h)
    {
        var payload = MessageCodec.Encode(new DocumentInfo(1, [new PageSize(w, h)]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeDocumentInfo(payload));
    }

    [Fact]
    public void DocumentInfo_PageCountMismatch_IsRejected()
    {
        // Declara 3 páginas pero solo incluye 1.
        var payload = MessageCodec.Encode(new DocumentInfo(3, [new PageSize(1, 1)]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeDocumentInfo(payload));
    }

    [Fact]
    public void TrailingBytes_AreRejected()
    {
        var payload = MessageCodec.Encode(new ExtractTextRequest(0)).Concat(new byte[] { 0 }).ToArray();
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeExtractText(payload));
    }

    [Fact]
    public void Bitmap_MustMatchRequestedSize()
    {
        var request = new RenderPageRequest(0, 2, 2, 0);
        var wrong = MessageCodec.Encode(new PageBitmap(3, 2, new byte[3 * 2 * 4]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodePageBitmap(wrong, request));

        var right = MessageCodec.Encode(new PageBitmap(2, 2, new byte[16]));
        var decoded = MessageCodec.DecodePageBitmap(right, request);
        Assert.Equal(16, decoded.ByteCount);
        Assert.Equal(MessageCodec.PageBitmapHeaderSize, decoded.Offset);
        Assert.Same(right, decoded.Pixels); // sin copia
    }

    [Fact]
    public void Bitmap_RotatedQuarterTurn_SwapsDimensions()
    {
        var request = new RenderPageRequest(0, 4, 2, 1);
        var payload = MessageCodec.Encode(new PageBitmap(2, 4, new byte[2 * 4 * 4]));
        Assert.Equal(2, MessageCodec.DecodePageBitmap(payload, request).Width);
    }

    [Fact]
    public void Bitmap_ShortPixelData_IsRejected()
    {
        var request = new RenderPageRequest(0, 2, 2, 0);
        // Cabecera correcta (2 x 2) pero solo 15 bytes de píxeles en lugar de 16.
        var payload = MessageCodec.Encode(new PageBitmap(2, 2, new byte[16]))[..^1];
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodePageBitmap(payload, request));
    }

    [Theory]
    [InlineData(-1, 10, 10, 0)]
    [InlineData(0, 0, 10, 0)]
    [InlineData(0, 10, 20000, 0)]
    [InlineData(0, 10000, 10000, 0)]
    [InlineData(0, 10, 10, 4)]
    public void RenderRequest_OutOfRange_IsRejected(int page, int w, int h, int rot)
    {
        var payload = MessageCodec.Encode(new RenderPageRequest(page, w, h, rot));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeRenderPage(payload));
    }

    [Fact]
    public void String_WithInvalidUtf8_IsRejected()
    {
        // Longitud 2 seguida de una secuencia UTF-8 inválida.
        var payload = new byte[] { 2, 0, 0, 0, 0xC3, 0x28 };
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodePageText(payload));
    }

    [Fact]
    public void String_WithHugeDeclaredLength_IsRejected()
    {
        var payload = new byte[] { 0xFF, 0xFF, 0xFF, 0x7F };
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodePageText(payload));
    }

    [Fact]
    public void Hello_WrongProtocolVersion_IsRejected()
    {
        var payload = MessageCodec.Encode(new WorkerHello(99, [], []));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeHello(payload));
    }

    [Fact]
    public void Error_UnknownCode_MapsToUnknown()
    {
        var payload = MessageCodec.Encode(new WorkerError((WorkerErrorCode)1234, "x"));
        Assert.Equal(WorkerErrorCode.Unknown, MessageCodec.DecodeError(payload).Code);
    }

    [Fact]
    public void OpenDocument_DeclaredLengthBeyondPayload_IsRejected()
    {
        var payload = new byte[] { 0x00, 0x00, 0x10, 0x00, 1, 2, 3 };
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeOpenDocument(payload));
    }

    [Fact]
    public void Limits_AreConsistent()
    {
        Assert.True(Limits.MaxFramePayloadBytes > Limits.MaxDocumentBytes);
        Assert.True(Limits.MaxResponsePayloadBytes > Limits.MaxBitmapPixels * 4);
        Assert.True(MessageCodec.IsValidBitmapSize(8000, 8000));
        Assert.False(MessageCodec.IsValidBitmapSize(8001, 8000));
    }
}

public class NavigationMessagesTests
{
    [Fact]
    public void Outline_RoundTrip()
    {
        var m = new DocumentOutline([new OutlineItem(0, "Capítulo 1", 0), new OutlineItem(1, "Sección", -1)]);
        var back = MessageCodec.DecodeOutline(MessageCodec.Encode(m), pageCount: 3);
        Assert.Equal(m.Items, back.Items);
    }

    [Fact]
    public void Outline_PageBeyondDocument_IsRejected()
    {
        var payload = MessageCodec.Encode(new DocumentOutline([new OutlineItem(0, "x", 5)]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeOutline(payload, pageCount: 3));
    }

    [Fact]
    public void Outline_TooDeep_IsRejected()
    {
        var payload = MessageCodec.Encode(new DocumentOutline([new OutlineItem(Limits.MaxOutlineDepth, "x", 0)]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeOutline(payload, pageCount: 3));
    }

    [Fact]
    public void Properties_RoundTrip()
    {
        var m = new DocumentProperties([new PropertyEntry("Título", "Informe"), new PropertyEntry("Páginas", "3")]);
        Assert.Equal(m.Entries, MessageCodec.DecodeProperties(MessageCodec.Encode(m)).Entries);
    }

    [Fact]
    public void SearchRequest_RoundTrip()
    {
        var m = new SearchPageRequest(2, "cuota", true, false, true, 50);
        Assert.Equal(m, MessageCodec.DecodeSearchPage(MessageCodec.Encode(m)));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSearchPage(MessageCodec.Encode(m with { Excerpts = Limits.MaxSearchExcerptsPerPage + 1 })));
    }

    [Fact]
    public void SearchExcerpts_RoundTrip_AndWrongOnesAreRejected()
    {
        HitRect[] rects = [new HitRect(0, 0.1f, 0.2f, 0.3f, 0.05f)];
        var m = new SearchHits(1, rects, [new SearchExcerpt("La página once", 3, 6)]);
        Assert.Equal(m.Excerpts, MessageCodec.DecodeSearchHits(MessageCodec.Encode(m)).Excerpts);
        foreach (var bad in new[] { new SearchExcerpt("corto", 3, 6), new SearchExcerpt("corto", -1, 2), new SearchExcerpt("corto", int.MaxValue, 2), new SearchExcerpt(new string('x', 600), 0, 1) })
        {
            Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSearchHits(MessageCodec.Encode(m with { Excerpts = [bad] })));
        }
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSearchHits(MessageCodec.Encode(m with { Excerpts = [m.Excerpts[0], m.Excerpts[0]] }))); // más que coincidencias
    }

    [Fact]
    public void SearchRequest_EmptyQuery_IsRejected()
    {
        var payload = MessageCodec.Encode(new SearchPageRequest(0, "", false, false));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSearchPage(payload));
    }

    [Fact]
    public void SearchHits_RoundTrip()
    {
        var m = new SearchHits(2, [new HitRect(0, 0.1f, 0.2f, 0.3f, 0.05f), new HitRect(1, 0.5f, 0.5f, 0.2f, 0.05f)]);
        var back = MessageCodec.DecodeSearchHits(MessageCodec.Encode(m));
        Assert.Equal(m.Rects, back.Rects);
        Assert.Equal(2, back.MatchCount);
    }

    [Theory]
    [InlineData(0.9f, 0.1f, 0.2f, 0.05f)]   // se sale por la derecha
    [InlineData(-0.1f, 0.1f, 0.2f, 0.05f)]  // negativo
    [InlineData(0.1f, float.NaN, 0.2f, 0.05f)]
    public void SearchHits_OutsidePage_IsRejected(float x, float y, float w, float h)
    {
        var payload = MessageCodec.Encode(new SearchHits(1, [new HitRect(0, x, y, w, h)]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSearchHits(payload));
    }

    [Fact]
    public void SearchHits_RectForUnknownMatch_IsRejected()
    {
        var payload = MessageCodec.Encode(new SearchHits(1, [new HitRect(3, 0.1f, 0.1f, 0.1f, 0.1f)]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSearchHits(payload));
    }
}

public class BitmapPayloadTests
{
    [Fact]
    public void AllocatedPayload_HasHeaderAndRoomForPixels()
    {
        var payload = MessageCodec.AllocatePageBitmap(3, 2);
        Assert.Equal(MessageCodec.PageBitmapHeaderSize + 3 * 2 * 4, payload.Length);
        var decoded = MessageCodec.DecodePageBitmap(payload, new RenderPageRequest(0, 3, 2, 0));
        Assert.Equal(3, decoded.Width);
        Assert.Equal(2, decoded.Height);
    }

    [Fact]
    public void Encode_RespectsOffset()
    {
        var source = new byte[4 + 4];
        source[4] = 0xAB;
        var payload = MessageCodec.Encode(new PageBitmap(1, 1, source, Offset: 4));
        Assert.Equal(0xAB, payload[MessageCodec.PageBitmapHeaderSize]);
    }

    [Fact]
    public void TruncatedHeader_IsRejected()
    {
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodePageBitmap(new byte[5], new RenderPageRequest(0, 1, 1, 0)));
    }
}

public class InteractionMessagesTests
{
    [Fact]
    public void SelectText_RoundTrip()
    {
        var m = new SelectTextRequest(1, 0.1f, 0.2f, 0.8f, 0.3f);
        Assert.Equal(m, MessageCodec.DecodeSelectText(MessageCodec.Encode(m)));
    }

    [Fact]
    public void SelectText_PointOutsidePage_IsRejected()
    {
        var payload = MessageCodec.Encode(new SelectTextRequest(0, 1.5f, 0.2f, 0.8f, 0.3f));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSelectText(payload));
    }

    [Fact]
    public void TextSelection_RoundTrip()
    {
        var m = new TextSelection("Hola", [new HitRect(0, 0.1f, 0.1f, 0.2f, 0.02f)]);
        var back = MessageCodec.DecodeTextSelection(MessageCodec.Encode(m));
        Assert.Equal("Hola", back.Text);
        Assert.Equal(m.Rects, back.Rects);
    }

    [Fact]
    public void Links_RoundTrip()
    {
        var r = new HitRect(0, 0.1f, 0.1f, 0.2f, 0.05f);
        var m = new PageLinks([new PageLink(LinkKind.Internal, r, 2, ""), new PageLink(LinkKind.Uri, r, -1, "https://example.org/")]);
        var back = MessageCodec.DecodePageLinks(MessageCodec.Encode(m), pageCount: 5);
        Assert.Equal(m.Links, back.Links);
    }

    [Fact]
    public void Links_InternalToMissingPage_IsRejected()
    {
        var r = new HitRect(0, 0.1f, 0.1f, 0.2f, 0.05f);
        var payload = MessageCodec.Encode(new PageLinks([new PageLink(LinkKind.Internal, r, 9, "")]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodePageLinks(payload, pageCount: 5));
    }

    [Fact]
    public void Attachments_RoundTrip()
    {
        var m = new AttachmentList([new AttachmentInfo(0, "factura.xml", 1234)]);
        Assert.Equal(m.Items, MessageCodec.DecodeAttachments(MessageCodec.Encode(m)).Items);
    }

    [Fact]
    public void Attachments_NegativeHugeSize_IsRejected()
    {
        var payload = MessageCodec.Encode(new AttachmentList([new AttachmentInfo(0, "x", -5)]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAttachments(payload));
    }

    [Fact]
    public void Index_OutOfRange_IsRejected()
    {
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeIndex(MessageCodec.EncodeIndex(7), max: 5));
        Assert.Equal(3, MessageCodec.DecodeIndex(MessageCodec.EncodeIndex(3), max: 5));
    }

    [Fact]
    public void RotatePage_RoundTrips_AndRejectsInvalidTurns()
    {
        var m = MessageCodec.DecodeRotatePage(MessageCodec.Encode(new RotatePageRequest(4, -1)));
        Assert.Equal(new RotatePageRequest(4, -1), m);
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeRotatePage(MessageCodec.Encode(new RotatePageRequest(0, 3))));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeRotatePage(MessageCodec.Encode(new RotatePageRequest(-1, 1))));
        var size = MessageCodec.DecodePageSize(MessageCodec.Encode(new PageSize(842, 595)));
        Assert.Equal(new PageSize(842, 595), size);
    }

    [Fact]
    public void OpenFileHandle_RoundTrips_AndRejectsBadValues()
    {
        var m = MessageCodec.DecodeOpenFileHandle(MessageCodec.Encode(new OpenFileHandleRequest(1234, 5678, "clave")));
        Assert.Equal((1234L, 5678L, "clave"), (m.Handle, m.Length, m.Password));
        Assert.Null(MessageCodec.DecodeOpenFileHandle(MessageCodec.Encode(new OpenFileHandleRequest(8, 9, null))).Password);
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeOpenFileHandle(MessageCodec.Encode(new OpenFileHandleRequest(0, 9, null))));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeOpenFileHandle(MessageCodec.Encode(new OpenFileHandleRequest(8, (long)Limits.MaxDocumentBytes + 1, null))));
    }

    [Fact]
    public void PlaceMessages_RoundTrip_AndRejectBadValues()
    {
        var move = new MoveTextRequest(1, 3, "párrafo", 0.1f, 0.4f, false);
        var m = MessageCodec.DecodeMoveText(MessageCodec.Encode(move));
        Assert.Equal((1, 3, "párrafo", 0.1f, 0.4f, false), (m.PageIndex, m.BlockId, m.OriginalText, m.X, m.Y, m.PushBelow));

        var add = new AddTextRequest(0, 0.12f, 0.3f, 0.7f, "Hola\nmundo", 11, 0x123456, 2, "Arial", [9]);
        var a = MessageCodec.DecodeAddText(MessageCodec.Encode(add));
        Assert.Equal((0.12f, 0.3f, 0.7f, "Hola\nmundo", 11f, 0x123456u, 2, "Arial", true), (a.X, a.Y, a.W, a.Text, a.FontSize, a.Rgb, a.StyleBlockId, a.FallbackName, a.PushBelow));
        Assert.Equal(new byte[] { 9 }, a.FallbackFont);
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddText(MessageCodec.Encode(add with { FontSize = 900 })));

        var image = MessageCodec.DecodeAddImage(MessageCodec.Encode(new AddImageRequest(4, 0.1f, 0.5f, 0.6f, [1, 2], false)));
        Assert.Equal((4, 0.1f, 0.5f, 0.6f, false), (image.PageIndex, image.X, image.Y, image.MaxW, image.PushBelow));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddImage(MessageCodec.Encode(new AddImageRequest(0, 0.1f, 0.5f, 0.6f, []))));

        var result = new PlaceResult(true, 4, false, true, "Arial", 3);
        Assert.Equal(result, MessageCodec.DecodePlaceResult(MessageCodec.Encode(result)));
    }

    [Fact]
    public void TextEdit_RoundTrips_AndFontFallbackKeepsFamilyAndStyle()
    {
        var request = new ReplaceTextRequest(2, 5, "antes", "después", "Arial", [1, 2, 3]);
        var decoded = MessageCodec.DecodeReplaceText(MessageCodec.Encode(request));
        Assert.Equal((2, 5, "antes", "después", "Arial"), (decoded.PageIndex, decoded.BlockId, decoded.OriginalText, decoded.NewText, decoded.FallbackName));
        Assert.Equal(new byte[] { 1, 2, 3 }, decoded.FallbackFont);
        var blocks = new[] { new TextBlockInfo(0, 0.1f, 0.2f, 0.5f, 0.05f, "Hola", "Arial", 11, 0x112233, false, true, 2, false) };
        Assert.Equal(blocks, MessageCodec.DecodeTextBlocks(MessageCodec.EncodeTextBlocks(blocks)));

        Assert.Equal(("Times New Roman negrita", "timesbd.ttf"), ThorPdf.Core.Pdf.FontFallback.For("TimesNewRomanPS-BoldMT", true, false));
        Assert.Equal(("Arial cursiva", "ariali.ttf"), ThorPdf.Core.Pdf.FontFallback.For("Calibri-Italic", false, true));
        Assert.Equal(("Courier New", "cour.ttf"), ThorPdf.Core.Pdf.FontFallback.For("Consolas", false, false));
        Assert.Equal([("Palatino Linotype negrita", "palab.ttf"), ("Times New Roman negrita", "timesbd.ttf")],
            ThorPdf.Core.Pdf.FontFallback.Candidates("PalatinoLinotype-Bold", true, false));
    }

    [Fact]
    public void FormFields_RoundTrip_AndRejectInvalidInput()
    {
        var fields = new[]
        {
            new FormFieldProposal(FormFieldKind.Text, 0.2f, 0.3f, 0.5f, 0.03f, "Nombre", Required: true),
            new FormFieldProposal(FormFieldKind.Radio, 0.4f, 0.6f, 0.02f, 0.015f, "Horario preferido · Mañana", "Horario preferido", "Mañana", Page: 3),
        };
        var detected = MessageCodec.DecodeFormFields(MessageCodec.EncodeFormFields(fields));
        Assert.Equal(fields, detected);

        var request = MessageCodec.DecodeAddFormFields(MessageCodec.Encode(new AddFormFieldsRequest(fields)));
        Assert.Equal(fields, request.Fields);

        // Fuera de la página, sin campos o con un tipo desconocido: se rechaza.
        var outside = new[] { new FormFieldProposal(FormFieldKind.Text, 0.9f, 0.1f, 0.5f, 0.1f, "X") };
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddFormFields(MessageCodec.Encode(new AddFormFieldsRequest(outside))));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddFormFields(MessageCodec.Encode(new AddFormFieldsRequest([]))));
        var badPage = new[] { new FormFieldProposal(FormFieldKind.Text, 0.1f, 0.1f, 0.1f, 0.1f, "X", Page: -1) };
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddFormFields(MessageCodec.Encode(new AddFormFieldsRequest(badPage))));
        var unknown = new[] { new FormFieldProposal((FormFieldKind)7, 0.1f, 0.1f, 0.1f, 0.1f, "X") };
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeFormFields(MessageCodec.EncodeFormFields(unknown)));
    }

    [Fact]
    public void ColorAndSeveralStates_RoundTrip_AndRejectInvalidInput()
    {
        var color = new RecolorAnnotationRequest(3, 7, 1, 0xDEADBEEF, 0x2E9BF0, "D:20261225090000-03'00'");
        Assert.Equal(color, MessageCodec.DecodeRecolorAnnotation(MessageCodec.Encode(color)));
        foreach (var bad in new[] { color with { Rgb = 0x1000000 }, color with { PageIndex = -1 }, color with { Index = 100_000 }, color with { Subtype = 64 }, color with { When = "D:\0" } })
        {
            Assert.Throws<ProtocolException>(() => MessageCodec.DecodeRecolorAnnotation(MessageCodec.Encode(bad)));
        }

        var states = new SetStatesRequest([new(0, 1, 1, 5), new(0, 2, 9, 6), new(4, 1, 1, 7)], "Completado por Ana", "Completed", new AnnotationMark("Ana", "D:2026", "id"));
        var decoded = MessageCodec.DecodeSetStates(MessageCodec.Encode(states));
        Assert.Equal(states.Items, decoded.Items);
        Assert.Equal((states.Text, states.State, states.Mark), (decoded.Text, decoded.State, decoded.Mark));
        foreach (var bad in new[] { states with { Items = [] }, states with { State = "" }, states with { State = "Otro" }, states with { Items = [states.Items[0], states.Items[0]] },
            states with { Items = [new(-1, 0, 1, 0)] }, states with { Items = [.. Enumerable.Range(0, Limits.MaxBatchComments + 1).Select(i => new CommentRef(0, i, 1, 0))] } })
        {
            Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSetStates(MessageCodec.Encode(bad)));
        }
        byte[] cut = MessageCodec.Encode(states);
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSetStates(cut[..^1]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSetStates([.. cut, 0]));
        var page = new RenderPageRequest(0, 10, 10, 0, ReadingMode.Original, CommentView.Hidden);
        Assert.Equal(page, MessageCodec.DecodeRenderPage(MessageCodec.Encode(page)));
    }

    [Fact]
    public void Compression_RoundTrips_AndRejectsInvalidInput()
    {
        foreach (var request in new[] { new CompressRequest(50, 20), new CompressRequest(600, 95, Again: true), new CompressRequest(72, 40, true, 1_048_576) }) Assert.Equal(request, MessageCodec.DecodeCompress(MessageCodec.Encode(request)));
        foreach (var bad in new[] { new CompressRequest(49, 60), new CompressRequest(601, 60), new CompressRequest(100, 19), new CompressRequest(100, 96), new CompressRequest(int.MinValue, 60), new CompressRequest(100, 60, MaxBytes: -1) })
        {
            Assert.Throws<ProtocolException>(() => MessageCodec.DecodeCompress(MessageCodec.Encode(bad)));
        }
        var result = MessageCodec.DecodeCompressResult(MessageCodec.Encode(new CompressResult(3, 1, [1, 2, 3], 7)));
        Assert.Equal((3, 1, 7), (result.ImagesRecompressed, result.PagesReverted, result.Page));
        Assert.Equal([1, 2, 3], result.Pdf);
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeCompressResult(MessageCodec.Encode(new CompressResult(3, 1, [1], -2))));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeCompressResult(new byte[MessageCodec.CompressHeaderSize]));
        var progress = new CompressProgress(CompressPhase.Images, 3, 9);
        Assert.Equal(progress, MessageCodec.DecodeCompressProgress(MessageCodec.Encode(progress)));
        foreach (var bad in new[] { progress with { Done = 10 }, progress with { Done = -1 }, progress with { Total = -1 }, progress with { Phase = (CompressPhase)9 } })
        {
            Assert.Throws<ProtocolException>(() => MessageCodec.DecodeCompressProgress(MessageCodec.Encode(bad)));
        }
        var estimate = new CompressEstimate(123_456_789, 4);
        Assert.Equal(estimate, MessageCodec.DecodeCompressEstimate(MessageCodec.Encode(estimate)));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeCompressEstimate(MessageCodec.Encode(new CompressEstimate(-1, 0))));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeCompressEstimate([1, 2, 3]));
    }

    [Fact]
    public void ImageChanges_RoundTrip_AndRejectInvalidInput()
    {
        var image = new PageImageInfo(2, 0.1f, 0.2f, 0.3f, 0.4f);
        PageImageInfo[] listed = [image with { Angle = -90, Opacity = 0.5f }];
        Assert.Equal(listed, MessageCodec.DecodeImages(MessageCodec.EncodeImages(listed)));
        foreach (var bad in new[] { image with { Angle = 181 }, image with { Angle = float.NaN }, image with { Opacity = 1.5f }, image with { Opacity = float.NaN } })
        {
            Assert.Throws<ProtocolException>(() => MessageCodec.DecodeImages(MessageCodec.EncodeImages([bad])));
        }

        var change = new AdjustImageRequest(3, image, 45, 0.4f, 0.1f, 0.2f, 0.3f, 0.4f);
        Assert.Equal(change, MessageCodec.DecodeAdjustImage(MessageCodec.Encode(change)));
        foreach (var bad in new[] { change with { PageIndex = -1 }, change with { From = image with { Id = -1 } }, change with { From = image with { X = 2 } }, change with { Turn = float.NaN },
            change with { Turn = 361 }, change with { Opacity = -0.5f }, change with { Opacity = 2 }, change with { Left = 0.8f }, change with { Top = -0.1f }, change with { Bottom = float.NaN } })
        {
            Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAdjustImage(MessageCodec.Encode(bad)));
        }

        var content = new ImageContent(false, 2, 3, [1, 2, 3], 10, 0, 0, 20, 0.5f);
        var paste = MessageCodec.DecodePasteImage(MessageCodec.Encode(new PasteImageRequest(1, 0.5f, 0.6f, content)));
        Assert.Equal((1, 0.5f, 0.6f), (paste.PageIndex, paste.X, paste.Y));
        Assert.Equal(content.Data, paste.Image.Data);
        Assert.Equal(content with { Data = paste.Image.Data }, paste.Image);
        Assert.Equal(content.Data, MessageCodec.DecodeImageContent(MessageCodec.Encode(content)).Data);
        foreach (var bad in new[] { content with { Width = 0 }, content with { Height = Limits.MaxImageSide + 1 }, content with { Width = Limits.MaxImageSide, Height = Limits.MaxImageSide },
            content with { Data = [] }, content with { A = 0 }, content with { B = float.NaN }, content with { D = 1e9f }, content with { Opacity = -1 } })
        {
            Assert.Throws<ProtocolException>(() => MessageCodec.DecodePasteImage(MessageCodec.Encode(new PasteImageRequest(1, 0.5f, 0.6f, bad))));
            Assert.Throws<ProtocolException>(() => MessageCodec.DecodeImageContent(MessageCodec.Encode(bad)));
        }
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodePasteImage(MessageCodec.Encode(new PasteImageRequest(1, 1.5f, 0.6f, content))));
        byte[] whole = MessageCodec.Encode(content);
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeImageContent(whole[..^1]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeImageContent([.. whole, 0]));
    }

    [Fact]
    public void TextBoxes_RoundTrip_AndRejectInvalidInput()
    {
        var edit = new EditFreeTextRequest(2, 5, 77, "Señor Ω\nuno", 12.5f, 0x1F4FD8, "D:20261225100000Z");
        Assert.Equal(edit, MessageCodec.DecodeEditFreeText(MessageCodec.Encode(edit)));
        Assert.Equal([1, 2, 3], MessageCodec.DecodeEditFreeText(MessageCodec.Encode(edit with { FallbackFont = [1, 2, 3] })).FallbackFont!);
        Assert.Equal([1, 2, 3], MessageCodec.DecodeAddFreeText(MessageCodec.Encode(new AddFreeTextRequest(0, 0.1f, 0.2f, 0.4f, 12, 0, "Hola") { FallbackFont = [1, 2, 3] })).FallbackFont!);
        foreach (var bad in new[] { edit with { PageIndex = -1 }, edit with { Index = -1 }, edit with { Text = " " }, edit with { Text = "a\0" }, edit with { FontSize = float.NaN }, edit with { FontSize = 73 },
            edit with { Rgb = 0x1000000 }, edit with { Text = new string('a', Limits.MaxFreeTextChars + 1) } })
        {
            Assert.Throws<ProtocolException>(() => MessageCodec.DecodeEditFreeText(MessageCodec.Encode(bad)));
        }
        byte[] whole = MessageCodec.Encode(edit);
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeEditFreeText([.. whole, 0]));
        BitConverter.GetBytes(1_000).CopyTo(whole, whole.Length - 4); // dice traer una fuente que no viene
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeEditFreeText(whole));

        var box = new AnnotationInfo(0, 1, 3, 0, "Hola", new HitRect(0, 0.1f, 0.1f, 0.2f, 0.1f)) { FontSize = 14, ForeignDrawing = true };
        Assert.Equal(box, MessageCodec.DecodeAnnotationList(MessageCodec.Encode(new AnnotationListResult([box], false))).Items.Single());
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAnnotationList(MessageCodec.Encode(new AnnotationListResult([box with { FontSize = float.NaN }], false))));
    }

    [Fact]
    public void PageContent_RoundTrips_AndRejectsInvalidInput()
    {
        var page = new PageContent(600, 800, [new ContentStyle("Arial", true, false, 0x102030, true)],
            [new ContentWord("año", 10, 20, 30, 32, 30, 12, 0, ContentWordFlags.Joined, -90)], [new ContentShape(ContentShapeKind.Overlay, 1, 2, 3, 4, 0xFFFFFF, 150)],
            [new ContentLink(1, 2, 3, 4, "https://ejemplo.invalid/")], 3, true);
        var back = MessageCodec.DecodePageContent(MessageCodec.Encode(page));
        Assert.Equal((page.Width, page.Height, page.Covered, page.Truncated), (back.Width, back.Height, back.Covered, back.Truncated));
        Assert.Equal(page.Styles, back.Styles);
        Assert.Equal(page.Words, back.Words);
        Assert.Equal(page.Shapes, back.Shapes);
        Assert.Equal(page.Links, back.Links);

        var word = page.Words[0];
        foreach (var bad in new[]
        {
            page with { Width = float.NaN }, page with { Height = 0 }, page with { Covered = -1 }, page with { Styles = [] },
            page with { Words = [word with { Style = 1 }] }, page with { Words = [word with { X1 = 5 }] }, page with { Words = [word with { X1 = 900 }] },
            page with { Words = [word with { Size = 0 }] }, page with { Words = [word with { Text = "" }] }, page with { Words = [word with { Baseline = float.PositiveInfinity }] },
            page with { Shapes = [new ContentShape((ContentShapeKind)9, 1, 2, 3, 4)] }, page with { Shapes = [new ContentShape(ContentShapeKind.Fill, 1, 2, 3, 4, -1)] },
            page with { Links = [new ContentLink(-1, 2, 3, 4, "a")] },
        })
        {
            Assert.Throws<ProtocolException>(() => MessageCodec.DecodePageContent(MessageCodec.Encode(bad)));
        }
        byte[] whole = MessageCodec.Encode(page);
        for (int cut = 0; cut < whole.Length; cut++) Assert.Throws<ProtocolException>(() => MessageCodec.DecodePageContent(whole[..cut]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodePageContent([.. whole, 0]));
    }

    [Fact]
    public void RenderPart_RoundTrips_AndRejectsInvalidInput()
    {
        var part = new RenderPartRequest(2, 0.1f, 0.2f, 0.9f, 1, 300, 200, true);
        Assert.Equal(part, MessageCodec.DecodeRenderPart(MessageCodec.Encode(part)));
        foreach (var bad in new[]
        {
            part with { PageIndex = -1 }, part with { X0 = -0.1f }, part with { X1 = 0.1f }, part with { Y1 = float.NaN }, part with { Y1 = 1.1f },
            part with { PixelWidth = 0 }, part with { PixelHeight = -5 }, part with { PixelWidth = 100_000, PixelHeight = 100_000 },
        })
        {
            Assert.Throws<ProtocolException>(() => MessageCodec.DecodeRenderPart(MessageCodec.Encode(bad)));
        }
    }

    [Fact]
    public void MissingLetters_RoundTrip_AndRejectInvalidInput()
    {
        var ask = new CheckLettersRequest(1, 4, "ñandú €");
        Assert.Equal(ask, MessageCodec.DecodeCheckLetters(MessageCodec.Encode(ask)));
        var answer = new CheckLettersResult("ñ€", true);
        Assert.Equal(answer, MessageCodec.DecodeCheckLettersResult(MessageCodec.Encode(answer)));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeCheckLetters(MessageCodec.Encode(ask with { BlockId = -1 })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeCheckLetters(MessageCodec.Encode(ask with { PageIndex = Limits.MaxPages })));
        Assert.True(MessageCodec.DecodeReplaceText(MessageCodec.Encode(new ReplaceTextRequest(0, 0, "a", "b", "Arial", [1]) { OnlyMissing = true })).OnlyMissing);
        Assert.True(MessageCodec.DecodeAddText(MessageCodec.Encode(new AddTextRequest(0, 0.1f, 0.1f, 0.5f, "b", 12, 0) { OnlyMissing = true })).OnlyMissing);
    }
}
