using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace ThorPdf.App.ViewModels;

/// <summary>
/// Caché única, para todas las pestañas, de páginas y miniaturas ya dibujadas que salieron de pantalla (para volver a
/// ellas al instante sin pedirlas al motor). Tiene un tope total que depende de la RAM del equipo y baja cuando
/// Windows avisa que queda poca memoria libre. Al pasarse del tope se descartan primero las de pestañas que no se
/// están mirando y, entre ellas, las usadas hace más tiempo. Lo que está en pantalla no está aquí: solo lo descartable.
/// </summary>
internal static class RenderCache
{
    private sealed record Entry(object Owner, bool IsThumb, int Page, double Zoom, int Rotation, BitmapSource Image, long Bytes);

    private static readonly LinkedList<Entry> s_entries = new(); // primero = usado más recientemente
    private static long s_pageBytes;
    private static long s_thumbBytes;

    /// <summary>Pestaña que se está mirando: sus imágenes son las últimas en descartarse.</summary>
    public static object? ActiveOwner { get; set; }

    public static long PageBytes => s_pageBytes;
    public static long ThumbBytes => s_thumbBytes;

    /// <summary>
    /// Tope para páginas: 1/80 de la RAM (entre 48 y 160 MB: 100 MB con 8 GB). Si la memoria del equipo está ocupada
    /// sobre el 80 %, la mitad; sobre el 90 %, lo mínimo.
    /// </summary>
    public static long PageBudget
    {
        get
        {
            long budget = Math.Clamp(TotalRam / 80, 48L << 20, 160L << 20);
            int load = MemoryLoadPercent();
            return load >= 90 ? 16L << 20 : load >= 80 ? budget / 2 : budget;
        }
    }

    /// <summary>RAM del equipo.</summary>
    public static long TotalRam => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

    public static long ThumbBudget => MemoryLoadPercent() >= 90 ? 4L << 20 : 16L << 20;

    public static void Put(object owner, bool isThumb, int page, double zoom, int rotation, BitmapSource image)
    {
        for (var node = s_entries.First; node is not null;)
        {
            var next = node.Next;
            if (node.Value.Owner == owner && node.Value.IsThumb == isThumb && node.Value.Page == page) Drop(node);
            node = next;
        }
        long bytes = (long)image.PixelWidth * image.PixelHeight * 4;
        s_entries.AddFirst(new Entry(owner, isThumb, page, zoom, rotation, image, bytes));
        if (isThumb) s_thumbBytes += bytes; else s_pageBytes += bytes;
        Trim();
    }

    /// <summary>Saca de la caché la imagen de esa página si sigue sirviendo (mismo zoom y giro).</summary>
    public static BitmapSource? Take(object owner, bool isThumb, int page, double zoom, int rotation)
    {
        for (var node = s_entries.First; node is not null; node = node.Next)
        {
            var e = node.Value;
            if (e.Owner != owner || e.IsThumb != isThumb || e.Page != page) continue;
            Drop(node);
            return Math.Abs(e.Zoom - zoom) < 0.001 && e.Rotation == rotation ? e.Image : null;
        }
        return null;
    }

    /// <summary>Olvida las imágenes de una pestaña (o solo de una de sus páginas) porque cambiaron o se cerró.</summary>
    public static void Invalidate(object owner, int page = -1)
    {
        for (var node = s_entries.First; node is not null;)
        {
            var next = node.Next;
            if (node.Value.Owner == owner && (page < 0 || node.Value.Page == page)) Drop(node);
            node = next;
        }
    }

    /// <summary>Deja como mucho <paramref name="perOwner"/> bytes a cada pestaña que no se está mirando.</summary>
    public static void TrimInactive(long perOwner)
    {
        var kept = new Dictionary<object, long>();
        for (var node = s_entries.First; node is not null;)
        {
            var next = node.Next;
            var e = node.Value;
            if (e.Owner != ActiveOwner)
            {
                long used = kept.GetValueOrDefault(e.Owner) + e.Bytes;
                if (used > perOwner) Drop(node); else kept[e.Owner] = used;
            }
            node = next;
        }
    }

    public static void Trim()
    {
        TrimKind(false, PageBudget);
        TrimKind(true, ThumbBudget);
    }

    private static void TrimKind(bool isThumb, long budget)
    {
        // Primero lo de otras pestañas (de lo más antiguo a lo más reciente), después lo de la pestaña activa.
        foreach (bool inactiveOnly in new[] { true, false })
        {
            for (var node = s_entries.Last; node is not null && (isThumb ? s_thumbBytes : s_pageBytes) > budget;)
            {
                var prev = node.Previous;
                if (node.Value.IsThumb == isThumb && (!inactiveOnly || node.Value.Owner != ActiveOwner)) Drop(node);
                node = prev;
            }
        }
    }

    private static void Drop(LinkedListNode<Entry> node)
    {
        if (node.Value.IsThumb) s_thumbBytes -= node.Value.Bytes; else s_pageBytes -= node.Value.Bytes;
        s_entries.Remove(node);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    /// <summary>Porcentaje de la RAM física del equipo en uso (0 si no se puede saber).</summary>
    public static int MemoryLoadPercent()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref status) ? (int)status.dwMemoryLoad : 0;
    }
}
