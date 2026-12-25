using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ThorPdf.App;

/// <summary>Qué hacer cuando la fuente del párrafo no tiene todas las letras.</summary>
internal enum LetterChoice { KeepEditing, OnlyMissing, Whole }

/// <summary>
/// Antes de cambiar la fuente de un párrafo: qué letras faltan, con cuál se reemplazaría y cómo se ve. Lo recomendado cambia lo menos posible. Esc y cerrar la
/// ventana vuelven al párrafo, sin tocar el documento.
/// </summary>
internal sealed class MissingLettersDialog : Window
{
    private LetterChoice _choice = LetterChoice.KeepEditing;

    internal MissingLettersDialog(string fontName, bool partial, string missing, string substitute, string sample, bool canReplaceAll)
    {
        Title = L.T("Faltan letras en la fuente");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Thor.Base");
        SetResourceReference(ForegroundProperty, "Thor.Text");

        string letters = Spaced(missing);
        string what = fontName.Length > 0 ? L.F($"La fuente de este párrafo ({fontName}) no tiene: {letters}") : L.F($"La fuente de este párrafo no tiene: {letters}");
        string why = partial ? L.T("El PDF trae solo las letras que usaba. ") : "";
        string plan = why + L.F($"Se pueden escribir con {substitute}, que viene con Windows. El aspecto cambiará un poco.");

        var title = Text(what, 0);
        title.FontSize = 16;
        title.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);

        // La muestra es del texto escrito, con la fuente de reemplazo; el nombre trae el estilo al final («Arial negrita»).
        string family = substitute.Replace(" negrita", "", StringComparison.Ordinal).Replace(" cursiva", "", StringComparison.Ordinal);
        var preview = new TextBlock
        {
            Text = sample.Length > 160 ? sample[..160] + "…" : sample, TextWrapping = TextWrapping.Wrap, FontSize = 15, MaxHeight = 90, TextTrimming = TextTrimming.CharacterEllipsis,
            FontFamily = new FontFamily(family),
            FontWeight = substitute.Contains("negrita", StringComparison.Ordinal) ? FontWeights.Bold : FontWeights.Normal,
            FontStyle = substitute.Contains("cursiva", StringComparison.Ordinal) ? FontStyles.Italic : FontStyles.Normal,
        };
        AutomationProperties.SetAutomationId(preview, "muestra");
        var frame = new Border { Child = preview, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 4, 0, 0), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) };
        frame.SetResourceReference(Border.BorderBrushProperty, "Thor.Border");
        frame.SetResourceReference(Border.BackgroundProperty, "Thor.Surface");

        var only = Choice(L.T("Solo esas letras"), "solo-las-que-faltan", LetterChoice.OnlyMissing);
        only.IsDefault = true;
        only.SetResourceReference(StyleProperty, "AccentButtonStyle");
        AutomationProperties.SetHelpText(only, $"{what} {plan}"); // el lector de pantalla anuncia lo que recibe el foco
        var all = Choice(L.T("Todo el párrafo"), "todo-el-parrafo", LetterChoice.Whole);
        all.IsEnabled = canReplaceAll;
        var back = Choice(L.T("Seguir editando"), "seguir-editando", LetterChoice.KeepEditing);
        back.IsCancel = true;

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Width = 460,
            Children =
            {
                title, Text(plan, 10), Text(L.F($"Así se ve {substitute}:"), 14), frame,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0), Children = { only, all, back } },
            },
        };
        Loaded += (_, _) => only.Focus();
    }

    private Button Choice(string text, string id, LetterChoice choice)
    {
        var button = new Button { Content = text, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0) };
        AutomationProperties.SetAutomationId(button, id);
        button.Click += (_, _) =>
        {
            _choice = choice;
            Close();
        };
        return button;
    }

    /// <summary>Las letras separadas, y si son muchas, solo las primeras.</summary>
    internal static string Spaced(string letters)
    {
        var all = letters.EnumerateRunes().Select(r => r.ToString()).ToList();
        return string.Join("  ", all.Take(12)) + (all.Count > 12 ? " …" : "");
    }

    private static TextBlock Text(string text, double above) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, above, 0, 0) };

    public static LetterChoice Ask(Window owner, string fontName, bool partial, string missing, string substitute, string sample, bool canReplaceAll)
    {
        var dialog = new MissingLettersDialog(fontName, partial, missing, substitute, sample, canReplaceAll) { Owner = owner };
        dialog.ShowDialog();
        return dialog._choice;
    }
}
