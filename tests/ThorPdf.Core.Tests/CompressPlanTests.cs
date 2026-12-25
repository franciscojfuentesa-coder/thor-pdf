using ThorPdf.Core.Imaging;
using Xunit;

namespace ThorPdf.Core.Tests;

public class CompressPlanTests
{
    private static readonly long[] Sizes = [12_000, 9_000, 7_000, 5_500, 4_200, 3_000];

    [Theory]
    [InlineData(20_000, 5, 0, true)] // cabe con la mejor calidad
    [InlineData(9_000, 5, 1, true)] // justo
    [InlineData(5_000, 5, 4, true)]
    [InlineData(3_000, 5, 5, true)]
    [InlineData(5_000, 3, 3, false)] // no se baja de la calidad pedida
    [InlineData(1_000, 5, 5, false)]
    [InlineData(1_000, 0, 0, false)]
    public async Task Fit_PicksTheBestQualityThatFits_InFewAttempts(long max, int lowest, int expected, bool fits)
    {
        int attempts = 0;
        var found = await CompressPlan.FitAsync(max, lowest, request =>
        {
            attempts++;
            return Task.FromResult(Sizes[Array.IndexOf(CompressPlan.Steps, request)]);
        }, size => size);
        Assert.Equal((Sizes[expected], CompressPlan.Steps[expected], fits), (found.Best, found.Used, found.Fits));
        Assert.Equal(attempts, found.Attempts);
        Assert.InRange(attempts, 1, CompressPlan.MaxAttempts);
    }

    [Fact]
    public async Task Fit_KeepsTheSmallest_WhenLowerQualityWeighsMore()
    {
        var found = await CompressPlan.FitAsync(1, 5, request => Task.FromResult(request.MaxDpi == 120 ? 10L : 50L), size => size);
        Assert.Equal((10L, false), (found.Best, found.Fits));
    }

    [Fact]
    public void Steps_GoFromBestToWorst()
    {
        for (int i = 1; i < CompressPlan.Steps.Length; i++)
        {
            Assert.True(CompressPlan.Steps[i].MaxDpi < CompressPlan.Steps[i - 1].MaxDpi && CompressPlan.Steps[i].Quality < CompressPlan.Steps[i - 1].Quality);
        }
    }
}
