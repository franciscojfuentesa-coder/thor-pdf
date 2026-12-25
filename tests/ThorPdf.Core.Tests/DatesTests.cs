using System.Globalization;
using ThorPdf.Core.Pdf;
using Xunit;

namespace ThorPdf.Core.Tests;

/// <summary>Las fechas siguen la región de Windows, no el idioma de la interfaz, y nunca cambian lo que dice el documento.</summary>
public class DatesTests
{
    private static readonly CultureInfo Chile = CultureInfo.GetCultureInfo("es-CL"), States = CultureInfo.GetCultureInfo("en-US");
    private static readonly TimeZoneInfo Minus3 = Zone(-3), Plus9 = Zone(9);

    private static TimeZoneInfo Zone(int hours) => TimeZoneInfo.CreateCustomTimeZone("z" + hours, TimeSpan.FromHours(hours), "z", "z");

    /// <summary>Según la versión de sus datos, .NET separa «PM» con un espacio angosto.</summary>
    private static string Plain(string text) => text.Replace('\u202F', ' ').Replace('\u00A0', ' ');

    [Fact]
    public void Short_UsesTheRegionAndTheLocalTime_AcrossDaysAndYears()
    {
        var when = PdfDate.Parse("D:20270101013000Z")!.Value; // 1:30 UTC del 1 de enero
        Assert.StartsWith("31-12-2026", Dates.Short(when, Chile, Minus3), StringComparison.Ordinal); // en Chile todavía era el año anterior
        // La hora, como diga la región: «22:30» o «10:30 p. m.», según los datos de Windows o lo que haya elegido el usuario.
        var own = (CultureInfo)Chile.Clone();
        own.DateTimeFormat.ShortTimePattern = "HH:mm";
        Assert.Equal("31-12-2026 22:30", Dates.Short(when, own, Minus3));
        Assert.Equal("12/31/2026 10:30 PM", Plain(Dates.Short(when, States, Minus3)));
        Assert.Equal("1/1/2027 10:30 AM", Plain(Dates.Short(when, States, Plus9)));
        Assert.StartsWith("01-01-2027", Dates.Short(when, Chile, Plus9), StringComparison.Ordinal);
    }

    [Fact]
    public void FromPdf_ShowsTheOriginalWhenItWasWrittenInAnotherZone()
    {
        Assert.Equal("12/24/2026 9:00:05 PM", Plain(Dates.FromPdf("D:20261224210005-03'00'", States, Minus3)));
        string other = Plain(Dates.FromPdf("D:20261224210005+09'00'", States, Minus3));
        Assert.StartsWith("12/24/2026 9:00:05 AM (", other, StringComparison.Ordinal);
        Assert.Contains("12/24/2026 9:00:05 PM, UTC+09:00", other, StringComparison.Ordinal);
        Assert.Contains("UTC-03:30", Dates.FromPdf("D:20261224210005-03'30'", States, Plus9), StringComparison.Ordinal);
        Assert.Equal("24-12-2026", Dates.FromPdf("D:20261224", Chile, Plus9)); // sin hora no se convierte: podría cambiar el día
        foreach (string raw in new[] { "", "ayer", "D:20261332", "24 de diciembre" }) Assert.Equal(raw, Dates.FromPdf(raw, Chile, Minus3));
    }

    [Fact]
    public void Recent_SaysTodayAndYesterday_AlsoOverNewYear()
    {
        var now = new DateTime(2027, 1, 1, 0, 10, 0);
        Assert.Equal("Hoy, 12:05 AM", Plain(Dates.Recent(now.AddMinutes(-5), now, States)));
        Assert.Equal("Ayer, 11:58 PM", Plain(Dates.Recent(now.AddMinutes(-12), now, States)));
        Assert.StartsWith("Ayer, ", Dates.Recent(now.AddMinutes(-12), now, Chile), StringComparison.Ordinal);
        Assert.Equal("30-12-2026", Dates.Recent(new DateTime(2026, 12, 30, 8, 0, 0), now, Chile));
        Assert.Equal("12/30/2026", Dates.Recent(new DateTime(2026, 12, 30, 8, 0, 0), now, States));
    }
}
