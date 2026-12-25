using System.Globalization;
using ThorPdf.Core.Pdf;

namespace ThorPdf.Core;

/// <summary>
/// Fechas como las muestra Windows en este equipo (Configuración → Hora e idioma → Región), sin importar el idioma de la interfaz. Es solo
/// cómo se ven: la fecha escrita en el documento no cambia.
/// </summary>
public static class Dates
{
    /// <summary>Fecha y hora cortas, en la hora de este equipo: «24-12-2026 21:05» en Chile, «12/24/2026 9:05 PM» en Estados Unidos.</summary>
    public static string Short(DateTimeOffset when, CultureInfo? culture = null, TimeZoneInfo? zone = null) =>
        TimeZoneInfo.ConvertTime(when, zone ?? TimeZoneInfo.Local).ToString("g", culture ?? CultureInfo.CurrentCulture);

    /// <summary>
    /// Una fecha escrita en el PDF, con segundos. Si se escribió en otra zona horaria se muestra también como está en el documento. Lo que no es
    /// una fecha se deja tal cual.
    /// </summary>
    public static string FromPdf(string raw, CultureInfo? culture = null, TimeZoneInfo? zone = null)
    {
        ArgumentNullException.ThrowIfNull(raw);
        if (PdfDate.Parse(raw) is not { } when) return raw;
        culture ??= CultureInfo.CurrentCulture;
        string digits = raw.StartsWith("D:", StringComparison.Ordinal) ? raw[2..] : raw;
        if (digits.TakeWhile(char.IsAsciiDigit).Count() < 10) return when.ToString("d", culture); // sin hora: convertirla podría cambiar el día
        var here = TimeZoneInfo.ConvertTime(when, zone ?? TimeZoneInfo.Local);
        string local = here.ToString("G", culture);
        if (here.Offset == when.Offset) return local;
        string offset = (when.Offset < TimeSpan.Zero ? "-" : "+") + when.Offset.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        return L.F($"{local} (en el documento: {when.ToString("G", culture)}, UTC{offset})");
    }

    /// <summary>Cuándo se abrió un archivo: hoy y ayer con la hora; antes, el día.</summary>
    public static string Recent(DateTime opened, DateTime now, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (opened.Date == now.Date) return L.T("Hoy, ") + opened.ToString("t", culture);
        if (opened.Date == now.Date.AddDays(-1)) return L.T("Ayer, ") + opened.ToString("t", culture);
        return opened.ToString("d", culture);
    }
}
