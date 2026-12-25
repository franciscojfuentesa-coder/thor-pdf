using System.Globalization;
using ThorPdf.Core.Conversion;
using Xunit;

namespace ThorPdf.Core.Tests;

/// <summary>Qué es cada celda de una tabla. La regla: un número mal leído es peor que uno que quedó como texto.</summary>
public class CellReaderTests
{
    private static readonly NumberRules Unknown = new(null, null), Comma = new(',', null, FromRegion: true), Dot = new('.', null, FromRegion: true);

    private static CellValue Read(string text, NumberRules rules, bool codes = false) => CellReader.Read(text, rules, codes, out _, out _);

    [Theory]
    [InlineData("$1.250.000", "Money", "1250000", "\"$\"#,##0;-\"$\"#,##0")]
    [InlineData("$ 1.250", "Money", "1250", "\"$ \"#,##0;-\"$ \"#,##0")]
    [InlineData("-$35.900", "Money", "-35900", "\"$\"#,##0;-\"$\"#,##0")]
    [InlineData("$-35.900", "Money", "-35900", "\"$\"#,##0;-\"$\"#,##0")]
    [InlineData("($35.900)", "Money", "-35900", "\"$\"#,##0;(\"$\"#,##0)")]
    [InlineData("US$ 1.250,50", "Money", "1250.50", "\"US$ \"#,##0.00;-\"US$ \"#,##0.00")]
    [InlineData("1.250,50 €", "Money", "1250.50", "#,##0.00\" €\";-#,##0.00\" €\"")]
    [InlineData("UF 35,5", "Money", "35.5", "\"UF \"0.0;-\"UF \"0.0")]
    [InlineData("12,5 %", "Percent", "0.125", "0.0\" \"%")]
    [InlineData("19%", "Percent", "0.19", "0%")]
    [InlineData("-3,25%", "Percent", "-0.0325", "0.00%")]
    [InlineData("-35.900", "Number", "-35900", "#,##0")]
    [InlineData("\u221235.900", "Number", "-35900", "#,##0")]
    [InlineData("(35.900)", "Number", "-35900", "#,##0;(#,##0)")]
    [InlineData("35.900-", "Number", "-35900", "#,##0;#,##0-")]
    [InlineData("1.234.567,89", "Number", "1234567.89", "#,##0.00")]
    [InlineData("12,5", "Number", "12.5", "0.0")]
    [InlineData("0,125", "Number", "0.125", "0.000")]
    [InlineData("42", "Number", "42", "")]
    [InlineData("0", "Number", "0", "")]
    [InlineData("25/12/2026", "Date", "46381", "dd\\/mm\\/yyyy")]
    [InlineData("5/5/2026", "Date", "46147", "d\\/m\\/yyyy")]
    [InlineData("25-12-2026", "Date", "46381", "dd\\-mm\\-yyyy")]
    [InlineData("2026-12-25", "Date", "46381", "yyyy\\-mm\\-dd")]
    [InlineData("25 de diciembre de 2026", "Date", "46381", "[$-340A]dd\" de \"mmmm\" de \"yyyy")]
    [InlineData("25-dic-2026", "Date", "46381", "[$-340A]dd\\-mmm\\-yyyy")]
    [InlineData("December 25, 2026", "Date", "46381", "[$-409]mmmm\\ d\\,\\ yyyy")]
    [InlineData("25/12/2026 18:00", "Date", "46381.75", "dd\\/mm\\/yyyy\\ hh:mm")]
    [InlineData("14:30", "Time", "0.604166666667", "hh:mm")]
    [InlineData("2:30 p. m.", "Time", "0.604166666667", "h:mm\\ AM/PM")]
    [InlineData("12:00 AM", "Time", "0", "hh:mm\\ AM/PM")]
    public void Chilean_Amounts_AndDates(string text, string kind, string number, string format)
    {
        var value = Read(text, Comma);
        Assert.Equal((kind, decimal.Parse(number, CultureInfo.InvariantCulture), format, text), (value.Kind.ToString(), value.Number, value.Format, value.Text));
    }

    /// <summary>Códigos, identificaciones, índices, notas y todo lo que Excel cambiaría si lo tomara por número o por fórmula.</summary>
    [Theory]
    [InlineData("001234")]
    [InlineData("12.345.678-9")]
    [InlineData("1.3")]
    [InlineData("1.2.3")]
    [InlineData("1.25.000")]
    [InlineData("10.250.1")]
    [InlineData("(1)")]
    [InlineData("12-")]
    [InlineData("1234567890123456")]
    [InlineData("123456789012")]
    [InlineData("+56 9 1234 5678")]
    [InlineData("=1+1")]
    [InlineData("=HYPERLINK(\"http://ejemplo.invalid\")")]
    [InlineData("-2+3")]
    [InlineData("+cmd|' /C calc'!A0")]
    [InlineData("@SUMA(1)")]
    [InlineData("31/02/2026")]
    [InlineData("25/12/26")]
    [InlineData("25/12")]
    [InlineData("25:61")]
    [InlineData("3 de brumario de 2026")]
    [InlineData("12 m²")]
    [InlineData("1E5")]
    [InlineData("--5")]
    [InlineData("$")]
    [InlineData("-")]
    [InlineData("%")]
    [InlineData("$5 USD")]
    [InlineData("1,2,3")]
    [InlineData("١٢٣")]
    [InlineData("")]
    public void OtherThings_StayAsText(string text)
    {
        Assert.Equal(new CellValue(CellKind.Text, text), Read(text, Comma));
    }

