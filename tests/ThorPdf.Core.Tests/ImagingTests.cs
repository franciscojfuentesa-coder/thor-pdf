using ThorPdf.Core.Imaging;
using Xunit;

namespace ThorPdf.Core.Tests;

public class ImagingTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Jpeg_HasValidMarkersAndSize(int channels)
    {
        int w = 37, h = 21;
        var pixels = new byte[w * h * channels];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i * 7);
        byte[] jpeg = JpegEncoder.Encode(pixels, w, h, channels, 75);

        Assert.Equal(new byte[] { 0xFF, 0xD8 }, jpeg[..2]);
        Assert.Equal(new byte[] { 0xFF, 0xD9 }, jpeg[^2..]);
        int sof = IndexOf(jpeg, 0xFF, 0xC0);
        Assert.True(sof > 0);
        Assert.Equal(h, (jpeg[sof + 5] << 8) | jpeg[sof + 6]);
        Assert.Equal(w, (jpeg[sof + 7] << 8) | jpeg[sof + 8]);
        Assert.Equal(channels, jpeg[sof + 9]);
    }

    [Fact]
    public void Jpeg_LowerQualityIsSmaller()
    {
        int w = 64, h = 64;
        var pixels = new byte[w * h * 3];
        var rng = new Random(1);
        rng.NextBytes(pixels);
        Assert.True(JpegEncoder.Encode(pixels, w, h, 3, 30).Length < JpegEncoder.Encode(pixels, w, h, 3, 90).Length);
    }

    [Fact]
    public void Jpeg_RejectsBadInput()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => JpegEncoder.Encode(new byte[4], 2, 2, 2, 75));
        Assert.Throws<ArgumentException>(() => JpegEncoder.Encode(new byte[3], 2, 2, 3, 75));
    }

    [Fact]
    public void Downscale_AveragesAreas()
    {
        byte[] src = [0, 100, 200, 50, 0, 100, 200, 50];
        Assert.Equal(new byte[] { 50, 125 }, Resample.Downscale(src, 4, 2, 1, 2, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Resample.Downscale(src, 4, 2, 1, 5, 1));
    }

    private static int IndexOf(byte[] data, byte a, byte b)
    {
        for (int i = 0; i + 1 < data.Length; i++)
        {
            if (data[i] == a && data[i + 1] == b) return i;
        }
        return -1;
    }
}

public class JpegInfoTests
{
    private static byte[] Jpeg(int width, int height, int orientation, bool jfif300)
    {
        var bytes = new List<byte> { 0xFF, 0xD8 };
        if (jfif300)
        {
            bytes.AddRange([0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 1, 0x01, 0x2C, 0x01, 0x2C, 0, 0]);
        }
        if (orientation != 1)
        {
            // APP1 Exif, TIFF «II» con un directorio de una entrada: 0x0112 = orientación.
            byte[] tiff = [(byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0, 1, 0, 0x12, 0x01, 3, 0, 1, 0, 0, 0, (byte)orientation, 0, 0, 0, 0, 0, 0, 0];
            int len = 2 + 6 + tiff.Length;
            bytes.AddRange([0xFF, 0xE1, (byte)(len >> 8), (byte)len, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0]);
            bytes.AddRange(tiff);
        }
        bytes.AddRange([0xFF, 0xC0, 0x00, 0x11, 8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 3,
            1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1]);
        bytes.AddRange([0xFF, 0xD9]);
        return [.. bytes];
    }

    [Fact]
    public void ReadsSizeResolutionAndOrientation()
    {
        Assert.True(JpegInfo.TryParse(Jpeg(4000, 3000, 6, true), out var info));
        Assert.Equal(4000, info.Width);
        Assert.Equal(3000, info.Height);
        Assert.Equal(3, info.Components);
        Assert.Equal(300, info.DpiX);
        Assert.Equal(6, info.Orientation);

        Assert.True(JpegInfo.TryParse(Jpeg(640, 480, 1, false), out var plain));
        Assert.Equal(1, plain.Orientation);
        Assert.Equal(0, plain.DpiX);
        Assert.False(JpegInfo.TryParse([0x89, 0x50, 0x4E, 0x47, 0, 0], out _));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(5)]
    [InlineData(7)]
    public void MatrixMapsUnitSquareOntoTarget(int orientation)
    {
        var (a, b, c, d, e, f) = ImagePlacement.Matrix(orientation, 10, 20, 100, 50);
        var corners = new[] { (0.0, 0.0), (1.0, 0.0), (0.0, 1.0), (1.0, 1.0) }
            .Select(p => (X: a * p.Item1 + c * p.Item2 + e, Y: b * p.Item1 + d * p.Item2 + f)).ToList();
        Assert.Equal(10, corners.Min(p => p.X), 6);
        Assert.Equal(110, corners.Max(p => p.X), 6);
        Assert.Equal(20, corners.Min(p => p.Y), 6);
        Assert.Equal(70, corners.Max(p => p.Y), 6);
    }
}
