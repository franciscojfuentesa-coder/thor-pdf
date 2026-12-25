using ThorPdf.Core.Reading;
using Xunit;

namespace ThorPdf.Core.Tests;

/// <summary>Buscar sin tildes, volver atrás, recordar el lugar y desplazarse con suavidad: la lógica, sin ventana ni PDF.</summary>
public sealed class ReadingTests
{
    private static List<(int Start, int Count)> Find(string page, string query, bool matchCase = false, bool matchAccents = false, bool wholeWord = false) =>
        SearchText.From(SearchText.CodePoints(page), matchCase, matchAccents).Find(SearchText.Query(query, matchCase, matchAccents), wholeWord, 1000);

    [Theory]
    [InlineData("La página once", "pagina", 3, 6)]
    [InlineData("La pagina once", "página", 3, 6)]
    [InlineData("La PÁGINA once", "pagina", 3, 6)]
    [InlineData("pingüino", "pinguino", 0, 8)]
    [InlineData("El niño", "niño", 3, 4)]
    [InlineData("El NIÑO", "niño", 3, 4)]
    [InlineData("São Tomé", "sao tome", 0, 8)]
    [InlineData("Dvořák", "dvorak", 0, 6)]
    [InlineData("Việt Nam", "viet nam", 0, 8)]
    [InlineData("la o\uFB01cina", "oficina", 3, 6)]
    [InlineData("dos\r\nlíneas", "dos lineas", 0, 11)]
    [InlineData("pági\u0002na", "pagina", 0, 7)]
    [InlineData("pági\u0002\r\nna", "pagina", 0, 9)]
    [InlineData("pa\u0301gina", "pagina", 0, 7)] // tilde aparte, después
    [InlineData("p\u00B4agina", "pagina", 0, 7)] // tilde suelta, antes
    [InlineData("an\u0303o", "año", 0, 4)]
    [InlineData("a\u02DCno", "año", 0, 4)]
    public void WithoutAccents_ItIsFoundWhereItIs(string page, string query, int start, int count) => Assert.Equal([(start, count)], Find(page, query));

    [Theory]
    [InlineData("Feliz año", "ano")]
    [InlineData("Feliz an\u0303o", "ano")]
    [InlineData("el ano", "año")]
    [InlineData("caña", "cana")]
    public void Enye_IsAnotherLetter(string page, string query) => Assert.Empty(Find(page, query));

    [Fact]
    public void CaseAccentsAndWords_AreOptions()
    {
        Assert.Single(Find("Página página", "página", matchCase: true));
        Assert.Equal([(7, 6)], Find("Pagina página", "página", matchAccents: true));
        Assert.Equal(2, Find("Pagina página", "página").Count);
        Assert.Equal([(9, 3)], Find("salsero, sal", "sal", wholeWord: true));
        Assert.Equal([(0, 2), (2, 2)], Find("aaaa", "aa")); // sin montarse
        Assert.Empty(Find("algo", "   "));
        Assert.Empty(Find("", "algo"));
        // Ñ con mayúscula exacta.
        Assert.Single(Find("AN\u0303O", "AÑO", matchCase: true));
        Assert.Empty(Find("AN\u0303O", "año", matchCase: true));
    }

    [Fact]
    public void StrangeCharacters_DoNotBreakTheSearch()
    {
        uint[] hostile = [0, 0xD800, 0xDFFF, 0x110000, uint.MaxValue, 0xFFFF, 0x301, 'a', 0x301, 0x301, 0x1F600, 0xFFFE, 'b', 0xB4];
        var text = SearchText.From(hostile, matchCase: false, matchAccents: false);
        Assert.Equal([(7, 6)], text.Find("a😀b", false, 10));
        var (excerpt, start, length) = SearchText.Excerpt(hostile, 0, hostile.Length);
        Assert.True(start + length <= excerpt.Length);
        Assert.Equal("", SearchText.Excerpt([], 5, 5).Text);
    }