    [Theory]
    [InlineData("1,250.50", "1250.50")]
    [InlineData("$1,250", "1250")]
    [InlineData("1.250", "1.250")]
    [InlineData("1,250,000", "1250000")]
    public void English_Amounts(string text, string number) => Assert.Equal(decimal.Parse(number, CultureInfo.InvariantCulture), Read(text, Dot).Number);

    /// <summary>«1.250» puede ser dos cosas: lo dice el documento; si no, la región; si se contradicen, queda como texto.</summary>
    [Fact]
    public void TheDocument_Decides_ThenTheRegion_ThenNobody()
    {
        var region = new NumberRules(',', null, FromRegion: true);
        var english = CellReader.Learn(["1,250.50", "3.75", "texto"], region);
        Assert.Equal(('.', false), (english.DecimalMark, english.FromRegion));
        Assert.Equal(1.250m, Read("1.250", english).Number);

        var silent = CellReader.Learn(["1.250", "38", "hola"], region);
        Assert.Equal((',', true), (silent.DecimalMark, silent.FromRegion));
        Assert.Equal(1250m, CellReader.Read("1.250", silent, false, out bool ambiguous, out bool byRegion).Number);
        Assert.Equal((false, true), (ambiguous, byRegion));

        var mixed = CellReader.Learn(["1,250.50", "1.250,50"], region);
        Assert.Null(mixed.DecimalMark);
        Assert.True(CellReader.Read("1.250", mixed, false, out ambiguous, out _).IsText);
        Assert.True(ambiguous);
        Assert.Equal(1250.5m, Read("1.250,50", mixed).Number); // este no admite otra lectura
    }

    [Fact]
    public void ADate_ThatCouldBeTwo_NeedsAHint()
    {
        Assert.True(CellReader.Read("05/06/2026", Comma, false, out bool ambiguous, out _).IsText);
        Assert.True(ambiguous);
        var rules = CellReader.Learn(["05/06/2026", "25/12/2026"], Comma);
        Assert.True(rules.DayFirst);
        Assert.Equal(new DateTime(2026, 6, 5), new DateTime(1899, 12, 30).AddDays((double)Read("05/06/2026", rules).Number));
        Assert.False(CellReader.Learn(["12/25/2026"], Comma).DayFirst);
        Assert.Null(CellReader.Learn(["12/25/2026", "25/12/2026"], Comma).DayFirst);
    }

    [Fact]
    public void AColumnOfCodes_IsNotConverted()
    {
        Assert.True(Read("4567", Comma, codes: true).IsText);
        Assert.True(CellReader.IsPadded("001234"));
        Assert.False(CellReader.IsPadded("0,5"));
        Assert.All(["Código", "Cod.", "N° de cuenta", "Teléfono", "RUT", "Account"], h => Assert.True(CellReader.NamesCodes(h)));
        Assert.All(["Monto", "Cantidad", "Total", "Codificado", "Contable"], h => Assert.False(CellReader.NamesCodes(h)));
    }

    /// <summary>Lo que Excel mostrará con ese valor y ese formato es lo que decía el PDF, para muchos números al azar y las dos escrituras.</summary>
    [Fact]
    public void ValueAndFormat_ReadBack_AsTheOriginal()
    {
        var random = new Random(139);
        foreach (var (culture, rules) in new[] { ("es-CL", Comma), ("en-US", Dot) })
        {
            var info = (CultureInfo)CultureInfo.GetCultureInfo(culture).Clone();
            (info.NumberFormat.NumberDecimalSeparator, info.NumberFormat.NumberGroupSeparator) = culture == "es-CL" ? (",", ".") : (".", ",");
            for (int i = 0; i < 4000; i++)
            {
                int decimals = random.Next(4);
                decimal number = Math.Round((decimal)(random.NextDouble() * Math.Pow(10, random.Next(1, 10))) * (random.Next(2) == 0 ? 1 : -1), decimals);
                string text = number.ToString((random.Next(3) > 0 ? "N" : "F") + decimals, info);
                var value = Read(text, rules);
                if (value.IsText) Assert.Fail($"{text} ({culture}) quedó como texto");
                Assert.Equal(number, value.Number);
                string shape = value.Format.Length == 0 ? "0" : value.Format;
                Assert.Equal(text, value.Number.ToString(shape, info));
            }
        }
    }
}
