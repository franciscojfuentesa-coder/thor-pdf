using System.Windows.Media;
using Microsoft.Win32;

namespace ThorPdf.App;

/// <summary>
/// Colores de estado que se leen bien en el tema claro y en el oscuro (el de Windows o el elegido en Preferencias). El texto
/// normal no lleva color fijo: lo pone el tema.
/// </summary>
internal static class ThemeBrushes
{
    /// <summary>THOR se ve en oscuro: elegido en Preferencias o, si sigue a Windows, porque Windows está en oscuro.</summary>
    public static bool IsDark => Preferences.Theme switch
    {
        AppTheme.Light => false,
        AppTheme.Dark => true,
        _ => WindowsIsDark,
    };

    private static bool WindowsIsDark
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
            {
                return false;
            }
        }
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>Errores y alertas: rojo oscuro sobre claro, rojo claro sobre oscuro.</summary>
    public static Brush Danger => IsDark ? Frozen(0xFF, 0x6B, 0x6B) : Frozen(0xB2, 0x22, 0x22);

    /// <summary>Advertencias (firmas digitales, contraseña aceptable).</summary>
    public static Brush Warning => IsDark ? Frozen(0xFF, 0xB8, 0x4D) : Frozen(0xA0, 0x52, 0x00);

    /// <summary>Correcto (contraseña fuerte).</summary>
    public static Brush Success => IsDark ? Frozen(0x5F, 0xD3, 0x8D) : Frozen(0x1E, 0x7B, 0x45);
}
