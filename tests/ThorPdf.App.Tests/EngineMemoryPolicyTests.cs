using ThorPdf.App;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>Reglas de memoria de los motores: qué pestañas descansan, en qué orden y cuándo no.</summary>
public class EngineMemoryPolicyTests
{
    private const long MB = 1L << 20, GB = 1L << 30;

    private static EngineState Tab(string name, long mb, double unused, bool active = false, bool canRest = true, double quiet = 60, double sinceWake = -1) =>
        new(name, mb * MB, active, canRest, TimeSpan.FromSeconds(unused), TimeSpan.FromSeconds(quiet), sinceWake < 0 ? TimeSpan.MaxValue : TimeSpan.FromSeconds(sinceWake));

    private static string Plan(long ram, int load, params EngineState[] tabs) => string.Join(",", EngineMemoryPolicy.Plan(tabs, ram, load, tabs.Length));

    [Fact]
    public void UnderBudget_OnlyIdleTabsRest()
    {
        Assert.Equal("", Plan(16 * GB, 50, Tab("a", 100, 0, active: true), Tab("b", 100, 60), Tab("c", 100, 120)));
        Assert.Equal("c", Plan(16 * GB, 50, Tab("a", 100, 0, active: true), Tab("b", 100, 60), Tab("c", 100, 200)));
    }

    [Fact]
    public void OverBudget_LeastRecentlyUsedRestFirst_UntilThreeQuarters()
    {
        // 8 GB: 512 MB en total. Suman 800: descansan las más antiguas hasta bajar de 384.
        Assert.Equal("d,c,b", Plan(8 * GB, 50, Tab("a", 200, 0, active: true), Tab("b", 200, 30), Tab("c", 200, 60), Tab("d", 200, 90)));
        // Entre el 75 % y el 100 % no pasa nada: esa holgura evita dormir y despertar sin parar.
        Assert.Equal("", Plan(16 * GB, 50, Tab("a", 240, 0, active: true), Tab("b", 240, 30), Tab("c", 240, 40), Tab("d", 240, 50)));
    }

    [Theory]
    [InlineData(4, 150)]
    [InlineData(8, 200)]
    [InlineData(16, 250)]
    [InlineData(32, 300)]
    [InlineData(64, 300)]
    public void EngineLimit_DependsOnTheRam(int gb, int mb)
    {
        Assert.Equal(mb * MB, EngineMemoryPolicy.EngineLimit(gb * GB));
        Assert.Equal(mb * MB, EngineMemoryPolicy.EngineLimit(gb * GB - 300 * MB)); // la parte que se reserva el equipo
    }

    [Fact]
    public void LowSystemMemory_ShrinksTheBudget()
    {
        Assert.Equal(512 * MB, EngineMemoryPolicy.Budget(8 * GB, 50));
        Assert.Equal(256 * MB, EngineMemoryPolicy.Budget(8 * GB, 85));
        Assert.Equal(128 * MB, EngineMemoryPolicy.Budget(8 * GB, 95));
        Assert.Equal(256 * MB, EngineMemoryPolicy.Budget(2 * GB, 50));
        Assert.Equal(1536 * MB, EngineMemoryPolicy.Budget(128 * GB, 50));
    }

    [Fact]
    public void JustUsed_OrJustWoken_IsNotPutToSleepForTheBudget()
    {
        EngineState c = Tab("c", 190, 5);
        Assert.Equal("", Plan(8 * GB, 50, Tab("a", 190, 0, active: true), Tab("b", 190, 5), c));
        Assert.Equal("", Plan(8 * GB, 50, Tab("a", 190, 0, active: true), Tab("b", 190, 15, sinceWake: 20), c));
        Assert.Equal("b", Plan(8 * GB, 50, Tab("a", 190, 0, active: true), Tab("b", 190, 15, sinceWake: 40), c));
    }

    [Fact]
    public void ActiveDocument_IsRestartedRarely_AndNeverForTheBudget()
    {
        Assert.Equal("", Plan(4 * GB, 95, Tab("a", 140, 0, active: true)));             // aunque falte memoria
        Assert.Equal("a", Plan(8 * GB, 50, Tab("a", 500, 0, active: true)));            // creció demasiado y está quieto
        Assert.Equal("", Plan(8 * GB, 50, Tab("a", 250, 0, active: true, quiet: 0.4)));  // se están pasando páginas
        Assert.Equal("a", Plan(8 * GB, 50, Tab("a", 310, 0, active: true, quiet: 0.4))); // sin pausa, pero ya creció de más
        Assert.Equal("", Plan(8 * GB, 50, Tab("a", 500, 0, active: true, sinceWake: 90))); // se reinició hace poco
    }

    [Fact]
    public void DocumentsThatCouldLoseWork_NeverRest()
    {
        Assert.Equal("", Plan(4 * GB, 95, Tab("a", 900, 0, active: true, canRest: false), Tab("b", 900, 9999, canRest: false)));
    }

    [Fact]
    public void Checks_Converge_InsteadOfCycling()
    {
        // Lo que queda despierto tras una revisión ya no pide más en la siguiente.
        var tabs = Enumerable.Range(0, 8).Select(i => Tab($"t{i}", 150, i == 0 ? 0 : 11 + i, active: i == 0)).ToArray();
        var first = EngineMemoryPolicy.Plan(tabs, 16 * GB, 50, 4);
        Assert.NotEmpty(first);
        Assert.Empty(EngineMemoryPolicy.Plan([.. tabs.Where(t => !first.Contains(t.Document))], 16 * GB, 50, 4));
    }
}
