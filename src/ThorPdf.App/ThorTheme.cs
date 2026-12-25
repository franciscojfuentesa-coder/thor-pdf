using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>
/// Colores propios de THOR PDF (claro y oscuro) como recursos dinámicos «Thor.*». Siguen el tema de Windows o el que se
/// elija en Preferencias, igual que el tema Fluent (ThemeMode), y se actualizan al cambiarlo, sin reiniciar la aplicación.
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
        ("Thor.OnAccent", 0xFFFFFF, 0x0F1115),
        ("Thor.Ok", 0x15724A, 0x6EE7A0),         // «Motor aislado · sin red»
        ("Thor.OkSoft", 0xE2F3E9, 0x16301F),
        ("Thor.Danger", 0xB3261E, 0xFF9A92),     // herramientas definitivas
    ];

    /// <summary>
    /// Un color de acento: el color, su fondo suave y el texto sobre ese fondo, en claro y en oscuro. Las pruebas exigen
    /// un contraste de 4,5:1 o más en todas las combinaciones que se usan (WCAG AA).
    /// </summary>
    internal sealed record AccentTone(string Id, string Name, uint Light, uint Dark, uint SoftLight, uint SoftDark, uint TextLight, uint TextDark);

    /// <summary>El primero es el normal.</summary>
    internal static readonly AccentTone[] Accents =
    [
        new("azul", "Azul Thor", 0x2457D6, 0x7AA2FF, 0xE7EEFD, 0x243457, 0x1D46B0, 0xC6D6FF),
        new("turquesa", "Turquesa", 0x0B6E78, 0x5CCBD6, 0xDFF3F5, 0x143A40, 0x0A5A63, 0xBDEBF0),
        new("verde", "Verde", 0x1B7340, 0x6FD398, 0xE3F4E9, 0x1A3A27, 0x155C33, 0xC3EFD3),
        new("violeta", "Violeta", 0x6B3FC4, 0xB79CFF, 0xF0EAFC, 0x35285A, 0x5732A3, 0xDED1FF),
        new("magenta", "Magenta", 0xB02A6B, 0xFF8FC0, 0xFCE8F1, 0x4F2239, 0x8F2157, 0xFFD0E4),
        new("naranja", "Naranja", 0xA84A0B, 0xFFAB70, 0xFCEBDF, 0x4A2C17, 0x8A3C08, 0xFFD7BC),
        new("grafito", "Grafito", 0x4A5264, 0xB4BCCB, 0xE9EBF0, 0x333945, 0x3C4352, 0xDDE1E9),
    ];

    /// <summary>Color del papel en cada modo de lectura (el mismo que usa el motor al dibujar).</summary>
    internal static uint PageColor(ReadingMode mode) => mode switch
    {
        ReadingMode.Sepia => 0xF6ECD9,
        ReadingMode.Gray => 0xE3E5E8,
        ReadingMode.Dark => 0x1E1E1E,
        _ => 0xFFFFFF,
    };

    internal static uint Rgb(string key, bool dark) => Palette.First(p => p.Key == key) is var p && dark ? p.Dark : p.Light;

    internal static Color ToColor(uint rgb, byte alpha = 0xFF) => Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    /// <summary>Aplica el tema y el color elegidos en Preferencias a todas las ventanas abiertas.</summary>
    public static void Refresh(Application app)
    {
        var mode = Preferences.Theme switch
        {
            AppTheme.Light => ThemeMode.Light,
            AppTheme.Dark => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
        if (app.ThemeMode != mode)
        {
            foreach (var window in app.Windows.OfType<MainWindow>()) window.KeepPlaceThroughTheme();
            app.ThemeMode = mode;
        }
        Apply(app.Resources);
        RefreshCommentSize(app);
    }

    internal const string CommentScaleKey = "Thor.CommentScale";

    /// <summary>Cuánto se agrandan las tarjetas y la lista de comentarios. Es solo en pantalla: el PDF no cambia.</summary>
    internal static double CommentScale(CommentSize size) => size switch { CommentSize.Large => 1.2, CommentSize.Larger => 1.45, _ => 1 };

    public static void RefreshCommentSize(Application app)
    {
        double scale = CommentScale(Preferences.CommentSize);
        if (app.Resources[CommentScaleKey] is ScaleTransform now && now.ScaleX == scale) return;
        var transform = new ScaleTransform(scale, scale);
        transform.Freeze();
        app.Resources[CommentScaleKey] = transform;
    }

    /// <summary>Carga los colores del tema actual y los mantiene al día.</summary>
    public static void Install(Application app)
    {
        Refresh(app);
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Accessibility)
            {
                app.Dispatcher.BeginInvoke(() => Apply(app.Resources));
            }
        };
    }

    // El tema Fluent calcula estos pinceles una sola vez, al cargarse, a partir del acento que haya en ese momento: sin
    // ponerlos aquí, las casillas, campos y listas se quedan con el color anterior al cambiar el acento.
    private static readonly string[] AccentFills =
    [
        "AccentFillColorDefaultBrush", "AccentButtonBackground", "AccentFillColorSelectedTextBackgroundBrush",
        "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundStrokeChecked",
        "CheckBoxCheckBackgroundFillIndeterminate", "CheckBoxCheckBackgroundStrokeIndeterminate",
        "RadioButtonOuterEllipseCheckedFill", "RadioButtonOuterEllipseCheckedStroke",
        "ComboBoxBorderBrushFocused", "ComboBoxItemPillFillBrush", "ListViewItemPillFillBrush",
        "TextControlFocusedBorderBrush", "TextControlSelectionHighlightColor",
        "ToggleButtonBackgroundChecked", "ProgressBarForeground", "SliderThumbBackground",
    ];

    private static readonly string[] AccentHoverFills =
    [
        "AccentFillColorSecondaryBrush", "AccentButtonBackgroundPointerOver",
        "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundStrokeCheckedPointerOver",
        "CheckBoxCheckBackgroundFillIndeterminatePointerOver", "CheckBoxCheckBackgroundStrokeIndeterminatePointerOver",
        "RadioButtonCheckOuterEllipseCheckedFillPointerOver", "RadioButtonOuterEllipseCheckedStrokePointerOver",
        "ToggleButtonBackgroundCheckedPointerOver", "SliderThumbBackgroundPointerOver",
    ];

    private static readonly string[] AccentPressedFills =
    [
        "AccentFillColorTertiaryBrush", "AccentButtonBackgroundPressed",
        "CheckBoxCheckBackgroundFillCheckedPressed", "CheckBoxCheckBackgroundStrokeCheckedPressed",
        "CheckBoxCheckBackgroundFillIndeterminatePressed", "CheckBoxCheckBackgroundStrokeIndeterminatePressed",
        "RadioButtonCheckOuterEllipseCheckedFillPressed", "RadioButtonCheckOuterEllipseCheckedStrokePressed",
        "ToggleButtonBackgroundCheckedPressed",
    ];

    private static readonly string[] OtherAccentKeys =
    [
        "ListBoxItemSelectedBackgroundThemeBrush", "ListBoxItemSelectedBackgroundPointerOverThemeBrush", "ListBoxItemSelectedBackgroundPressedThemeBrush",
        "AccentTextFillColorPrimaryBrush", "AccentTextFillColorSecondaryBrush", "AccentTextFillColorTertiaryBrush",
        "TextOnAccentFillColorPrimaryBrush", "TextOnAccentFillColorSelectedTextBrush", "AccentButtonForeground", "AccentButtonForegroundPointerOver",
    ];

    private static readonly ResourceKey[] AccentColorKeys =
    [
        SystemColors.AccentColorKey, SystemColors.AccentColorLight1Key, SystemColors.AccentColorLight2Key, SystemColors.AccentColorLight3Key,
        SystemColors.AccentColorDark1Key, SystemColors.AccentColorDark2Key, SystemColors.AccentColorDark3Key,
    ];

    /// <summary>Con el alto contraste de Windows: fondos y textos del sistema, bordes marcados y el color de selección como acento.</summary>
    internal static IEnumerable<(string Key, Color Color)> HighContrast(Color window, Color text, Color highlight, Color onHighlight)
    {
        Color soft = Color.FromRgb(Mix(window.R, text.R), Mix(window.G, text.G), Mix(window.B, text.B));
        foreach (var (key, _, _) in Palette)
        {
            yield return (key, key switch
            {
                "Thor.Text" or "Thor.SubText" or "Thor.Border" or "Thor.Ok" or "Thor.Danger" => text,
                "Thor.Hover" or "Thor.Pressed" => soft,
                "Thor.OnAccent" => onHighlight,
                _ => window,
            });
        }
        yield return ("Thor.Accent", highlight);
        yield return ("Thor.AccentSoft", soft);
        yield return ("Thor.AccentText", text);
        static byte Mix(byte a, byte b) => (byte)(a + ((b - a) * 0.18));
    }

    private static void Apply(ResourceDictionary resources)
    {
        if (SystemParameters.HighContrast)
        {
            // Mandan los colores que eligió el usuario en Windows, también en los controles propios de Windows.
            foreach (string key in AccentFills.Concat(AccentHoverFills).Concat(AccentPressedFills).Concat(OtherAccentKeys)) resources.Remove(key);
            foreach (var key in AccentColorKeys) resources.Remove(key);
            foreach (var (key, color) in HighContrast(SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.HighlightColor, SystemColors.HighlightTextColor))
            {
                if (resources[key] is not SolidColorBrush current || current.Color != color) resources[key] = new SolidColorBrush(color);
            }
            Set("Thor.Page", PageColor(Preferences.Reading));
            return;
        }

        bool dark = ThemeBrushes.IsDark;
        foreach (var (key, light, darkValue) in Palette) Set(key, dark ? darkValue : light);

        var tone = Accents.FirstOrDefault(a => a.Id == Preferences.Accent) ?? Accents[0];
        uint accent = dark ? tone.Dark : tone.Light, text = dark ? tone.TextDark : tone.TextLight, on = Rgb("Thor.OnAccent", dark);
        Set("Thor.Page", PageColor(Preferences.Reading)); // la hoja antes de que llegue su dibujo
        Set("Thor.Accent", accent);
        Set("Thor.AccentSoft", dark ? tone.SoftDark : tone.SoftLight);
        Set("Thor.AccentText", text);

        // Los controles de Windows (casillas, botones principales, campos) usan el mismo color en todas las ventanas.
        foreach (string key in AccentFills) Set(key, accent);
        foreach (string key in AccentHoverFills) Set(key, accent, 0xE6);
        foreach (string key in AccentPressedFills) Set(key, accent, 0xCC);
        // El elemento elegido de una lista: el mismo tono, translúcido como en Windows.
        Set("ListBoxItemSelectedBackgroundThemeBrush", accent, dark ? (byte)0x99 : (byte)0x66);
        Set("ListBoxItemSelectedBackgroundPointerOverThemeBrush", accent, dark ? (byte)0xCC : (byte)0x99);
        Set("ListBoxItemSelectedBackgroundPressedThemeBrush", accent, dark ? (byte)0xE6 : (byte)0xB3);
        foreach (string key in new[] { "AccentTextFillColorPrimaryBrush", "AccentTextFillColorSecondaryBrush", "AccentTextFillColorTertiaryBrush" }) Set(key, text);
        foreach (string key in new[] { "TextOnAccentFillColorPrimaryBrush", "TextOnAccentFillColorSelectedTextBrush", "AccentButtonForeground", "AccentButtonForegroundPointerOver" }) Set(key, on);
        foreach (var key in AccentColorKeys)
        {
            if (resources[key] is not Color current || current != ToColor(accent)) resources[key] = ToColor(accent);
        }

        // Cada recurso que se pone hace que todas las ventanas lo busquen de nuevo: solo los que cambian.
        void Set(string key, uint rgb, byte alpha = 0xFF)
        {
            if (resources[key] is not SolidColorBrush { Opacity: 1 } current || current.Color != ToColor(rgb, alpha)) resources[key] = Frozen(rgb, alpha);
        }
    }

    private static SolidColorBrush Frozen(uint rgb, byte alpha = 0xFF)
    {
        var brush = new SolidColorBrush(ToColor(rgb, alpha));
        brush.Freeze();
        return brush;
    }
}

