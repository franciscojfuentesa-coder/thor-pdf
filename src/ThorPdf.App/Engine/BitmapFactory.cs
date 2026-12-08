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
        try
        {
            IntPtr start = handle.AddrOfPinnedObject() + bitmap.Offset;
            var source = BitmapSource.Create(bitmap.Width, bitmap.Height, dpiX, dpiY, PixelFormats.Bgr32, null,
                start, bitmap.ByteCount, bitmap.Width * 4);
            source.Freeze();
            return source;
        }
        finally
        {
            handle.Free();
        }
    }
}
