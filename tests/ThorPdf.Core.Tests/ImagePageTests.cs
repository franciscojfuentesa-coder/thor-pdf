using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.Core.Tests;

/// <summary>Dónde queda cada imagen en su hoja al crear un PDF.</summary>
public class ImagePageTests
{
    /// <summary>En cualquier combinación, la imagen cabe entera dentro de los márgenes, centrada y sin deformarse.</summary>
    [Fact]
    public void AnyImage_Fits_WithoutCropping_OrStretching()
    {
        foreach (var size in Enum.GetValues<ImagePageSize>())
        foreach (var side in Enum.GetValues<ImagePageSide>())
        foreach (double margin in new[] { 0, 28.35, 141.7 })
        foreach (var (w, h) in new[] { (100.0, 100.0), (4000.0, 300.0), (300.0, 4000.0), (10.0, 14.0), (842.0, 595.0) })
        {
            var p = ImagePageLayout.Of(w, h, size, side, margin);
            string which = $"{size} {side} {margin} {w}×{h}: {p}";
            Assert.True(p.X >= margin - 0.01 && p.Y >= margin - 0.01 && p.X + p.Width <= p.PageWidth - margin + 0.01 && p.Y + p.Height <= p.PageHeight - margin + 0.01, which);
            Assert.True(Math.Abs(p.Width / p.Height - w / h) < 1e-6 * w / h, which);
            Assert.True(Math.Abs(p.X * 2 + p.Width - p.PageWidth) < 0.01 && Math.Abs(p.Y * 2 + p.Height - p.PageHeight) < 0.01, which);
            if (size != ImagePageSize.Image && side != ImagePageSide.Automatic) Assert.Equal(side == ImagePageSide.Landscape, p.PageWidth > p.PageHeight);
        }
    }

    [Fact]
    public void TheSheet_FollowsTheImage_UnlessAsked()
    {
        Assert.True(ImagePageLayout.Of(300, 200, ImagePageSize.Letter, ImagePageSide.Automatic, 0) is { PageWidth: 792, PageHeight: 612 });
        Assert.True(ImagePageLayout.Of(300, 200, ImagePageSize.Letter, ImagePageSide.Portrait, 0) is { PageWidth: 612, PageHeight: 792 });
        Assert.True(ImagePageLayout.Of(200, 300, ImagePageSize.Image, ImagePageSide.Automatic, 10) is { PageWidth: 220, PageHeight: 320, X: 10, Width: 200 });
    }

    /// <summary>Girar cuatro veces deja todo igual, y cada orientación conserva si está reflejada.</summary>
    [Fact]
    public void Turning_ComposesWithTheOrientation()
    {
        Assert.Equal([1, 6, 3, 8, 1], Enumerable.Range(0, 5).Select(q => ImagePlacement.Turn(1, q)));
        for (int o = 1; o <= 8; o++)
        {
            Assert.Equal(o, ImagePlacement.Turn(o, 4));
            Assert.Equal(o, ImagePlacement.Turn(ImagePlacement.Turn(o, 1), 3));
            Assert.NotEqual(ImagePlacement.SwapsAxes(o), ImagePlacement.SwapsAxes(ImagePlacement.Turn(o, 1)));
            // La esquina superior izquierda de lo que se ve pasa a ser la superior derecha.
            var before = Corners(o);
            var after = Corners(ImagePlacement.Turn(o, 1));
            Assert.Equal(before[0], after[1]);
            Assert.Equal(before[1], after[2]);
        }

        // Qué esquina de la imagen (en su cuadrado unidad) se ve en cada esquina de la hoja: superior izquierda, superior derecha, inferior derecha, inferior izquierda.
        static (int, int)[] Corners(int orientation)
        {
            var (a, b, c, d, e, f) = ImagePlacement.Matrix(orientation, 0, 0, 1, 1);
            (int, int) At(double x, double y)
            {
                foreach (int u in new[] { 0, 1 }) foreach (int v in new[] { 0, 1 }) if (a * u + c * v + e == x && b * u + d * v + f == y) return (u, v);
                throw new InvalidOperationException();
            }
            return [At(0, 1), At(1, 1), At(1, 0), At(0, 0)];
        }
    }
}
