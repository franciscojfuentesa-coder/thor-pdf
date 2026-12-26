using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ThorPdf.App;

/// <summary>
/// Muestra un error con su detalle técnico para que el usuario pueda copiarlo.
/// Nada se envía fuera del equipo ni se escribe a disco.
/// </summary>
public static class ErrorDialog
{
    /// <summary>Con la versión completa: con solo los números, dos betas no se distinguen.</summary>
    private static string Details(Exception ex) =>
        $"THOR PDF {typeof(ErrorDialog).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]} · Windows {Environment.OSVersion.Version}\n\n{ex}";

    private static Button CopyButton(string details)
    {
        var copy = new Button { Content = L.T("Copiar detalle"), MinWidth = 110, Margin = new Thickness(0, 0, 8, 0) };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(details); copy.Content = L.T("Copiado"); }
            catch (System.Runtime.InteropServices.ExternalException) { copy.Content = L.T("No se pudo copiar"); }
        };
        return copy;
    }

    /// <summary>Algo previsto que no es una falla: qué pasó y qué hacer. El detalle técnico no se muestra, solo se puede copiar.</summary>
    public static void Tell(Window owner, string title, string summary, string advice, Exception ex)
    {
        var close = new Button { Content = L.T("Cerrar"), MinWidth = 88, IsCancel = true, IsDefault = true };
        var window = new Window
        {
            Title = title,
            Owner = owner,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Children =
                {
                    new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, FontSize = 16 },
                    new TextBlock { Text = advice, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Margin = new Thickness(0, 20, 0, 0),
                        Children = { CopyButton(Details(ex)), close },
                    },
                },
            },
        };
        window.Loaded += (_, _) => close.Focus();
        window.ShowDialog();
    }

    public static void Show(Window? owner, string summary, Exception ex)
    {
        string details = Details(ex);

        var text = new TextBox
        {
            Text = details,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap, // el detalle se ajusta al ancho: sin desplazamiento horizontal
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas, Cascadia Mono, Courier New"),
            MinHeight = 60,
            Margin = new Thickness(0, 12, 0, 0),
        };
        System.Windows.Automation.AutomationProperties.SetName(text, L.T("Detalle del error"));
        var copy = CopyButton(details);
        var close = new Button { Content = L.T("Cerrar"), MinWidth = 88, IsCancel = true, IsDefault = true };

        var window = new Window
        {
            Title = "THOR PDF — Error",
            // Ancho cómodo para el detalle técnico y alto según el contenido, sin pasar del área de trabajo.
            Width = Math.Min(960, SystemParameters.WorkArea.Width * 0.85),
            SizeToContent = SizeToContent.Height,
            MaxHeight = SystemParameters.WorkArea.Height * 0.85,
            MinWidth = 420,
            MinHeight = 260,
            WindowStartupLocation = owner is { IsVisible: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ShowInTaskbar = owner is not { IsVisible: true },
            ResizeMode = ResizeMode.CanResize,
        };
        if (owner is { IsVisible: true }) window.Owner = owner;

        close.Click += (_, _) => window.Close();

        // Botones abajo y mensajes arriba siempre visibles; el detalle ocupa el resto y se achica con la ventana.
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
            Children = { copy, close },
        };
        var header = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = ex is OriginalMovedException ? summary : summary + L.T(" El documento original no se ha modificado."), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = SaveProblem.Describe(ex) ?? ex.GetType().Name + ": " + L.M(ex.Message), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) },
            },
        };
        var root = new DockPanel { Margin = new Thickness(16), LastChildFill = true };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(buttons);
        root.Children.Add(text);
        window.Content = root;
        // Tras el primer ajuste al contenido, el usuario puede cambiar el tamaño libremente.
        window.ContentRendered += (_, _) => { window.SizeToContent = SizeToContent.Manual; window.MaxHeight = double.PositiveInfinity; };
        window.ShowDialog();
    }
}
