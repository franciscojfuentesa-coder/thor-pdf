using System.Windows;
using System.Windows.Controls;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>Niveles de compresión: resolución máxima de las imágenes y calidad JPEG.</summary>
public static class CompressLevels
{
    public static (string Label, string Detail, CompressRequest Request)[] All =>
    [
        (L.T("Alta calidad"), L.T("Imágenes hasta 200 ppp, JPEG calidad 85. Para imprimir."), new CompressRequest(200, 85)),
        (L.T("Equilibrada (recomendada)"), L.T("Imágenes hasta 150 ppp, JPEG calidad 75. Para leer en pantalla y compartir."), new CompressRequest(150, 75)),
        (L.T("Máxima reducción"), L.T("Imágenes hasta 100 ppp, JPEG calidad 60. Para enviar por correo."), new CompressRequest(100, 60)),
    ];

    public static CompressRequest Balanced => All[1].Request;
}

public sealed class CompressDialog : Window
{
    private readonly RadioButton[] _options;

    private CompressDialog(string title)
    {
        Title = L.T("Comprimir PDF");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _options = [.. CompressLevels.All.Select(l => new RadioButton
        {
            GroupName = "level",
            Margin = new Thickness(0, 8, 0, 0),
            Content = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = l.Label, FontWeight = FontWeights.SemiBold },
                    new TextBlock { Text = l.Detail, Opacity = 0.75, TextWrapping = TextWrapping.Wrap },
                },
            },
        })];
        for (int i = 0; i < _options.Length; i++) System.Windows.Automation.AutomationProperties.SetName(_options[i], CompressLevels.All[i].Label + ". " + CompressLevels.All[i].Detail);
        _options[1].IsChecked = true;

        var ok = new Button { Content = L.T("Comprimir"), IsDefault = true, MinWidth = 100, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = L.T("Cancelar"), IsCancel = true, MinWidth = 88 };

        var panel = new StackPanel { Margin = new Thickness(20), MaxWidth = 480 };
        panel.Children.Add(new TextBlock { Text = $"«{title}»", FontWeight = FontWeights.SemiBold });
        foreach (var o in _options) panel.Children.Add(o);
        panel.Children.Add(new TextBlock
        {
            Text = L.T("Se recomprimen las imágenes grandes; el texto y los dibujos no cambian. THOR PDF compara cada página " +
                   "antes y después: si alguna cambia de aspecto, la deja como estaba. Primero verá cuánto se reduce y " +
                   "luego decide si guardar. El original no se modifica."),
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
            Margin = new Thickness(0, 14, 0, 0),
        });
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0),
            Children = { ok, cancel },
        });
        Content = panel;
    }

    public static CompressRequest? Ask(Window owner, string title)
    {
        var dialog = new CompressDialog(title) { Owner = owner };
        if (dialog.ShowDialog() != true) return null;
        int index = Array.FindIndex(dialog._options, o => o.IsChecked == true);
        return CompressLevels.All[Math.Max(0, index)].Request;
    }
}
