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
