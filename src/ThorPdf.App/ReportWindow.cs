using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ThorPdf.App;

/// <summary>
/// Informe al terminar una limpieza u ocultación: archivo guardado, lo hecho, lo verificado y lo que no se revisó.
/// Las notas que empiezan por «ATENCIÓN» o «Aviso» se destacan. Devuelve si el usuario quiere abrir la copia.
/// </summary>
public sealed class ReportWindow : Window
{
    private ReportWindow(string title, string path, IReadOnlyList<string> notes)
    {
        Title = title;
        Width = 600;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var list = new StackPanel();
        foreach (string note in notes)
        {
            bool alert = note.StartsWith("ATENCIÓN", StringComparison.Ordinal) || note.StartsWith("Aviso", StringComparison.Ordinal);
            var line = new TextBlock
            {
                Text = "• " + L.M(note),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
                FontWeight = alert ? FontWeights.SemiBold : FontWeights.Normal,
            };
            if (alert) line.Foreground = ThemeBrushes.Danger; // el texto normal toma el color del tema (claro u oscuro)
            list.Children.Add(line);
        }

        var open = new Button { Content = L.T("Abrir la copia"), IsDefault = true, MinWidth = 120, Margin = new Thickness(0, 0, 8, 0) };
        open.Click += (_, _) => DialogResult = true;
        var close = new Button { Content = L.T("Cerrar"), IsCancel = true, MinWidth = 88 };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = L.T("Archivo guardado:"), FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = path, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 10) },
                new TextBlock { Text = L.T("Informe:"), FontWeight = FontWeights.SemiBold },
                list,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0),
                    Children = { open, close },
                },
            },
        };
    }

    public static bool Show(Window owner, string title, string path, IReadOnlyList<string> notes) =>
        new ReportWindow(title, path, notes) { Owner = owner }.ShowDialog() == true;
}
