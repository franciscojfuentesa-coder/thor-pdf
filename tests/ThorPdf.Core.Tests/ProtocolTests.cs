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
        Assert.Equal(16, MessageCodec.DecodePageBitmap(right, request).Pixels.Length);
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
        var payload = MessageCodec.Encode(new PageBitmap(2, 2, new byte[15]));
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
