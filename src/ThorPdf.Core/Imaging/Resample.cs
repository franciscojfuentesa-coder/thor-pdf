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

    /// <summary>
    /// Lo mismo con una imagen que tiene transparencia: cada punto pesa según lo que se ve de él. Sin esto, el color escondido en lo transparente (casi siempre
    /// negro) se mezclaba en el borde y dejaba un contorno oscuro. Donde no se ve nada se repite el color vecino, que además ocupa menos.
    /// </summary>
    public static byte[] Downscale(ReadOnlySpan<byte> src, int width, int height, int channels, int newWidth, int newHeight, ReadOnlySpan<byte> opacity, int opacityWidth, int opacityHeight)
    {
        if (newWidth < 1 || newHeight < 1 || newWidth > width || newHeight > height) throw new ArgumentOutOfRangeException(nameof(newWidth));
        if (src.Length < (long)width * height * channels) throw new ArgumentException("Faltan píxeles.", nameof(src));
        if (opacityWidth < 1 || opacityHeight < 1 || opacity.Length < (long)opacityWidth * opacityHeight) throw new ArgumentException("Falta la transparencia.", nameof(opacity));
        var dst = new byte[newWidth * newHeight * channels];
        Span<long> sum = stackalloc long[channels];
        for (int dy = 0; dy < newHeight; dy++)
        {
            int y0 = (int)((long)dy * height / newHeight), y1 = Math.Max(y0 + 1, (int)((long)(dy + 1) * height / newHeight));
            int empty = 0; // puntos sin color desde el comienzo de la fila
            for (int dx = 0; dx < newWidth; dx++)
            {
                int x0 = (int)((long)dx * width / newWidth), x1 = Math.Max(x0 + 1, (int)((long)(dx + 1) * width / newWidth));
                sum.Clear();
                long weight = 0;
                for (int y = y0; y < y1; y++)
                {
                    int row = (int)((long)y * opacityHeight / height) * opacityWidth;
                    for (int x = x0; x < x1; x++)
                    {
                        int seen = opacity[row + (int)((long)x * opacityWidth / width)];
                        if (seen == 0) continue;
                        weight += seen;
                        for (int c = 0; c < channels; c++) sum[c] += (long)seen * src[(y * width + x) * channels + c];
                    }
                }
                var here = dst.AsSpan((dy * newWidth + dx) * channels, channels);
                if (weight == 0)
                {
                    if (empty == dx) empty++;
                    else dst.AsSpan((dy * newWidth + dx - 1) * channels, channels).CopyTo(here);
                    continue;
                }
                for (int c = 0; c < channels; c++) here[c] = (byte)((sum[c] + weight / 2) / weight);
                if (empty == 0 || empty != dx) continue;
                for (int e = 0; e < dx; e++) here.CopyTo(dst.AsSpan((dy * newWidth + e) * channels, channels));
                empty = 0;
            }
            if (empty == newWidth && dy > 0) dst.AsSpan((dy - 1) * newWidth * channels, newWidth * channels).CopyTo(dst.AsSpan(dy * newWidth * channels));
        }
        return dst;
    }
}
