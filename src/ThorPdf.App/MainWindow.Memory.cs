using System.Windows;
using System.Windows.Threading;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;

namespace ThorPdf.App;

/// <summary>
/// Cuidado de la memoria con varias pestañas: las que no se miran y no tienen cambios pendientes se ponen en reposo
/// (se cierra su motor; al volver se abre otro con el mismo archivo, en la misma página), y la caché de páginas
/// dibujadas se ajusta si Windows indica que queda poca memoria libre.
/// </summary>
public partial class MainWindow
{
    private DocumentViewModel? _lastCurrent;
    private readonly DispatcherTimer _memoryTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };

    /// <summary>Tiempo sin mirar una pestaña antes de ponerla en reposo (menos si hay muchas o falta memoria).</summary>
    private TimeSpan IdleBeforeRest =>
        RenderCache.MemoryLoadPercent() >= 80 || _documents.Count > 4 ? TimeSpan.FromSeconds(20) : TimeSpan.FromMinutes(3);

    /// <summary>Resultados más grandes que esto (guardar, organizar, comprimir…) devuelven su memoria al terminar.</summary>
    internal const long LargeBufferBytes = 64L * 1024 * 1024;

    /// <summary>Se terminó un trabajo que movió mucha memoria (un PDF grande guardado o generado, muchas páginas exportadas).</summary>
    internal static event Action? AfterLargeWork;

    private void StartMemoryCare()
    {
        AfterLargeWork += () => Dispatcher.InvokeAsync(RecoverAfterLargeWorkAsync, DispatcherPriority.ApplicationIdle);
        _memoryTimer.Tick += async (_, _) => await RestIdleTabsAsync();
        _memoryTimer.Start();
    }

    /// <summary>
    /// Un motor que pasó de esto (PDFium conserva lo que fue leyendo: imágenes, fuentes) se reinicia con el mismo
    /// archivo si su documento no tiene cambios pendientes. Uno recién abierto de ALERA ocupa unos 50 MB.
    /// </summary>
    private const long EngineRecycleBytes = 300L << 20;

    /// <summary>Sin dibujar páginas durante este tiempo, la reserva de búferes de página se suelta.</summary>
    private static readonly TimeSpan PoolIdle = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Tras cerrar una pestaña, .NET recoge enseguida sus imágenes (que viven fuera de su montón). Con
    /// <paramref name="returnToWindows"/> (al soltar la reserva de búferes) la recolección es la «agresiva», la única que
    /// devuelve a Windows las regiones del montón que quedan vacías; si no, .NET las conserva para reutilizarlas.
    /// </summary>
    private void ScheduleCollect(bool returnToWindows = false) => Dispatcher.InvokeAsync(() =>
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, returnToWindows ? GCCollectionMode.Aggressive : GCCollectionMode.Optimized, blocking: true, compacting: true);
    }, DispatcherPriority.ApplicationIdle);

    private static long EnginePrivateBytes(DocumentViewModel doc)
    {
        if (doc.EngineProcessId is not { } pid) return 0;
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return p.PrivateMemorySize64;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return 0;
        }
    }

    private async Task RestIdleTabsAsync()
    {
        var idle = IdleBeforeRest;
        if (RenderCache.MemoryLoadPercent() >= 90) ThorPdf.Core.Ipc.PayloadPool.Clear();
        else if (ThorPdf.Core.Ipc.PayloadPool.PooledBytes > 0 && ThorPdf.Core.Ipc.PayloadPool.SinceLastUse > PoolIdle)
        {
            // Nada se dibujó en un rato (por ejemplo, leyendo con las páginas ya en pantalla, o todo en reposo): la
            // reserva de búferes vuelve a Windows. Si se necesitan, se piden de nuevo.
            ThorPdf.Core.Ipc.PayloadPool.Clear();
            ScheduleCollect(returnToWindows: true);
        }
        foreach (var doc in _documents.ToList())
        {
            if (!doc.CanHibernate) continue;
            bool heavy = EnginePrivateBytes(doc) > EngineRecycleBytes;
            bool idleTab = doc != Current && DateTime.UtcNow - doc.InactiveSince >= idle;
            if (!heavy && !idleTab) continue;
            try
            {
                await doc.HibernateAsync();
                // La pestaña que se mira se despierta enseguida (con su motor nuevo, ya liviano).
                if (doc == Current) await doc.WakeAsync();
            }
            catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException or OperationCanceledException or ObjectDisposedException)
            {
                // si no se pudo, la pestaña sigue despierta
            }
        }
        RenderCache.Trim();
    }

    /// <summary>
    /// Después de un trabajo grande: la ventana devuelve a Windows la memoria de los búferes que ya no usa (compactando
    /// el montón de objetos grandes) y, si el documento no tiene cambios pendientes, su motor se reinicia con el mismo
    /// archivo: PDFium conserva en memoria lo que leyó para el trabajo (por ejemplo, todas las imágenes al organizar) y
    /// esa es la única forma de devolverlo. La página y el zoom se conservan.
    /// </summary>
    private async Task RecoverAfterLargeWorkAsync()
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        if (Current is not { CanHibernate: true } doc || _organizing) return;
        try
        {
            await doc.HibernateAsync();
            if (Current == doc) await doc.WakeAsync(); else doc.InactiveSince = DateTime.UtcNow;
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException or System.IO.IOException or System.IO.InvalidDataException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            ErrorDialog.Show(this, L.F($"No se pudo reanudar «{doc.Title}». Ciérrelo y vuelva a abrirlo."), ex);
        }
    }

    private async Task WakeAsync(DocumentViewModel doc)
    {
        StatusText.Text = L.F($"Reanudando «{doc.Title}»…");
        try
        {
            await doc.WakeAsync();
            if (Current == doc) StatusText.Text = L.F($"{doc.Title}: {doc.PageCount} páginas");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException or System.IO.IOException or System.IO.InvalidDataException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            ErrorDialog.Show(this, L.F($"No se pudo reanudar «{doc.Title}». Ciérrelo y vuelva a abrirlo."), ex);
        }
    }
}
