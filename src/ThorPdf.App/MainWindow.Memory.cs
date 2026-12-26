using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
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
    private TimeSpan IdleBeforeRest => EngineMemoryPolicy.IdleTime(RenderCache.MemoryLoadPercent(), _documents.Count);

    /// <summary>Resultados más grandes que esto (guardar, organizar, comprimir…) devuelven su memoria al terminar.</summary>
    internal const long LargeBufferBytes = 64L * 1024 * 1024;

    /// <summary>Se terminó un trabajo que movió mucha memoria (un PDF grande guardado o generado, muchas páginas exportadas).</summary>
    internal static event Action? AfterLargeWork;

    private void StartMemoryCare()
    {
        Action recover = () => Dispatcher.InvokeAsync(RecoverAfterLargeWorkAsync, DispatcherPriority.ApplicationIdle);
        AfterLargeWork += recover;
        _memoryTimer.Tick += async (_, _) => await RestIdleTabsAsync();
        _collectTimer.Tick += (_, _) => CollectNow();
        _memoryTimer.Start();
        // Un temporizador en marcha y un aviso compartido conservan viva la ventana cerrada, que seguía revisando la memoria y recogiéndola después de cada trabajo grande.
        Closed += (_, _) =>
        {
            AfterLargeWork -= recover;
            _memoryTimer.Stop();
            _collectTimer.Stop();
        };
    }

    /// <summary>Sin dibujar páginas durante este tiempo, la reserva de búferes de página se suelta.</summary>
    private static readonly TimeSpan PoolIdle = TimeSpan.FromMinutes(2);

    private readonly DispatcherTimer _collectTimer = new(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(500) };
    private bool _collectToWindows;

    /// <summary>
    /// Tras cerrar pestañas o terminar un trabajo grande, .NET recoge las imágenes que quedaron sin uso (viven fuera de su
    /// montón). Varias peticiones seguidas se juntan en una sola recolección, medio segundo después de la última: cada una
    /// detiene la ventana un instante. Con <paramref name="returnToWindows"/> es la «agresiva», la única que devuelve a
    /// Windows las regiones del montón que quedan vacías; si no, .NET las conserva para reutilizarlas.
    /// </summary>
    private void ScheduleCollect(bool returnToWindows = false)
    {
        _collectToWindows |= returnToWindows;
        _collectTimer.Stop();
        _collectTimer.Start();
    }

    private void CollectNow()
    {
        _collectTimer.Stop();
        bool toWindows = _collectToWindows;
        _collectToWindows = false;
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, toWindows ? GCCollectionMode.Aggressive : GCCollectionMode.Optimized, blocking: true, compacting: true);
    }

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

    /// <summary>
    /// Hay un trabajo que usa los motores en varios pasos (organizar, convertir, imprimir, OCR, un cuadro de diálogo
    /// abierto…): entre paso y paso el motor parece libre, pero reiniciarlo lo interrumpiría.
    /// </summary>
    private bool EnginesInUse => _organizing || _printing || (ComponentDispatcher.IsThreadModal && !_memoryTestRunning);

    /// <summary>Se está revisando, editando texto o moviendo imágenes en este documento.</summary>
    private bool IsBeingEdited(DocumentViewModel doc) => _reviewDoc == doc || _textDoc == doc || _imageDoc == doc;

    private bool _printing;
    private bool _memoryTestRunning;
    private bool _resting;

    private async Task RestIdleTabsAsync()
    {
        if (_resting) return; // la revisión anterior todavía no termina
        _resting = true;
        try
        {
            int load = RenderCache.MemoryLoadPercent();
            if (load >= 90) ThorPdf.Core.Ipc.PayloadPool.Clear();
            else if (ThorPdf.Core.Ipc.PayloadPool.PooledBytes > 0 && ThorPdf.Core.Ipc.PayloadPool.SinceLastUse > PoolIdle)
            {
                // Nada se dibujó en un rato (por ejemplo, leyendo con las páginas ya en pantalla, o todo en reposo): la
                // reserva de búferes vuelve a Windows. Si se necesitan, se piden de nuevo.
                ThorPdf.Core.Ipc.PayloadPool.Clear();
                ScheduleCollect(returnToWindows: true);
            }
            if (!EnginesInUse)
            {
                var now = DateTime.UtcNow;
                var engines = _documents.Where(d => d.EngineProcessId is not null).Select(d => new EngineState(d, EnginePrivateBytes(d), d == Current,
                    d.CanHibernate && !IsBeingEdited(d), d == Current ? TimeSpan.Zero : now - d.InactiveSince, now - d.LastRender,
                    d.LastWake is { } wake ? now - wake : TimeSpan.MaxValue)).ToList();
                foreach (DocumentViewModel doc in EngineMemoryPolicy.Plan(engines, RenderCache.TotalRam, load, _documents.Count))
                {
                    // Mientras se cerraba el anterior pudo empezar un trabajo o cambiar la pestaña.
                    if (EnginesInUse || IsBeingEdited(doc)) break;
                    await RestAsync(doc);
                }
            }
            RenderCache.Trim();
        }
        finally
        {
            _resting = false;
        }
    }

    /// <summary>
    /// Único camino para cerrar el motor de una pestaña, tanto en reposo como al reiniciarlo: si es la que se mira (o se
    /// eligió mientras se cerraba), se despierta enseguida con un motor nuevo y liviano.
    /// </summary>
    private async Task RestAsync(DocumentViewModel doc)
    {
        if (!await doc.HibernateAsync()) return;
        if (doc == Current) await WakeAsync(doc, announce: false);
    }

    /// <summary>
    /// Después de un trabajo grande: la ventana devuelve a Windows la memoria de los búferes que ya no usa (compactando
    /// el montón de objetos grandes) y, si el documento no tiene cambios pendientes, su motor se reinicia con el mismo
    /// archivo: PDFium conserva en memoria lo que leyó para el trabajo (por ejemplo, todas las imágenes al organizar) y
    /// esa es la única forma de devolverlo. La página y el zoom se conservan.
    /// </summary>
    private async Task RecoverAfterLargeWorkAsync()
    {
        ScheduleCollect(returnToWindows: true);
        if (Current is not { CanHibernate: true } doc || EnginesInUse || IsBeingEdited(doc)) return;
        await RestAsync(doc);
    }

    /// <summary>Despierta una pestaña. Si no se puede, la propia pestaña lo explica y ofrece reabrir el documento.</summary>
    private async Task WakeAsync(DocumentViewModel doc, bool announce = true)
    {
        if (announce) StatusText.Text = L.F($"Reanudando «{doc.Title}»…");
        bool awake = await doc.WakeAsync();
        if (Current != doc) return;
        if (!awake && doc.Error is { } error) StatusText.Text = error;
        else if (awake && announce) StatusText.Text = L.F($"{doc.Title}: {doc.PageCount} páginas");
    }
}
