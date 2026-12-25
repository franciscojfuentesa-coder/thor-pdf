using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Movil;
using Xunit;

namespace ThorPdf.Android.Tests;

/// <summary>Recientes, resultados de la búsqueda y las cuentas nuevas del visor: lo que no necesita un teléfono para probarse.</summary>
public sealed class ReadingDataTests
{
    private static RecentPdf Item(int i, bool reopens = true) => new($"content://ejemplo/{i}", $"Documento {i}.pdf", new Place(i, 0.25, 0.5, 1.5), ReadingMode.Sepia, reopens);

    [Fact]
    public void Recents_KeepOrderPlaceAndMode_AndForgetTheOldest()
    {
        var list = new RecentPdfs();
        for (int i = 0; i < RecentPdfs.Most; i++) Assert.Empty(list.Put(Item(i)));
        list.Put(Item(3) with { Place = new Place(99, 0, 0.5, 1) }); // el mismo: sube y cambia de lugar
        Assert.Equal(RecentPdfs.Most, list.Items.Count);
        Assert.Equal((99, "Documento 3.pdf"), (list.Items[0].Place.Page, list.Items[0].Title));
        Assert.Equal("content://ejemplo/0", Assert.Single(list.Put(Item(50))).Address);

        var again = RecentPdfs.Load(list.Save());
        Assert.Equal(list.Items, again.Items);
        again.Remove("content://ejemplo/50");
        Assert.Null(again.Find("content://ejemplo/50"));
    }

    [Fact]
    public void Recents_CanBeTurnedOff()
    {
        var list = new RecentPdfs();
        list.Put(Item(1));
        list.Enable(false);
        list.Put(Item(2));
        Assert.Empty(list.Items);
        list = RecentPdfs.Load(list.Save());
        Assert.False(list.Enabled);
        list.Enable(true);
        list.Put(Item(2));
        Assert.Single(list.Items);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{"documentos":[{"direccion":7}]}""")]
    [InlineData("""{"documentos":"no"}""")]
    [InlineData("""{"documentos":[{"direccion":"file:///data/x","nombre":"a","pagina":0,"arriba":0,"centro":0,"zoom":1,"modo":0,"reabre":true}]}""")]
    [InlineData("""{"documentos":[{"direccion":"content://a","nombre":"a","pagina":-4,"arriba":0,"centro":0,"zoom":1,"modo":0,"reabre":true}]}""")]
    [InlineData("""{"documentos":[{"direccion":"content://a","nombre":"a","pagina":1,"arriba":0,"centro":0,"zoom":1,"modo":77,"reabre":true}]}""")]
    public void ADamagedFile_StartsOver(string? json) => Assert.Empty(RecentPdfs.Load(json).Items);

    private static SearchHits Hits(int count) => new(count, [.. Enumerable.Range(0, count).Select(i => new HitRect(i, 0.1f, 0.1f * i, 0.2f, 0.02f))], [.. Enumerable.Range(0, count).Select(i => new SearchExcerpt($"texto {i}", 0, 5))]);

    [Fact]
    public void Search_StartsHere_AndIsListedInOrder()
    {
        Assert.Equal([3, 4, 0, 1, 2], SearchResults.Order(3, 5));
        var results = new SearchResults(5);
        foreach (int page in SearchResults.Order(3, 5)) results.Add(page, Hits(page == 4 ? 0 : 2));
        Assert.True(results.Finished);
        Assert.Equal([0, 0, 1, 1, 2, 2, 3, 3], results.Items.Select(i => i.Page));
        Assert.Equal((3, 6), (results.Active!.Page, results.ActiveIndex)); // la primera desde donde se leía
        results.Move(1);
        Assert.Equal(0, results.Move(1)!.Page); // de la última, a la primera
        Assert.Equal(3, results.Move(-1)!.Page);
        Assert.Equal(2, results.On(1).Count());
        Assert.Null(new SearchResults(5).Move(1));
    }

    [Fact]
    public void Search_HasALimit()
    {
        var results = new SearchResults(100);
        for (int page = 0; page < 6; page++) results.Add(page, Hits(1000));
        Assert.Equal((Limits.MaxSearchListed, true, true), (results.Items.Count, results.Full, results.Finished));
    }

    private static PageStrip Strip()
    {
        var strip = new PageStrip([.. Enumerable.Repeat(new PageSize(595, 842), 10)], 10, 2000);
        strip.Resize(1000, 2000, 100, 100);
        return strip;
    }

    [Fact]
    public void PointAt_IsTheInverseOfArea()
    {
        var strip = Strip();
        strip.GoToPage(4);
        strip.ZoomTo(2, 300, 700);
        foreach (int page in new[] { strip.Visible.First, strip.Visible.Last })
        {
            var (left, top, width, height) = strip.Area(page);
            var at = strip.PointAt(left + 0.25 * width, top + 0.75 * height);
            Assert.NotNull(at);
            Assert.Equal((page, 0.25, 0.75), (at.Value.Page, Math.Round(at.Value.X, 3), Math.Round(at.Value.Y, 3)));
        }
        strip.GoTo(Place.Start);
        Assert.Null(strip.PointAt(2, 500)); // el margen
    }

    [Fact]
    public void Reveal_ShowsThePoint_AndDoesNotMoveIfItIsAlreadySeen()
    {
        var strip = Strip();
        strip.Reveal(7, 0.5, 0.6);
        var (_, top, _, height) = strip.Area(7);
        Assert.InRange(top + 0.6 * height, 100, 1900);
        double y = strip.Y;
        strip.Reveal(7, 0.5, 0.62);
        Assert.Equal(y, strip.Y);
        strip.ZoomTo(6, 500, 500);
        strip.Reveal(2, 0.95, 0.1);
        var (left, _, width, _) = strip.Area(2);
        Assert.InRange(left + 0.95 * width, 0, 1000);
    }
}
