using ThorPdf.Core.Translation;
using Xunit;

namespace ThorPdf.Core.Tests;

public class TranslationTextTests
{
    [Fact]
    public void WrappedLines_BecomeParagraphs()
    {
        const string Page = "CONTRATO FICTICIO\r\nLa persona arrendataria pagará cada mes la suma de 450.000 pe-\r\nsos, y mantendrá la propiedad en el mismo estado en que la\r\nrecibió.\r\nLas partes acuerdan lo siguiente, sin valor legal alguno y so-\r\nlo para probar:\r\n" +
            "• Entregar las llaves\r\n• Revisar las cuentas\r\n\r\nFirmado en Ciudad Ejemplo.";
        Assert.Equal("CONTRATO FICTICIO\nLa persona arrendataria pagará cada mes la suma de 450.000 pesos, y mantendrá la propiedad en el mismo estado en que la recibió.\n" +
            "Las partes acuerdan lo siguiente, sin valor legal alguno y solo para probar:\n• Entregar las llaves\n• Revisar las cuentas\n\nFirmado en Ciudad Ejemplo.", TranslationText.Join(Page));
    }

    [Fact]
    public void Rows_StayApart_AndTheRestIsNotTouched()
    {
        Assert.Equal("Detalle\tMonto\nLuz\t12.500", TranslationText.Join("Detalle\tMonto\nLuz\t12.500"));
        Assert.Equal("12.500 13.000\n14.000 15.000", TranslationText.Join("12.500 13.000\n14.000 15.000"));
        Assert.Equal("", TranslationText.Join(" \r\n "));
        Assert.Equal("una sola", TranslationText.Join("una sola"));
        Assert.Equal("el estado físico\u0020y mental", TranslationText.Join("el estado fí\u0002\nsico y mental"));
    }

    private static Task<string> Upper(string s) => Task.FromResult(s.ToUpperInvariant());

    /// <summary>Lo que no es texto no pasa por el traductor: no puede cambiarlo.</summary>
    [Fact]
    public async Task FiguresAndAddresses_AreNotSent()
    {
        var sent = new List<string>();
        var result = await TranslationText.RunAsync("Total\t$ 1.250.990\tF-00123\n25/12/2026\nana@ejemplo.cl\n\nFin del texto", s => { sent.Add(s); return Upper(s); });
        Assert.Equal("TOTAL\t$ 1.250.990\tF-00123\n25/12/2026\nana@ejemplo.cl\n\nFIN DEL TEXTO", result.Text);
        Assert.Equal(["Total\nFin del texto"], sent);
        Assert.Empty(result.Missing);
    }

    /// <summary>Un texto largo se traduce entero, por partes y en orden: antes se cortaba en 30.000 letras sin decirlo.</summary>
    [Fact]
    public async Task LongTexts_AreSplit_AndNothingIsLost()
    {
        string text = string.Join('\n', Enumerable.Range(1000, 900).Select(i => $"Este es el párrafo número {i} del documento de ejemplo.")) + "\n" + string.Concat(Enumerable.Repeat("Una frase dentro de un párrafo enorme. ", 400)).Trim();
        var parts = new List<int>();
        int most = 0;
        var result = await TranslationText.RunAsync(text, s => { most = Math.Max(most, s.Length); parts.Add(s.Length); return Upper(s); });
        Assert.Equal(text.ToUpperInvariant(), result.Text);
        Assert.True(most <= TranslationText.BatchChars, $"{most}");
        Assert.True(parts.Count > 10);
        string solid = new('a', 10_000);
        Assert.Equal(10_000, (await TranslationText.RunAsync(solid, Upper)).Text.Count(c => c == 'A'));
    }

    /// <summary>Si el traductor junta o parte renglones, se traduce de a uno para no mezclar las celdas.</summary>
    [Fact]
    public async Task IfLinesDoNotMatch_TheyGoOneByOne()
    {
        var result = await TranslationText.RunAsync("uno solo\tdos juntos\ntres más", s => Task.FromResult(s.ToUpperInvariant().Replace("\n", " ", StringComparison.Ordinal)));
        Assert.Equal("UNO SOLO\tDOS JUNTOS\nTRES MÁS", result.Text);
    }

    [Fact]
    public async Task Cancelling_StopsBetweenParts()
    {
        using var stop = new CancellationTokenSource();
        string text = string.Join('\n', Enumerable.Repeat("Una línea cualquiera de texto.", 500));
        await Assert.ThrowsAsync<OperationCanceledException>(() => TranslationText.RunAsync(text, s => { stop.Cancel(); return Upper(s); }, null, stop.Token));
    }

    [Fact]
    public void LostFigures_AreReported()
    {
        Assert.Empty(TranslationText.Missing("El 25 de diciembre de 2026 pagó $1.250,50 y 3 cuotas.", "On December 25, 2026 he paid $1,250.50 and three installments."));
        Assert.Equal(["1.250", "2026"], TranslationText.Missing("Pagó 1.250 en 2026.", "He paid 1,520."));
        Assert.Equal(["48"], TranslationText.Missing("Son 48 horas y luego 48 más.", "It is 48 hours and then more."));
        Assert.Equal(["ana@ejemplo.cl"], TranslationText.Missing("Escriba a ana@ejemplo.cl.", "Write to ana@example.cl."));
        Assert.Empty(TranslationText.Missing("Vea https://ejemplo.cl/a1234.", "See https://ejemplo.cl/a1234."));
    }
}
