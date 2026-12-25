using System.Windows;
using System.Windows.Controls;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>
/// Informe previo de la limpieza: lo que se encontró y se quitará, las opciones (comentarios, índice, formulario, capas
/// ocultas), los avisos (firmas digitales) y lo que no se pudo analizar. Devuelve las opciones elegidas.
/// </summary>
public sealed class SanitizeDialog : Window
{
    private readonly CheckBox _comments;
    private readonly CheckBox _outline;
    private readonly RadioButton _formKeep = new() { Content = L.T("Conservar los campos y lo escrito en ellos"), IsChecked = true, GroupName = "form" };
    private readonly RadioButton _formClear = new() { Content = L.T("Vaciar los campos (borra lo escrito, las casillas marcadas y las firmas)"), GroupName = "form" };
    private readonly RadioButton _formFlatten = new() { Content = L.T("Fijar lo escrito en la página y quitar el formulario (también fija los comentarios que queden)"), GroupName = "form" };
    private readonly CheckBox _layers;

    private SanitizeDialog(string title, HiddenDataReport report)
    {
        Title = L.T("Limpiar datos ocultos");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var found = new StackPanel { Margin = new Thickness(12, 4, 0, 0) };
        void Add(StackPanel panel, string text) => panel.Children.Add(new TextBlock { Text = "• " + text, TextWrapping = TextWrapping.Wrap, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left });
        if (report.InfoFields.Length == 0) Add(found, L.T("Información del documento: vacía."));
        foreach (var f in report.InfoFields) Add(found, f);
        Add(found, report.HasXmp ? L.T("Metadatos XMP.") : report.Incomplete ? L.T("Metadatos XMP: no se pudo revisar todo el archivo.") : L.T("Metadatos XMP: no hay."));
        if (report.PrivateData > 0) Add(found, L.F($"Datos privados de aplicaciones de edición ({report.PrivateData})."));
        if (report.Attachments > 0) Add(found, L.F($"{report.Attachments} archivo(s) adjunto(s)."));
        if (report.Scripts > 0) Add(found, L.F($"{report.Scripts} script(s) de JavaScript."));
        Add(found, L.T("Acciones automáticas (al abrir o al pasar por la página) y acciones de enlaces que no sean ir a una página o a una web."));
        if (report.HasForm) Add(found, L.T("Scripts del formulario."));

        _comments = new CheckBox
        {
            Content = report.Comments > 0 ? L.F($"Quitar también los comentarios ({report.Comments}): resaltados, notas, dibujos, sellos y firmas manuscritas") : L.T("Quitar también los comentarios (no hay)"),
            IsChecked = report.Comments > 0,
            IsEnabled = report.Comments > 0,
            Margin = new Thickness(0, 12, 0, 0),
        };
        _outline = new CheckBox
        {
            Content = report.OutlineItems > 0 ? L.F($"Conservar el índice ({report.OutlineItems} entradas)") : L.T("Conservar el índice (no hay)"),
            IsChecked = report.OutlineItems > 0,
            IsEnabled = report.OutlineItems > 0,
            Margin = new Thickness(0, 6, 0, 0),
        };

        var formPanel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        if (report.HasForm)
        {
            formPanel.Children.Add(new TextBlock
            {
                Text = report.FilledFields > 0 ? L.F($"Formulario: {report.FilledFields} campo(s) con datos escritos o marcados.") : L.T("Formulario: sin datos escritos."),
                FontWeight = FontWeights.SemiBold,
            });
            foreach (var r in new[] { _formKeep, _formClear, _formFlatten })
            {
                r.Margin = new Thickness(12, 4, 0, 0);
                formPanel.Children.Add(r);
            }
        }

        _layers = new CheckBox
        {
            Content = report.LayerPages.Length > 0
                ? L.F($"Quitar el contenido de las capas ocultas: convierte en imagen {report.LayerPages.Length} página(s) con capas (su texto ya no se podrá seleccionar)")
                : L.T("Quitar capas ocultas (no hay)"),
            IsChecked = report.HiddenLayers > 0 && report.LayerPages.Length > 0,
            IsEnabled = report.LayerPages.Length > 0,
            Margin = new Thickness(0, 12, 0, 0),
        };
        var layerInfo = new TextBlock
        {
            Text = report.Layers > 0 ? L.F($"El documento tiene {report.Layers} capa(s), {report.HiddenLayers} oculta(s) al abrir: lo que está en una capa oculta no se ve, pero sigue en el archivo.") : "",
            TextWrapping = TextWrapping.Wrap, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left, Opacity = 0.75, Margin = new Thickness(24, 2, 0, 0),
            Visibility = report.Layers > 0 ? Visibility.Visible : Visibility.Collapsed,
        };

        var warnings = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        if (report.Signatures > 0)
        {
            warnings.Children.Add(new TextBlock
            {
                Text = L.F($"⚠ Firma digital: el documento tiene {report.Signatures} firma(s). Cualquier cambio, también esta limpieza, hace que la firma " +
                       $"deje de ser válida en la copia. Si necesita conservar la firma válida, comparta el original."),
                TextWrapping = TextWrapping.Wrap, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left, Foreground = ThemeBrushes.Warning, FontWeight = FontWeights.SemiBold,
            });
        }
        if (report.NotAnalyzed.Length > 0)
        {
            warnings.Children.Add(new TextBlock { Text = L.T("No analizado o no revisado:"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
            var notes = new StackPanel { Margin = new Thickness(12, 2, 0, 0) };
            foreach (string n in report.NotAnalyzed) Add(notes, L.M(n));
            warnings.Children.Add(notes);
        }

        var ok = new Button { Content = L.T("Limpiar y guardar como…"), IsDefault = true, MinWidth = 160, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = L.T("Cancelar"), IsCancel = true, MinWidth = 88 };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = L.F($"«{title}» contiene estos datos, que se quitarán:"), FontWeight = FontWeights.SemiBold },
                found,
                _comments,
                _outline,
                formPanel,
                _layers,
                layerInfo,
                warnings,
                new TextBlock
                {
                    Text = L.T("El resultado se guarda como un archivo nuevo; el original no se modifica. Al terminar verá un informe de lo " +
                           "que se hizo y de lo que se pudo verificar en la copia."),
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left, Opacity = 0.75, Margin = new Thickness(0, 12, 0, 0),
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
        if (dialog.ShowDialog() != true) return null;
        var form = dialog._formClear.IsChecked == true ? FormCleanup.ClearValues
                 : dialog._formFlatten.IsChecked == true ? FormCleanup.Flatten
                 : FormCleanup.Keep;
        return new SanitizeRequest(dialog._comments.IsChecked == true, dialog._outline.IsChecked == true, report.HasForm ? form : FormCleanup.Keep,
            dialog._layers.IsChecked == true);
    }
}
