using System.Runtime;

namespace ThorPdf.Worker;

/// <summary>
/// Devuelve a Windows la memoria temporal grande del montón administrado (copias de tramas de cientos de MB).
/// Solo actúa cuando el montón creció más de <see cref="Threshold"/> desde la última liberación, para no
/// recolectar en cada página que se dibuja.
/// </summary>
internal static class MemoryReleaser
{
    private const long Threshold = 64L * 1024 * 1024;
    private static long _baseline;

    /// <summary>Libera ya (antes de reservar una copia grande para deshacer).</summary>
    public static void ReleaseNow()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        _baseline = GC.GetTotalMemory(false);
    }

    public static void ReleaseIfLarge()
    {
        long now = GC.GetTotalMemory(false);
        if (now - _baseline < Threshold) return;
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        _baseline = GC.GetTotalMemory(false);
    }
}
