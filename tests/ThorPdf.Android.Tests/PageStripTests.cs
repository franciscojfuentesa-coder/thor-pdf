using ThorPdf.Core.Ipc;
using ThorPdf.Movil;
using Xunit;

namespace ThorPdf.Android.Tests;

public sealed class PageStripTests
{
    private static PageStrip Strip(int pages = 10, double width = 1080, double height = 2200)
    {
        var strip = new PageStrip([.. Enumerable.Range(0, pages).Select(i => i % 3 == 2 ? new PageSize(842, 595) : new PageSize(595, 842))], 20, 2000);
        strip.Resize(width, height, 150, 200);
        return strip;
    }

    [Fact]
    public void Pages_GoOneBelowTheOther_WithoutOverlap()
    {
        var strip = Strip();
        for (int i = 1; i < strip.Count; i++)
        {
            var (before, now) = (strip.Area(i - 1), strip.Area(i));
            Assert.Equal(before.Top + before.Height + 20, now.Top, 3);
            Assert.Equal(before.Width, now.Width, 3);
        }
        Assert.Equal(1040, strip.PageWidth);
        Assert.Equal(170, strip.Area(0).Top, 3); // debajo de la barra
    }

    [Fact]
    public void Scrolling_NeverLeavesTheDocument()
    {
        var strip = Strip();
        strip.ScrollTo(-500, -500);
        Assert.Equal((0, 0), (strip.X, strip.Y));
        strip.ScrollTo(1e9, 1e9);
        Assert.Equal((strip.MaxX, strip.MaxY), (strip.X, strip.Y));
        Assert.Equal(9, strip.CurrentPage);
        var last = strip.Area(9);
        Assert.Equal(2200 - 200 - 20, last.Top + last.Height, 3); // la última queda sobre la barra de página
    }

    [Theory]
    [InlineData(540, 1100)]
    [InlineData(100, 300)]
    [InlineData(1000, 2100)]
    public void Zoom_KeepsThePointUnderTheFingers(double x, double y)
    {
        var strip = Strip();
        strip.GoToPage(4);
        int page = strip.PageAt(y);
        var before = strip.Area(page);
        double inside = (y - before.Top) / before.Height;
        strip.ZoomTo(3, x, y);
        var after = strip.Area(page);
        Assert.Equal(inside, (y - after.Top) / after.Height, 6);
        Assert.Equal((x - before.Left) / before.Width, (x - after.Left) / after.Width, 1);
        Assert.Equal(3, strip.Zoom);
    }

    [Fact]
    public void Zoom_HasLimits()
    {
        var strip = Strip();
        strip.ZoomTo(100, 0, 0);
        Assert.Equal(PageStrip.MaxZoom, strip.Zoom);
        strip.ZoomTo(0.1, 0, 0);
        Assert.Equal(1, strip.Zoom);
    }

    [Fact]
    public void Turning_KeepsTheLineBeingRead()
    {
        var strip = Strip();
        strip.GoTo(new Place(5, 0.4, 0.5, 1));
        var before = strip.Current;
        strip.Resize(2200, 1080, 100, 100);
        Assert.Equal(before.Page, strip.Current.Page);
        Assert.Equal(before.Top, strip.Current.Top, 6);
        strip.Resize(1080, 2200, 150, 200);
        Assert.Equal(before.Top, strip.Current.Top, 6);
    }

    [Fact]
    public void GoToPage_ShowsItsTop_BelowTheBar()
    {
        var strip = Strip();
        strip.GoToPage(3);
        Assert.Equal(170, strip.Area(3).Top, 3);
        Assert.Equal(3, strip.CurrentPage);
        strip.GoToPage(9999);
        Assert.Equal(9, strip.CurrentPage);
    }

    /// <summary>Lo que se recuerda es la página a la que se fue, no el final de la anterior, con cualquier ancho y zoom.</summary>
    [Theory]
    [InlineData(1080, 1)]
    [InlineData(411, 1)]
    [InlineData(733, 1.7)]
    [InlineData(1600, 3.3)]
    public void GoToPage_IsRememberedAsThatPage(double width, double zoom)
    {
        var strip = Strip(60, width);
        strip.ZoomTo(zoom, 200, 400);
        for (int page = 0; page < 55; page++)
        {
            strip.GoToPage(page);
            var place = strip.Current;
            Assert.Equal(page, place.Page);
            double y = strip.Y;
            strip.ScrollTo(0, 0);
            strip.GoTo(place);
            Assert.Equal(y, strip.Y, 3);
        }
    }

