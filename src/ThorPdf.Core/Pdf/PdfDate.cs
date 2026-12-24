using System.Globalization;

namespace ThorPdf.Core.Pdf;

/// <summary>Fechas de PDF: D:AAAAMMDDHHmmSS±HH'mm'. Desde el mes, todo es opcional.</summary>
public static class PdfDate
{
    public static string Format(DateTimeOffset when)
    {
        var offset = when.Offset;
        string zone = offset == TimeSpan.Zero ? "Z" : string.Create(CultureInfo.InvariantCulture, $"{(offset < TimeSpan.Zero ? '-' : '+')}{Math.Abs(offset.Hours):00}'{Math.Abs(offset.Minutes):00}'");
        return "D:" + when.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + zone;
    }

    /// <summary>Null si no es una fecha.</summary>
    public static DateTimeOffset? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string s = text.Trim();
        if (s.StartsWith("D:", StringComparison.Ordinal)) s = s[2..];
        int digits = 0;
        while (digits < s.Length && digits < 14 && char.IsAsciiDigit(s[digits])) digits++;
        if (digits < 4) return null;
        int Part(int start, int length, int missing) =>
            digits >= start + length ? int.Parse(s.AsSpan(start, length), NumberStyles.None, CultureInfo.InvariantCulture) : missing;
        try
        {
            var local = new DateTime(Part(0, 4, 1), Part(4, 2, 1), Part(6, 2, 1), Part(8, 2, 0), Part(10, 2, 0), Math.Min(59, Part(12, 2, 0)), DateTimeKind.Unspecified);
            string zone = s[digits..].Replace("'", "", StringComparison.Ordinal);
            var offset = TimeSpan.Zero;
            if (zone.Length >= 3 && zone[0] is '+' or '-' && int.TryParse(zone.AsSpan(1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int hours))
            {
                int minutes = zone.Length >= 5 && int.TryParse(zone.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int m) ? m : 0;
                offset = new TimeSpan(hours, minutes, 0) * (zone[0] == '-' ? -1 : 1);
            }
            else if (zone.Length == 0)
            {
                offset = TimeZoneInfo.Local.GetUtcOffset(local); // sin zona: se toma la de este equipo
            }
            return new DateTimeOffset(local, offset);
        }
        catch (ArgumentException)
        {
            return null; // 31 de febrero, hora 27…
        }
    }
}
