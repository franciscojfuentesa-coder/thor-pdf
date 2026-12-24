using System.Windows;
using System.Windows.Controls;

namespace ThorPdf.App;

/// <summary>
/// Nombre de una pestaña. Si no cabe se corta por el final; pero cuando otra pestaña abierta empieza igual y lo que se vería es
/// lo mismo en las dos, se conserva también la parte que las distingue: «Informe de ventas…norte».
/// </summary>
public sealed class TabName : Decorator
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(TabName),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Cuántas letras del principio comparte con la pestaña más parecida.</summary>
    public static readonly DependencyProperty SharedProperty = DependencyProperty.Register(nameof(Shared), typeof(int), typeof(TabName),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    private readonly TextBlock _shown = new() { TextTrimming = TextTrimming.CharacterEllipsis };

    public TabName() => Child = _shown;

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public int Shared { get => (int)GetValue(SharedProperty); set => SetValue(SharedProperty, value); }

    /// <summary>Lo que se ve ahora.</summary>
    internal string Shown => _shown.Text;

    protected override Size MeasureOverride(Size constraint)
    {
        string text = Text ?? "";
        if (Width(text) > constraint.Width && Shared > 0) text = Shorten(text, Shared, t => Width(t) <= constraint.Width);
        _shown.Text = text;
        _shown.Measure(constraint);
        return _shown.DesiredSize;

        double Width(string value)
        {
            _shown.Text = value;
            _shown.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return _shown.DesiredSize.Width;
        }
    }

    /// <summary>Letras iguales al principio de dos nombres.</summary>
    internal static int SharedStart(string a, string b)
    {
        int n = 0;
        while (n < a.Length && n < b.Length && char.ToUpperInvariant(a[n]) == char.ToUpperInvariant(b[n])) n++;
        return n;
    }

    /// <summary>El principio, «…» y desde donde el nombre se distingue. Devuelve el nombre entero si cortar por el final ya basta.</summary>
    internal static string Shorten(string text, int shared, Func<string, bool> fits)
    {
        string name = text.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? text[..^4] : text;
        if (shared <= 0 || shared >= name.Length) return text;
        // Lo que distingue ya se vería (con algo más que una letra).
        if (fits(name[..Math.Min(name.Length, shared + 3)] + "…")) return text;
        // Desde el principio de la palabra que cambia, si no está muy atrás.
        int from = shared;
        while (from > 0 && shared - from < 10 && !char.IsWhiteSpace(name[from - 1]) && name[from - 1] is not ('-' or '_' or '.' or '(')) from--;
        if (shared - from >= 10) from = shared;
        for (int end = name.Length; end > shared; end--)
        {
            string tail = name[from..end].Trim() + (end < name.Length ? "…" : "");
            // Un principio que se reconozca, lo más largo que quepa.
            int low = Math.Min(4, from), high = from;
            if (!fits(Joined(low, tail))) continue;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (fits(Joined(middle, tail))) low = middle; else high = middle - 1;
            }
            return Joined(low, tail);
        }
        // Muy angosta: solo lo que la distingue.
        for (int end = name.Length; end > shared; end--)
        {
            string only = "…" + name[from..end].Trim() + (end < name.Length ? "…" : "");
            if (fits(only)) return only;
        }
        return text;

        string Joined(int head, string tail)
        {
            if (head > 0 && char.IsHighSurrogate(name[head - 1])) head--;
            return name[..head].TrimEnd() + "…" + tail;
        }
    }
}
