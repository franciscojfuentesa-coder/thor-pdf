using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App.Engine;

internal static class BitmapFactory
{
    /// <summary>
    /// Crea una imagen WPF directamente desde la carga recibida del motor (sin copiar antes los píxeles a otro arreglo).
    /// WPF hace una única copia a su propio búfer.
    /// </summary>
    public static BitmapSource Create(PageBitmap bitmap, double dpiX, double dpiY)
    {
        var handle = GCHandle.Alloc(bitmap.Pixels, GCHandleType.Pinned);
        BitmapSource source;
        try
        {
            IntPtr start = handle.AddrOfPinnedObject() + bitmap.Offset;
            source = BitmapSource.Create(bitmap.Width, bitmap.Height, dpiX, dpiY, PixelFormats.Bgr32, null,
                start, bitmap.ByteCount, bitmap.Width * 4);
            source.Freeze();
        }
        finally
        {
            handle.Free();
        }
        // WPF ya copió los píxeles: el búfer recibido vuelve a usarse para la próxima página.
        PayloadPool.Return(bitmap.Pixels);
        switch (Pressure)
        {
            case PressureMode.PerImage: TrackNativeSize(source, bitmap.ByteCount); break;
            case PressureMode.Budgeted: Budget(bitmap.ByteCount); break;
        }
        return source;
    }

    /// <summary>Variantes que se comparan en las pruebas de rendimiento (temporal).</summary>
    internal enum PressureMode { PerImage, None, Budgeted }

    internal static PressureMode Pressure { get; set; } = PressureMode.PerImage;

    internal static long BudgetBytes { get; set; } = 256L << 20;

    private static long s_sinceCollect;
    private static int s_gen2Seen;

    /// <summary>
    /// Cuenta los bytes de imagen creados desde la última recolección completa; al pasar del presupuesto pide una (en
    /// segundo plano), para que las imágenes ya descartadas no se acumulen.
    /// </summary>
    private static void Budget(long bytes)
    {
        int gen2 = GC.CollectionCount(2);
        if (gen2 != Volatile.Read(ref s_gen2Seen))
        {
            Volatile.Write(ref s_gen2Seen, gen2);
            Interlocked.Exchange(ref s_sinceCollect, 0);
        }
        if (Interlocked.Add(ref s_sinceCollect, bytes) < BudgetBytes) return;
        Interlocked.Exchange(ref s_sinceCollect, 0);
        GC.Collect(2, GCCollectionMode.Forced, blocking: false);
        Volatile.Write(ref s_gen2Seen, GC.CollectionCount(2));
    }

    private static readonly ConditionalWeakTable<BitmapSource, NativePressure> s_pressure = new();

    /// <summary>
    /// La copia de WPF vive fuera del montón de .NET: se le informa su tamaño al recolector (y se descuenta cuando la
    /// imagen se libera) para que sepa cuánta memoria hay realmente detrás de cada imagen y la recoja a tiempo.
    /// Sin esto, con un equipo de mucha RAM, las páginas ya descartadas podían acumular gigabytes antes de liberarse.
    /// </summary>
    private static void TrackNativeSize(BitmapSource source, long bytes)
    {
        if (bytes <= 0) return;
        s_pressure.AddOrUpdate(source, new NativePressure(bytes));
    }

    private sealed class NativePressure
    {
        private readonly long _bytes;

        public NativePressure(long bytes)
        {
            _bytes = bytes;
            GC.AddMemoryPressure(bytes);
        }

        ~NativePressure() => GC.RemoveMemoryPressure(_bytes);
    }
}
