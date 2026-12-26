using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;

namespace ThorPdf.App;

/// <summary>Texto, tamaño y color de un cuadro de texto libre.</summary>
public sealed record FreeTextChoice(string Text, float FontSize, uint Rgb);

public sealed class FreeTextDialog : Window
{
    private static (string Name, uint Rgb)[] Colors =>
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

    private readonly ComboBox _size = new() { Width = 108 };
    private readonly List<float> _sizes = [.. Sizes];
    private readonly List<uint> _rgbs = [.. Colors.Select(c => c.Rgb)];
    private Button? _ok;

    /// <summary>Qué pasará con las letras que la fuente del cuadro no tiene. Vacío si no falta ninguna.</summary>
    private readonly TextBlock _letters = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 400, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _foreign = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 400, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    private readonly ComboBox _color = new() { Width = 170 };

    private FreeTextDialog()
    {
        Title = L.T("Cuadro de texto");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        AutomationProperties.SetName(_text, L.T("Texto del cuadro"));
        AutomationProperties.SetName(_size, L.T("Tamaño de letra"));
        AutomationProperties.SetName(_color, L.T("Color del texto"));

        foreach (float s in Sizes) _size.Items.Add($"{s} pt");
        _size.SelectedIndex = s_sizeIndex;
        foreach (var (name, rgb) in Colors) _color.Items.Add(ColorItem(name, rgb));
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
                _letters,
                _foreign,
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
        _text.TextChanged += (_, _) => ShowLetters();
        AutomationProperties.SetAutomationId(_letters, "letras-que-faltan");
        AutomationProperties.SetLiveSetting(_letters, AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(_foreign, "hecho-en-otro-programa");
        Loaded += (_, _) => _text.Focus();
    }

    private static StackPanel ColorItem(string name, uint rgb)
    {
        var swatch = new Border
        {
            Width = 14, Height = 14, Margin = new Thickness(0, 0, 6, 0), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)),
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { swatch, new TextBlock { Text = name } } };
    }

    /// <summary>Se avisa mientras se escribe, antes de tocar el documento.</summary>
    private void ShowLetters()
    {
        string missing = StandardLetters.Missing(_text.Text), message = "";
        if (missing.Length > 0)
        {
            string letters = MissingLettersDialog.Spaced(missing);
            message = WindowsFonts.Name(missing) is not { } other ? L.F($"Ninguna fuente de este equipo tiene: {letters}")
                : other.Missing.Length > 0 ? L.F($"Ninguna fuente de este equipo tiene: {MissingLettersDialog.Spaced(other.Missing)}")
                : L.F($"La letra del cuadro no tiene {letters}: se dibujarán con {other.Name}.");
        }
        _letters.Text = message;
        _letters.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_ok is { } ok) ok.IsEnabled = StandardLetters.Missing(_text.Text).Length == 0 || WindowsFonts.Name(missing) is { Missing.Length: 0 };
    }

    private void Accept()
    {
        if (_text.Text.Trim().Length == 0 || _ok is { IsEnabled: false }) return;
        // Un tamaño o un color que solo tiene este cuadro no queda como el habitual.
        if (_size.SelectedIndex < Sizes.Length) s_sizeIndex = Math.Max(0, _size.SelectedIndex);
        if (_color.SelectedIndex < Colors.Length) s_colorIndex = Math.Max(0, _color.SelectedIndex);
        DialogResult = true;
    }

    private FreeTextChoice Choice => new(_text.Text.TrimEnd(), _sizes[Math.Max(0, _size.SelectedIndex)], _rgbs[Math.Max(0, _color.SelectedIndex)]);

    /// <summary>Muestra el texto, el tamaño y el color que tiene el cuadro, aunque no estén entre los que ofrece la lista.</summary>
    private void Show(AnnotationInfo box)
    {
        Title = L.T("Editar cuadro de texto");
        _text.Text = box.Contents;
        _text.IsUndoEnabled = false; // que Ctrl+Z llegue hasta lo que tenía el cuadro, y no lo deje vacío
        _text.IsUndoEnabled = true;
        _text.CaretIndex = _text.Text.Length;
        float size = Math.Clamp(box.FontSize > 0 ? box.FontSize : 12, Limits.MinFreeTextSize, Limits.MaxFreeTextSize);
        if (!_sizes.Contains(size))
        {
            _sizes.Add(size);
            _size.Items.Add($"{size:0.#} pt");
        }
        _size.SelectedIndex = _sizes.IndexOf(size);
        uint rgb = box.Rgb >= 0 ? (uint)box.Rgb : 0;
        int color = _rgbs.FindIndex(c => Near(c, rgb));
        if (color < 0)
        {
            color = _rgbs.Count;
            _rgbs.Add(rgb);
            _color.Items.Add(ColorItem(L.T("El que tiene"), rgb));
        }
        else _rgbs[color] = rgb; // el PDF guarda el color redondeado
        _color.SelectedIndex = color;
        if (_ok is { } ok) ok.Content = L.T("Guardar cambios");
        if (!box.ForeignDrawing) return;
        _foreign.Text = L.T("Este cuadro se hizo en otro programa. Al cambiarlo, THOR lo dibuja a su manera: el fondo, el borde y la letra pueden verse distintos.");
        _foreign.Visibility = Visibility.Visible;
    }

    private static bool Near(uint a, uint b) =>
        Math.Abs((int)(a >> 16) - (int)(b >> 16)) <= 1 && Math.Abs((int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF)) <= 1 && Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF)) <= 1;

    /// <summary>Pide el texto de un cuadro nuevo.</summary>
    public static FreeTextChoice? Ask(Window owner)
    {
        var dialog = new FreeTextDialog { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Choice : null;
    }

    /// <summary>Pide los cambios de un cuadro ya puesto.</summary>
    public static FreeTextChoice? Edit(Window owner, AnnotationInfo box)
    {
        var dialog = new FreeTextDialog { Owner = owner };
        dialog.Show(box);
        return dialog.ShowDialog() == true ? dialog.Choice : null;
    }
}
