using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ThorPdf.App;

/// <summary>
/// No se pudo guardar: qué pasó, qué se puede hacer y botones que dicen lo que hacen. El destacado se activa con Entrar; Esc y cerrar
/// la ventana cancelan, sin perder los cambios.
/// </summary>
internal sealed class SaveProblemDialog : Window
{
    private SaveChoice _choice = SaveChoice.Cancel;

    internal SaveProblemDialog(SaveProblem problem, string file)
    {
        Title = L.T("No se pudo guardar");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        // Sin un archivo anterior (un nombre nuevo, uno que se eliminó) no hay de qué tranquilizar.
        string safe = File.Exists(file)
            ? L.T("El archivo anterior sigue como estaba y sus cambios siguen en el documento.")
            : L.T("Sus cambios siguen en el documento.");

        var title = Text(problem.Title, "Thor.Text", 0);
        title.FontSize = 16;
        title.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);

        var kept = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        kept.Children.Add(Glyph("\uE73E", 14, "Thor.Ok", new Thickness(0, 2, 8, 0)));
        kept.Children.Add(Text(safe, "Thor.Ok", 0));

        var body = new DockPanel { Width = 440 };
        body.Children.Add(Glyph("\uE7BA", 26, "Thor.Danger", new Thickness(0, 0, 16, 0)));
        var explanation = new StackPanel { Children = { title, Text(problem.Advice, "Thor.Text", 6) } };
        if (problem.Figures is { } figures) explanation.Children.Add(Text(figures, "Thor.Text", 6));
        explanation.Children.Add(FullPath(file));
        explanation.Children.Add(kept);
        body.Children.Add(explanation);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        if (problem.CanRetry) Add(L.T("_Reintentar"), SaveChoice.Retry);
        Add(problem.Unverified ? L.T("_Guardar copia para revisión…") : L.T("_Guardar como…"), SaveChoice.Elsewhere);
        if (problem.CanRecreate) Add(L.T("_Volver a crearlo"), SaveChoice.Recreate);
        Add(L.T("Cancelar"), SaveChoice.Cancel);

        var main = (Button)buttons.Children[0];
        main.IsDefault = true;
        main.SetResourceReference(StyleProperty, "AccentButtonStyle"); // el color de acento elegido o, con alto contraste, el de Windows
        // El lector de pantalla anuncia lo que recibe el foco: con el botón dice también qué pasó.
        AutomationProperties.SetHelpText(main, $"{problem.Text} {safe} {file}");
        Content = new StackPanel { Margin = new Thickness(20), Children = { body, buttons } };
        Loaded += (_, _) => main.Focus();

        void Add(string label, SaveChoice choice)
        {
            var button = new Button
            {
                Content = new AccessText { Text = label },
                IsCancel = choice == SaveChoice.Cancel,
                MinWidth = 96,
                Margin = new Thickness(buttons.Children.Count == 0 ? 0 : 8, 0, 0, 0),
            };
            AutomationProperties.SetName(button, label.Replace("_", "", StringComparison.Ordinal));
            button.Click += (_, _) =>
            {
                _choice = choice;
                Close();
            };
            buttons.Children.Add(button);
        }
    }

    private static TextBlock Text(string text, string color, double above)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, above, 0, 0) };
        block.SetResourceReference(TextBlock.ForegroundProperty, color);
        return block;
    }

    /// <summary>
    /// La ruta completa, que se puede seleccionar y copiar. Hasta tres líneas a la vista; una más larga se recorre con las flechas o la
    /// rueda, y así la ventana conserva su tamaño.
    /// </summary>
    private static TextBox FullPath(string file)
    {
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(PaddingProperty, new Thickness(0, 0, 12, 0)); // la barra no tapa las últimas letras
        var bare = new ControlTemplate(typeof(TextBox)) { VisualTree = host };
        var path = new TextBox
        {
            Text = file,
            Template = bare, // sin el recuadro de un campo: es un texto, no algo que se pueda cambiar
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 52, // tres líneas justas; MaxLines no tiene efecto con una plantilla propia
            FontSize = 13,
            MinHeight = 0,
            Padding = new Thickness(0),
            Margin = new Thickness(-2, 8, 0, 0), // el margen propio del cuadro de texto: queda alineado con lo demás
            ToolTip = file,
        };
        path.SetResourceReference(ForegroundProperty, "Thor.SubText");
        AutomationProperties.SetName(path, L.T("Ruta del archivo"));
        path.Loaded += (_, _) => path.ScrollToEnd(); // de una ruta larga, lo primero que se busca es el nombre del archivo
        return path;
    }

    private static TextBlock Glyph(string glyph, double size, string color, Thickness margin)
    {
        var icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size, Margin = margin };
        icon.SetResourceReference(TextBlock.ForegroundProperty, color);
        DockPanel.SetDock(icon, Dock.Left);
        return icon;
    }

    /// <param name="file">Dónde se intentó guardar.</param>
    public static SaveChoice Ask(Window owner, SaveProblem problem, string file)
    {
        var dialog = new SaveProblemDialog(problem, file) { Owner = owner };
        System.Media.SystemSounds.Exclamation.Play();
        dialog.ShowDialog();
        return dialog._choice;
    }
}
