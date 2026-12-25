namespace ThorPdf.App.Engine;

/// <summary>
/// Turnos para dibujar con el motor de un documento, de a uno. Al quedar libre pasa quien tenga la prioridad más baja <i>en ese momento</i>, no quien
/// llegó antes: al recorrer rápido el documento o cambiar el zoom, primero lo que se está mirando.
/// </summary>
internal sealed class RenderTurns
{
    private sealed record Waiter(Func<int> Priority, TaskCompletionSource Turn);

    private readonly Lock _lock = new();
    private readonly List<Waiter> _waiting = []; // en orden de llegada: con la misma prioridad, el primero
    private bool _taken;

    public bool IsFree
    {
        get { lock (_lock) return !_taken; }
    }

    /// <param name="priority">Se consulta cada vez que se libera el turno, desde quien lo libera (la ventana). No debe lanzar.</param>
    public async Task WaitAsync(Func<int> priority, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Waiter waiter;
        lock (_lock)
        {
            if (!_taken)
            {
                _taken = true;
                return;
            }
            _waiting.Add(waiter = new Waiter(priority, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)));
        }
        using var cancel = ct.Register(() =>
        {
            bool removed;
            lock (_lock) removed = _waiting.Remove(waiter);
            if (removed) waiter.Turn.TrySetCanceled(ct); // si ya no estaba, el turno es suyo y lo devolverá al terminar
        });
        await waiter.Turn.Task;
    }

    public void Release()
    {
        Waiter next;
        lock (_lock)
        {
            if (!_taken) throw new InvalidOperationException();
            if (_waiting.Count == 0)
            {
                _taken = false;
                return;
            }
            next = _waiting.MinBy(w => w.Priority())!;
            _waiting.Remove(next);
        }
        next.Turn.SetResult();
    }
}
