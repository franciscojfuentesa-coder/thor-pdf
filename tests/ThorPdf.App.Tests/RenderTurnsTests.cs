using ThorPdf.App.Engine;
using Xunit;

namespace ThorPdf.App.Tests;

public class RenderTurnsTests
{
    [Fact]
    public async Task TheClosestGoesFirst_EvenIfItAskedLast_AndWhereverTheReaderIsNow()
    {
        var turns = new RenderTurns();
        int reading = 10;
        await turns.WaitAsync(() => 0, default);
        Assert.False(turns.IsFree);
        var order = new List<int>();
        var done = new List<Task>();
        foreach (int page in new[] { 1, 2, 9, 30, 31, 10 })
        {
            done.Add(Task.Run(async () =>
            {
                await turns.WaitAsync(() => Math.Abs(page - Volatile.Read(ref reading)), default);
                order.Add(page); // de a uno: lo protege el propio turno
                if (page == 10) Volatile.Write(ref reading, 30); // mientras se dibujaba, se saltó a la 30
                turns.Release();
            }));
        }
        await Task.Delay(300); // que todos estén esperando
        turns.Release();
        await Task.WhenAll(done).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([10, 30, 31, 9, 2, 1], order);
        Assert.True(turns.IsFree);
    }

    [Fact]
    public async Task ACancelledWait_NeverKeepsTheTurn()
    {
        var turns = new RenderTurns();
        await turns.WaitAsync(() => 0, default);
        using var cancel = new CancellationTokenSource();
        var cancelled = turns.WaitAsync(() => 0, cancel.Token);
        var other = turns.WaitAsync(() => 5, default);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => turns.WaitAsync(() => 0, cancel.Token));
        turns.Release();
        await other.WaitAsync(TimeSpan.FromSeconds(10));
        turns.Release();
        Assert.True(turns.IsFree);
        Assert.Throws<InvalidOperationException>(turns.Release);

        // Cancelar justo cuando toca: o se tuvo el turno y se devuelve, o se canceló; nunca se pierde.
        for (int i = 0; i < 2_000; i++)
        {
            await turns.WaitAsync(() => 0, default);
            using var racing = new CancellationTokenSource();
            var waiting = turns.WaitAsync(() => 0, racing.Token);
            var cancelling = Task.Run(racing.Cancel);
            turns.Release();
            try
            {
                await waiting;
                turns.Release();
            }
            catch (OperationCanceledException)
            {
            }
            await cancelling;
            Assert.True(turns.IsFree);
        }
    }
}
