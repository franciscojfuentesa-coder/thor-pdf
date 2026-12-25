using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ThorPdf.App;

/// <summary>
/// Antes de convertir a Word sin tener Word: qué hará THOR y qué podría perderse. Se puede dejar de mostrar, y volver a pedirlo en
/// Preferencias. Entrar continúa; Esc y cerrar la ventana cancelan.
/// </summary>
internal sealed class NoWordDialog : Window
{
    private readonly CheckBox _never = new() { Margin = new Thickness(0, 16, 0, 0) };
    private bool _accepted;

    /// <param name="tooOld">Hay un Word, pero es de los que no abren PDF (anterior a 2013).</param>
    internal NoWordDialog(bool tooOld)
    {
        Title = L.T("Conversión sin Microsoft Word");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Thor.Base");
        SetResourceReference(ForegroundProperty, "Thor.Text");

        string found = tooOld
            ? L.T("El Microsoft Word de este equipo es anterior a 2013 y no abre archivos PDF.")
            : L.T("No se ha detectado Microsoft Word en este equipo.");
        string able = L.T("THOR PDF puede realizar la conversión utilizando su propio motor, sin conexión a internet y sin necesidad de instalar programas adicionales.");
        string limits = L.T("Algunas imágenes, tablas, colores y elementos del diseño original podrían no conservarse.");

        var title = Text(found, 0);
        title.FontSize = 16;
        title.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);

        _never.Content = L.T("No volver a mostrar este mensaje");
        AutomationProperties.SetAutomationId(_never, "no-volver-a-mostrar");

        var go = new Button { Content = L.T("Continuar con THOR PDF"), IsDefault = true, MinWidth = 96 };
        go.SetResourceReference(StyleProperty, "AccentButtonStyle");
        AutomationProperties.SetHelpText(go, $"{found} {able} {limits}"); // el lector de pantalla anuncia lo que recibe el foco
        go.Click += (_, _) => Finish(true);
        var cancel = new Button { Content = L.T("Cancelar"), IsCancel = true, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => Finish(false);

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Width = 440,
            Children =
            {
                title, Text(able, 10), Text(limits, 10), _never,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0), Children = { go, cancel } },
            },
        };
        Loaded += (_, _) => go.Focus();
    }

    private void Finish(bool accepted)
    {
        // Quien cancela no ha elegido convertir así: la próxima vez se le vuelve a avisar.
        if (accepted && _never.IsChecked == true) Preferences.NoWordNotice = false;
        _accepted = accepted;
        Close();
    }

    private static TextBlock Text(string text, double above) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, above, 0, 0) };

    /// <summary>Pide el visto bueno, salvo que ya se haya pedido no volver a preguntar.</summary>
    public static bool Ask(Window owner, bool tooOld)
    {
        if (!Preferences.NoWordNotice) return true;
        var dialog = new NoWordDialog(tooOld) { Owner = owner };
        dialog.ShowDialog();
        return dialog._accepted;
    }
}