/// <summary>Ícono (Segoe Fluent Icons) de un botón de herramienta, sin ocupar su Tag ni su contenido.</summary>
public static class Ui
{
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.RegisterAttached("Glyph", typeof(string), typeof(Ui), new FrameworkPropertyMetadata(""));

    public static string GetGlyph(DependencyObject element) => (string)element.GetValue(GlyphProperty);

    public static void SetGlyph(DependencyObject element, string value) => element.SetValue(GlyphProperty, value);

    /// <summary>Panel lateral desplegado (falso: solo sus íconos).</summary>
    public static readonly DependencyProperty IsOpenProperty =
        DependencyProperty.RegisterAttached("IsOpen", typeof(bool), typeof(Ui), new FrameworkPropertyMetadata(true));

    public static bool GetIsOpen(DependencyObject element) => (bool)element.GetValue(IsOpenProperty);

    public static void SetIsOpen(DependencyObject element, bool value) => element.SetValue(IsOpenProperty, value);

    /// <summary>Pestaña de documento muy angosta: solo el nombre.</summary>
    public static readonly DependencyProperty IsCompactProperty =
        DependencyProperty.RegisterAttached("IsCompact", typeof(bool), typeof(Ui), new FrameworkPropertyMetadata(false));

    public static bool GetIsCompact(DependencyObject element) => (bool)element.GetValue(IsCompactProperty);

    public static void SetIsCompact(DependencyObject element, bool value) => element.SetValue(IsCompactProperty, value);
}