    /// <summary>Al girar el teléfono, la página a la que se fue sigue siendo la que se lee, y al volver queda igual.</summary>
    [Fact]
    public void Turning_KeepsThePageThatWasOpened()
    {
        var strip = Strip(60, 411);
        for (int page = 1; page < 50; page++)
        {
            strip.Resize(411, 800);
            strip.GoToPage(page);
            strip.Resize(800, 411);
            Assert.Equal(page, strip.Current.Page);
            strip.Resize(411, 800);
            Assert.Equal(page, strip.Current.Page);
        }
    }

    [Fact]
    public void BrokenPlaces_AreTamed()
    {
        var strip = Strip();
        strip.GoTo(new Place(-4, double.NaN, double.PositiveInfinity, double.NaN));
        Assert.Equal((1, 0), (strip.Zoom, strip.CurrentPage));
        strip.GoTo(new Place(int.MaxValue, 50, -3, 99));
        Assert.InRange(strip.Y, 0, strip.MaxY);
    }

    [Fact]
    public void Visible_AreOnlyTheOnesOnScreen_AlsoInLongDocuments()
    {
        var strip = Strip(20000);
        strip.GoToPage(12345);
        var (first, last) = strip.Visible;
        Assert.InRange(last - first, 0, 3);
        Assert.InRange(12345, first, last);
    }

    /// <summary>Con el teléfono de lado cada página ocupa mucho más: las que no caben en el tope no se piden, o se dibujarían y soltarían sin parar.</summary>
    [Theory]
    [InlineData(1080, 2400, 100L << 20, new[] { 12, 9 })]
    [InlineData(2400, 1080, 100L << 20, new[] { 11, 9 })]
    [InlineData(2400, 1080, 60L << 20, new[] { 11 })]
    [InlineData(2400, 1080, 30L << 20, new int[0])]
    public void Neighbours_FitInMemory_WithWhatIsShown(int width, int height, long budget, int[] expected)
    {
        var strip = new PageStrip([.. Enumerable.Repeat(new PageSize(595, 842), 100)], 21, 2205);
        strip.Resize(width, height);
        strip.GoToPage(10);
        Assert.Equal(expected, strip.Neighbours(8_000_000, budget));
        strip.ZoomTo(2, 0, 0);
        Assert.Empty(strip.Neighbours(8_000_000, budget));
    }

    [Fact]
    public void RenderSize_FollowsTheScreen_ButHasACeiling()
    {
        var strip = Strip();
        Assert.Equal((1040, (int)Math.Round(1040 * 842 / 595.0)), strip.RenderSize(0, 8_000_000));
        strip.ZoomTo(8, 0, 0);
        var (width, height) = strip.RenderSize(0, 8_000_000);
        Assert.InRange((long)width * height, 7_900_000, 8_100_000);
        Assert.Equal(842 / 595.0, (double)height / width, 2);
    }

    [Fact]
    public void TinyOrEndlessPages_DoNotBreakTheSize()
    {
        var strip = new PageStrip([new PageSize(1, 14400), new PageSize(14400, 1)], 20, 2000);
        strip.Resize(1080, 2200);
        for (int i = 0; i < 2; i++)
        {
            var (width, height) = strip.RenderSize(i, 8_000_000);
            Assert.InRange(width, 1, Core.Limits.MaxBitmapDimension);
            Assert.InRange(height, 1, Core.Limits.MaxBitmapDimension);
        }
    }

    [Fact]
    public void OnATablet_PagesDoNotFillTheWholeWidth()
    {
        var strip = new PageStrip([new PageSize(595, 842)], 20, 1100);
        strip.Resize(2000, 1200);
        Assert.Equal(1100, strip.PageWidth);
        Assert.Equal(450, strip.Area(0).Left);
    }
}
