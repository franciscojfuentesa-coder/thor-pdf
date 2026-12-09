namespace ThorPdf.Core.Imaging;

/// <summary>Reducción de tamaño por promedio de área (sin aliasing), para 1 o 3 canales.</summary>
public static class Resample
{
    public static byte[] Downscale(ReadOnlySpan<byte> src, int width, int height, int channels, int newWidth, int newHeight)
    {
        if (newWidth < 1 || newHeight < 1 || newWidth > width || newHeight > height) throw new ArgumentOutOfRangeException(nameof(newWidth));
        if (src.Length < (long)width * height * channels) throw new ArgumentException("Faltan píxeles.", nameof(src));
        if (newWidth == width && newHeight == height) return src[..(width * height * channels)].ToArray();

        var dst = new byte[newWidth * newHeight * channels];
        var sum = new double[newWidth * channels];
        var xStart = new int[newWidth + 1];
        for (int x = 0; x <= newWidth; x++) xStart[x] = (int)((long)x * width / newWidth);

        for (int dy = 0; dy < newHeight; dy++)
        {
            int y0 = (int)((long)dy * height / newHeight);
            int y1 = Math.Max(y0 + 1, (int)((long)(dy + 1) * height / newHeight));
            Array.Clear(sum);
            for (int y = y0; y < y1; y++)
            {
                int row = y * width * channels;
                for (int dx = 0; dx < newWidth; dx++)
                {
                    int x0 = xStart[dx], x1 = Math.Max(x0 + 1, xStart[dx + 1]);
                    for (int x = x0; x < x1; x++)
                    {
                        int p = row + x * channels;
                        for (int c = 0; c < channels; c++) sum[dx * channels + c] += src[p + c];
                    }
                }
            }
            for (int dx = 0; dx < newWidth; dx++)
            {
                int x0 = xStart[dx], x1 = Math.Max(x0 + 1, xStart[dx + 1]);
                double area = (double)(x1 - x0) * (y1 - y0);
                for (int c = 0; c < channels; c++)
                {
                    dst[(dy * newWidth + dx) * channels + c] = (byte)Math.Clamp(Math.Round(sum[dx * channels + c] / area), 0, 255);
                }
            }
        }
        return dst;
    }
}