    [Fact]
    public void Excerpt_IsOneLine_AndMarksTheMatch()
    {
        string page = "Primera línea del documento con bastante texto antes\r\nde la página buscada y después sigue otra frase larga que no cabe entera en el fragmento mostrado";
        int at = page.IndexOf("página", StringComparison.Ordinal);
        var (text, start, length) = SearchText.Excerpt(SearchText.CodePoints(page), at, 6);
        Assert.Equal("página", text.Substring(start, length));
        Assert.StartsWith("…", text, StringComparison.Ordinal);
        Assert.EndsWith("…", text, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', text);
        Assert.Contains("antes de la página", text, StringComparison.Ordinal);
        Assert.True(text.Length < 130);
        // Una coincidencia enorme no llena la lista.
        string many = new('x', 5000);
        Assert.True(SearchText.Excerpt(SearchText.CodePoints(many), 0, 5000).Text.Length <= 170);
        // Sin marcas que den vuelta el texto de la ventana.
        Assert.Equal("ab", SearchText.Excerpt(SearchText.CodePoints("a\u202Eb"), 0, 1).Text);
    }

    private static ReadingPlace At(double page, double zoom = 1) => new((int)page, page - (int)page, 0.5, zoom, ZoomFit.None, 0, 0);

    [Fact]
    public void History_GoesBackAndForward()
    {
        var history = new NavigationHistory();
        Assert.False(history.CanGoBack || history.CanGoForward);
        Assert.Null(history.GoBack(At(1)));
        Assert.True(history.Jump(At(1.2, 1.5), At(10)));
        Assert.True(history.Jump(At(10), At(20)));
        Assert.Equal(At(10), history.GoBack(At(21.3)));
        Assert.Equal(At(1.2, 1.5), history.GoBack(At(10)));
        Assert.False(history.CanGoBack);
        Assert.Equal(At(10), history.GoForward(At(1.2, 1.5)));
        Assert.Equal(At(21.3), history.GoForward(At(10))); // donde de verdad se estaba, no donde se había llegado
        Assert.Equal(At(10), history.GoBack(At(21.3)));
        Assert.True(history.Jump(At(10), At(50))); // un salto nuevo descarta lo de adelante
        Assert.False(history.CanGoForward);
        history.Clear();
        Assert.False(history.CanGoBack);
    }

    [Fact]
    public void History_IgnoresSmallMoves_AndGroupsTheSameSearch()
    {
        var history = new NavigationHistory();
        Assert.False(history.Jump(At(5.1), At(5.4)));
        object search = "cuota";
        Assert.True(history.Jump(At(1), At(8), search));
        Assert.False(history.Jump(At(8), At(12), search));
        Assert.False(history.Jump(At(12.1), At(30), search));
        Assert.Equal(At(1), history.GoBack(At(30)));
        Assert.True(history.Jump(At(1), At(8), search));
        Assert.True(history.Jump(At(40), At(50), search)); // entre medio se fue a otra parte
        Assert.True(history.Jump(At(50), At(60), "otra"));
        for (int i = 0; i < 500; i++) history.Jump(At(i % 2 == 0 ? 1 : 90), At(i % 2 == 0 ? 90 : 1));
        int count = 0;
        while (history.GoBack(At(3)) is not null) count++;
        Assert.Equal(NavigationHistory.Most, count);
    }

    [Theory]
    [InlineData(0, 0, 0.5, 1, 0, 0, false)]
    [InlineData(11, 0, 0.5, 1, 0, 0, false)]
    [InlineData(10, 1, 0.5, 1, 3, 3, true)]
    [InlineData(1, double.NaN, 0.5, 1, 0, 0, false)]
    [InlineData(1, 1.5, 0.5, 1, 0, 0, false)]
    [InlineData(1, 0, 0.5, double.PositiveInfinity, 0, 0, false)]
    [InlineData(1, 0, 0.5, 1, 4, 0, false)]
    [InlineData(1, 0, 0.5, 1, 0, -1, false)]
    public void Place_FromADamagedFile_IsNotUsed(int page, double top, double left, double zoom, int mode, int rotation, bool valid) =>
        Assert.Equal(valid, new ReadingPlace(page, top, left, zoom, ZoomFit.Width, mode, rotation).IsValid(10));

    [Theory]
    [InlineData(60)]
    [InlineData(144)]
    [InlineData(240)]
    public void Glide_ArrivesExactly_WithoutGoingBack_AndStops(int hertz)
    {
        var glide = new ScrollGlide();
        glide.Add(144);
        glide.Add(144);
        double position = 0, before;
        int frames = 0;
        do
        {
            before = position;
            position += glide.Step(1.0 / hertz, 0.8);
            Assert.True(position > before);
            Assert.True(++frames < hertz); // menos de un segundo
        }
        while (glide.IsMoving);
        Assert.Equal(288, position, 0.41);
        Assert.Equal(0, glide.Step(1, 1));
        // Al cambiar de sentido responde enseguida.
        glide.Add(500);
        glide.Step(1.0 / hertz, 1);
        glide.Add(-100);
        Assert.Equal(-100, glide.Remaining);
        Assert.True(glide.Step(1.0 / hertz, 1) < 0);
        // Un cuadro lento no lo hace saltar.
        glide.Stop();
        glide.Add(1000);
        Assert.InRange(glide.Step(5, 1), 1, 700);
        glide.Add(double.NaN);
        Assert.True(double.IsFinite(glide.Remaining));
    }
}
