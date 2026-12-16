using System.Windows;
using System.Windows.Controls;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>Muestra los datos ocultos encontrados y qué se quitará; devuelve las opciones elegidas.</summary>
public sealed class SanitizeDialog : Window
{
    private readonly CheckBox _comments;
    private readonly CheckBox _outline;

    private SanitizeDialog(string title, HiddenDataReport report)
    {
        Title = "Limpiar datos ocultos";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var found = new StackPanel { Margin = new Thickness(12, 4, 0, 0) };
        void Add(string text) => found.Children.Add(new TextBlock { Text = "• " + text, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 });
        if (report.InfoFields.Length == 0) Add("Información del documento: vacía.");
        foreach (var f in report.InfoFields) Add(f);
        Add("Metadatos XMP (si los tiene).");
        if (report.Attachments > 0) Add($"{report.Attachments} archivos adjuntos.");
        if (report.Scripts > 0) Add($"{report.Scripts} scripts de JavaScript.");
        Add("Acciones automáticas (al abrir o al pasar por la página) y acciones de enlaces que no sean ir a una página o a una web.");
        if (report.HasForm) Add("Scripts del formulario. El formulario se conserva y se puede seguir rellenando.");

        _comments = new CheckBox
        {
            Content = report.Comments > 0 ? $"Quitar también los comentarios ({report.Comments}): resaltados, notas, dibujos, sellos y firmas" : "Quitar también los comentarios (no hay)",
            IsChecked = report.Comments > 0,
            IsEnabled = report.Comments > 0,
            Margin = new Thickness(0, 12, 0, 0),
        };
        _outline = new CheckBox
        {
            Content = report.OutlineItems > 0 ? $"Conservar el índice ({report.OutlineItems} entradas)" : "Conservar el índice (no hay)",
            IsChecked = report.OutlineItems > 0,
            IsEnabled = report.OutlineItems > 0,
            Margin = new Thickness(0, 6, 0, 0),
        };

        var ok = new Button { Content = "Limpiar y guardar como…", IsDefault = true, MinWidth = 160, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = "Cancelar", IsCancel = true, MinWidth = 88 };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = $"«{title}» contiene estos datos, que se quitarán:", FontWeight = FontWeights.SemiBold },
                found,
                _comments,
                _outline,
                new TextBlock
                {
                    Text = "El texto, las imágenes y el aspecto de las páginas no cambian. El resultado se guarda como un archivo nuevo; " +
                           "el original no se modifica. El texto visible de las páginas sigue ahí: para tapar información de verdad " +
                           "se necesita la redacción, que llegará pronto.",
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 480, Opacity = 0.75, Margin = new Thickness(0, 12, 0, 0),
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0),
                    Children = { ok, cancel },
                },
            },
        };
    }

    public static SanitizeRequest? Ask(Window owner, string title, HiddenDataReport report)
    {
        var dialog = new SanitizeDialog(title, report) { Owner = owner };
        return dialog.ShowDialog() == true ? new SanitizeRequest(dialog._comments.IsChecked == true, dialog._outline.IsChecked == true) : null;
    }
}
