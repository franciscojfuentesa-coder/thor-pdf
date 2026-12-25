using ThorPdf.Core.Pages;
using Xunit;

namespace ThorPdf.Core.Tests;

public class ImagePlacingTests
{
    private static readonly PlaceBox Box = new(100, 100, 80, 40);

    [Theory]
    [InlineData(false, false, 40, 0, 100, 100, 120, 60)]
    [InlineData(true, false, -40, 0, 60, 100, 120, 60)]
    [InlineData(false, true, 0, -20, 100, 80, 120, 60)]
    [InlineData(true, true, 40, 20, 140, 120, 40, 20)]
    public void Resize_KeepsTheRatio_AndTheOppositeCorner(bool west, bool north, double dx, double dy, double left, double top, double width, double height) =>
        Assert.Equal(new PlaceBox(left, top, width, height), ImagePlacing.Resize(Box, west, north, dx, dy, keepRatio: true, min: 8));

    [Fact]
    public void Resize_Free_ChangesOnlyWhatWasDragged()
    {
        Assert.Equal(new PlaceBox(100, 100, 100, 40), ImagePlacing.Resize(Box, false, false, 20, 0, keepRatio: false, min: 8));
        Assert.Equal(new PlaceBox(172, 132, 8, 8), ImagePlacing.Resize(Box, true, true, 500, 500, keepRatio: false, min: 8));
    }

    [Fact]
    public void Crop_StaysInsideTheImage_AndAlwaysLeavesSomething()
    {
        Assert.Equal(Box, ImagePlacing.Crop(Box, Box, true, true, -50, -50, 8));
        Assert.Equal(new PlaceBox(120, 110, 60, 30), ImagePlacing.Crop(Box, Box, true, true, 20, 10, 8));
        Assert.Equal(new PlaceBox(100, 100, 8, 8), ImagePlacing.Crop(Box, Box, false, false, -500, -500, 8));
        // Una imagen más chica que el mínimo tampoco falla.
        var tiny = new PlaceBox(10, 10, 4, 4);
        Assert.Equal(tiny, ImagePlacing.Crop(tiny, tiny, true, false, 3, -3, 8));
    }

    [Fact]
    public void Align_FindsEdgesAndCenters_OfTheNearest()
    {
        PlaceBox[] others = [new(300, 50, 100, 20), new(20, 300, 400, 100)];
        // El borde izquierdo queda a 3 del de la primera; el centro, a 2 del centro de la segunda a lo alto.
        var (box, guides) = ImagePlacing.Align(new PlaceBox(303, 332, 50, 40), others, 1000, 1000, 6);
        Assert.Equal(new PlaceBox(300, 330, 50, 40), box);
        Assert.Equal([new GuideLine(300, 50, 300, 370), new GuideLine(20, 350, 420, 350)], guides);
    }

    [Fact]
    public void Align_CentersOnThePage_AndLeavesAloneWhatIsFar()
    {
        var (box, guides) = ImagePlacing.Align(new PlaceBox(452, 200, 100, 100), [], 1000, 1000, 6);
        Assert.Equal(new PlaceBox(450, 200, 100, 100), box);
        Assert.Equal(new GuideLine(500, 0, 500, 1000), Assert.Single(guides));
        (box, guides) = ImagePlacing.Align(new PlaceBox(440, 200, 100, 100), [], 1000, 1000, 6);
        Assert.Equal(440, box.Left);
        Assert.Empty(guides);
    }

    /// <summary>El tirón es el mismo en pantalla con cualquier ampliación: el doble de zoom, la mitad de distancia en la página.</summary>
    [Theory]
    [InlineData(0.5)]
    [InlineData(1)]
    [InlineData(4)]
    public void Align_PullsTheSame_AtAnyZoom(double zoom)
    {
        PlaceBox[] others = [new(300 * zoom, 50 * zoom, 100 * zoom, 20 * zoom)];
        Assert.Equal(300 * zoom, ImagePlacing.Align(new PlaceBox(300 * zoom + 5, 700 * zoom, 20 * zoom, 40 * zoom), others, 1000 * zoom, 1000 * zoom, 6).Box.Left, 6);
        Assert.Equal(300 * zoom + 7, ImagePlacing.Align(new PlaceBox(300 * zoom + 7, 700 * zoom, 20 * zoom, 40 * zoom), others, 9000 * zoom, 1000 * zoom, 6).Box.Left, 6);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(270, -90, false)]
    [InlineData(-180, 180, false)]
    [InlineData(375, 15, true)]
    [InlineData(89.9, 89.9, true)]
    public void Angles(double given, double normal, bool tilted)
    {
        Assert.Equal(normal, ImagePlacing.Normal(given), 9);
        Assert.Equal(tilted, ImagePlacing.IsTilted(given));
    }
}
