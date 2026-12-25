using Xunit;

namespace ThorPdf.Core.Tests;

/// <summary>El tiempo que falta se dice solo si se sabe.</summary>
public class WorkPaceTests
{
    private static WorkPace Paced(int steps, Func<int, double> at)
    {
        var pace = new WorkPace();
        for (int i = 0; i <= steps; i++) pace.Add(at(i), i);
        return pace;
    }

    [Fact]
    public void AnEvenPace_IsTrusted() => Assert.InRange(Paced(10, i => i).Remaining(10, 40) ?? -1, 29, 31);

    [Fact]
    public void TimeKeepsRunning_BetweenPages() => Assert.InRange(Paced(10, i => i * 2).Remaining(21, 20) ?? -1, 18, 20);

    [Fact]
    public void NothingIsPromised_WithoutEnoughEvidence()
    {
        Assert.Null(new WorkPace().Remaining(30, 10));
        Assert.Null(Paced(10, i => i * 0.1).Remaining(1, 40)); // lleva un segundo
        Assert.Null(Paced(2, i => i * 10).Remaining(20, 40)); // dos páginas
        Assert.Null(Paced(10, i => i).Remaining(10, 500)); // va en el 2 %
        Assert.Null(Paced(10, i => i).Remaining(10, 10)); // ya terminó
    }

    [Fact]
    public void AnUnevenPace_SaysNothing()
    {
        Assert.Null(Paced(10, i => i < 5 ? i : 5 + (i - 5) * 8).Remaining(45, 40)); // se puso mucho más lento
        Assert.Null(Paced(10, i => i).Remaining(60, 40)); // se detuvo en una página
    }
}
