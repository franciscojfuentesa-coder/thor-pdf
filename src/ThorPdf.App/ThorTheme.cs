using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace ThorPdf.App;

/// <summary>
/// Colores propios de THOR PDF (claro y oscuro) como recursos dinámicos «Thor.*». Siguen el tema de Windows igual que
/// el tema Fluent (ThemeMode="System") y se actualizan al cambiarlo, sin reiniciar la aplicación.
/// </summary>
internal static class ThorTheme
{
    private static readonly (string Key, uint Light, uint Dark)[] Palette =
    [
        ("Thor.Base", 0xEEF0F4, 0x14161B),       // marco: barra de título y pestañas
        ("Thor.Surface", 0xFFFFFF, 0x1D2027),    // barras de herramientas y paneles
        ("Thor.Canvas", 0xE3E6EC, 0x0F1115),     // fondo detrás de las páginas
        ("Thor.Field", 0xF1F3F6, 0x272B33),      // campos y controles segmentados
        ("Thor.Hover", 0xE9ECF1, 0x2A2E36),
        ("Thor.Pressed", 0xDDE1E8, 0x343943),
        ("Thor.Border", 0xE0E3E9, 0x2E333C),
        ("Thor.Text", 0x1B1D22, 0xECEEF2),
        ("Thor.SubText", 0x5B6170, 0xA3A9B6),
        ("Thor.Accent", 0x2457D6, 0x7AA2FF),     // Azul Thor
        ("Thor.AccentSoft", 0xE7EEFD, 0x243457),
        ("Thor.AccentText", 0x1D46B0, 0xC6D6FF),
        ("Thor.OnAccent", 0xFFFFFF, 0x0F1115),
        ("Thor.Ok", 0x15724A, 0x6EE7A0),         // «Motor aislado · sin red»
        ("Thor.OkSoft", 0xE2F3E9, 0x16301F),
    ];

    /// <summary>Carga los colores del tema actual y los mantiene al día.</summary>
    public static void Install(Application app)
    {
        Apply(app.Resources);
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            {
                app.Dispatcher.BeginInvoke(() => Apply(app.Resources));
            }
        };
    }

    private static void Apply(ResourceDictionary resources)
    {
        bool dark = ThemeBrushes.IsDark;
        foreach (var (key, light, darkValue) in Palette)
        {
            uint rgb = dark ? darkValue : light;
            var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            brush.Freeze();
            resources[key] = brush;
        }
    }
}

/// <summary>Ícono (Segoe Fluent Icons) de un botón de herramienta, sin ocupar su Tag ni su contenido.</summary>
public static class Ui
{
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.RegisterAttached("Glyph", typeof(string), typeof(Ui), new FrameworkPropertyMetadata(""));

    public static string GetGlyph(DependencyObject element) => (string)element.GetValue(GlyphProperty);

    public static void SetGlyph(DependencyObject element, string value) => element.SetValue(GlyphProperty, value);
}
