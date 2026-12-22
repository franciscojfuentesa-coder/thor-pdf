using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ThorPdf.Core;

namespace ThorPdf.App;

/// <summary>Texto, tamaño y color de un cuadro de texto libre.</summary>
public sealed record FreeTextChoice(string Text, float FontSize, uint Rgb);

public sealed class FreeTextDialog : Window
{
    private static readonly (string Name, uint Rgb)[] Colors =
    [
        (L.T("Negro"), 0x000000), (L.T("Azul"), 0x1F4FD8), (L.T("Rojo"), 0xD42020), (L.T("Verde"), 0x1E8C3A), (L.T("Gris"), 0x606060),
    ];

    private static readonly float[] Sizes = [8, 10, 12, 14, 18, 24, 36];

    // Se recuerdan entre usos durante la sesión.
    private static int s_sizeIndex = 2;
    private static int s_colorIndex;

    private readonly TextBox _text = new()
    {
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        MinHeight = 110,
        Width = 400,
        MaxLength = Limits.MaxFreeTextChars,
    };

    private readonly ComboBox _size = new() { Width = 90 };
    private Button? _ok;
    private readonly ComboBox _color = new() { Width = 130 };

    private FreeTextDialog()
    {
        Title = L.T("Cuadro de texto");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        System.Windows.Automation.AutomationProperties.SetName(_text, L.T("Texto del cuadro"));
        System.Windows.Automation.AutomationProperties.SetName(_size, L.T("Tamaño de letra"));
        System.Windows.Automation.AutomationProperties.SetName(_color, L.T("Color del texto"));

        foreach (float s in Sizes) _size.Items.Add($"{s} pt");
        _size.SelectedIndex = s_sizeIndex;
        foreach (var (name, rgb) in Colors)
        {
            var swatch = new Border
            {
                Width = 14, Height = 14, Margin = new Thickness(0, 0, 6, 0), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)),
            };
            _color.Items.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { swatch, new TextBlock { Text = name } } });
        }
        _color.SelectedIndex = s_colorIndex;

        var ok = new Button { Content = L.T("Añadir texto"), MinWidth = 100, Margin = new Thickness(0, 0, 8, 0) };
        _ok = ok;
        ok.Click += (_, _) => Accept();
        var cancel = new Button { Content = L.T("Cancelar"), IsCancel = true, MinWidth = 88 };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = L.T("Texto (Enter: nueva línea · Ctrl+Enter: añadir):"), Margin = new Thickness(0, 0, 0, 6) },
                _text,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(0, 10, 0, 0),
                    Children =
                    {
                        new TextBlock { Text = L.T("Tamaño:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) },
                        _size,
                        new TextBlock { Text = "Color:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 6, 0) },
                        _color,
                    },
                },
                new TextBlock
                {
                    Text = L.T("Las líneas largas se reparten solas. Después puede moverlo o cambiarle el tamaño arrastrándolo."),
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 400, Opacity = 0.7, FontSize = 12, Margin = new Thickness(0, 8, 0, 0),
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 12, 0, 0),
                    Children = { ok, cancel },
                },
            },
        };
        _text.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                e.Handled = true;
                Accept();
            }
        };
        Loaded += (_, _) => _text.Focus();
    }

    private void Accept()
    {
        if (_text.Text.Trim().Length == 0) return;
        s_sizeIndex = Math.Max(0, _size.SelectedIndex);
        s_colorIndex = Math.Max(0, _color.SelectedIndex);
        DialogResult = true;
    }

    /// <summary>Pide el texto. Con <paramref name="initialText"/> sirve para editar un cuadro ya puesto.</summary>
    public static FreeTextChoice? Ask(Window owner, string? initialText = null, uint? initialRgb = null)
    {
        var dialog = new FreeTextDialog { Owner = owner };
        if (initialText is not null)
        {
            dialog.Title = L.T("Editar cuadro de texto");
            dialog._text.Text = initialText.Length > Limits.MaxFreeTextChars ? initialText[..Limits.MaxFreeTextChars] : initialText;
            dialog._text.CaretIndex = dialog._text.Text.Length;
            int color = Array.FindIndex(Colors, c => c.Rgb == initialRgb);
            if (color >= 0) dialog._color.SelectedIndex = color;
            if (dialog._ok is { } ok) ok.Content = L.T("Guardar cambios");
        }
        if (dialog.ShowDialog() != true) return null;
        return new FreeTextChoice(dialog._text.Text.TrimEnd(), Sizes[s_sizeIndex], Colors[s_colorIndex].Rgb);
    }
}
