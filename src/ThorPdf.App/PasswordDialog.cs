using System.Windows;
using System.Windows.Controls;

namespace ThorPdf.App;

/// <summary>Solicita la contraseña de un documento. La contraseña no se guarda ni se registra.</summary>
public sealed class PasswordDialog : Window
{
    private readonly PasswordBox _box = new() { MinWidth = 280, Margin = new Thickness(0, 8, 0, 0) };

    private PasswordDialog(string documentTitle, bool wrongPassword, bool permissions, string? purpose)
    {
        Title = permissions ? L.T("Contraseña de permisos") : L.T("Documento protegido");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var ok = new Button { Content = permissions ? L.T("Aceptar") : L.T("Abrir"), IsDefault = true, MinWidth = 88, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = L.T("Cancelar"), IsCancel = true, MinWidth = 88 };
        ok.Click += (_, _) => DialogResult = true;

        var message = (wrongPassword, permissions) switch
        {
            (true, true) => L.F($"Esa no es la contraseña de permisos de «{documentTitle}». Inténtelo de nuevo " +
                            $"(la contraseña para abrir no sirve para esto):"),
            (true, false) => L.F($"La contraseña no es correcta. Inténtelo de nuevo para «{documentTitle}»:"),
            (false, true) => purpose ?? L.F($"«{documentTitle}» tiene restricciones. Para cambiar o quitar su protección, introduzca la contraseña de permisos:"),
            _ => L.F($"«{documentTitle}» está protegido. Introduzca la contraseña:"),
        };

        System.Windows.Automation.AutomationProperties.SetName(_box, L.T("Contraseña del documento"));

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 },
                _box,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 16, 0, 0),
                    Children = { ok, cancel },
                },
            },
        };
        Loaded += (_, _) => _box.Focus();
    }

    public static string? Ask(Window owner, string documentTitle, bool wrongPassword, bool permissions = false, string? purpose = null)
    {
        var dialog = new PasswordDialog(documentTitle, wrongPassword, permissions, purpose) { Owner = owner };
        if (dialog.ShowDialog() != true) return null;
        string password = dialog._box.Password;
        dialog._box.Clear();
        return password.Length > Core.Limits.MaxPasswordChars ? null : password;
    }
}
