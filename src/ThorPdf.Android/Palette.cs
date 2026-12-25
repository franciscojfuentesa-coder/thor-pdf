using Android.Content.Res;
using Android.Graphics;

namespace ThorPdf.Movil;

/// <summary>Los colores según el tema del teléfono.</summary>
internal static partial class Palette
{
    public static bool Dark { get; private set; }

    public static void Follow(Configuration? configuration) => Dark = configuration is not null && (configuration.UiMode & UiMode.NightMask) == UiMode.NightYes;

    public static Color Of(string key)
    {
        var tone = Colors.First(c => c.Key == key);
        uint rgb = Dark ? tone.Dark : tone.Light;
        return new Color((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }
}
