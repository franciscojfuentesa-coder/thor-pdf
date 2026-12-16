using System.Windows;
using System.Windows.Controls;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>Contraseña para abrir, contraseña de permisos y qué se permite (cifrado AES-256).</summary>
public sealed class ProtectDialog : Window
{
    private readonly PasswordBox _open = new() { Width = 240 };
    private readonly PasswordBox _openConfirm = new() { Width = 240 };
    private readonly PasswordBox _owner = new() { Width = 240 };
    private readonly PasswordBox _ownerConfirm = new() { Width = 240 };
    private readonly CheckBox _print = new() { Content = "Imprimir", IsChecked = true };
    private readonly CheckBox _copy = new() { Content = "Copiar texto e imágenes", IsChecked = true };
    private readonly CheckBox _annotate = new() { Content = "Comentar y rellenar formularios", IsChecked = true };
    private readonly CheckBox _modify = new() { Content = "Modificar el contenido", IsChecked = false };
    private readonly CheckBox _assemble = new() { Content = "Reorganizar páginas (extraer, combinar, girar)", IsChecked = false };
    private readonly TextBlock _error = new() { Foreground = System.Windows.Media.Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };

    public ProtectRequest? Result { get; private set; }

    private ProtectDialog(string title)
    {
        Title = "Proteger con contraseña";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        foreach (var (box, name) in new[] { (_open, "Contraseña para abrir"), (_openConfirm, "Repetir contraseña para abrir"), (_owner, "Contraseña de permisos"), (_ownerConfirm, "Repetir contraseña de permisos") })
        {
            System.Windows.Automation.AutomationProperties.SetName(box, name);
        }

        var ok = new Button { Content = "Proteger y guardar como…", IsDefault = true, MinWidth = 170, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => Accept();
        var cancel = new Button { Content = "Cancelar", IsCancel = true, MinWidth = 88 };
        var perms = new StackPanel { Margin = new Thickness(150, 4, 0, 0) };
        foreach (var c in new[] { _print, _copy, _annotate, _modify, _assemble })
        {
            c.Margin = new Thickness(0, 2, 0, 0);
            perms.Children.Add(c);
        }

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = $"«{title}»", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) },
                Row("Contraseña para abrir:", _open),
                Row("Repetir:", _openConfirm),
                Hint("Déjela vacía si cualquiera puede abrirlo, pero con los permisos de abajo."),
                Row("Contraseña de permisos:", _owner),
                Row("Repetir:", _ownerConfirm),
                Hint("Permite cambiar o quitar la protección más adelante. Si la deja vacía, se genera una al azar que nadie conoce."),
                new TextBlock { Text = "Quien lo abra podrá:", Margin = new Thickness(0, 12, 0, 0) },
                perms,
                new TextBlock
                {
                    Text = "Cifrado AES-256. Guarde la contraseña en un lugar seguro: si la olvida, no hay forma de recuperar el documento. " +
                           "El original no se modifica. Los permisos los respetan los lectores serios, pero no todos los programas.",
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Opacity = 0.75, Margin = new Thickness(0, 12, 0, 0),
                },
                _error,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0),
                    Children = { ok, cancel },
                },
            },
        };
        Loaded += (_, _) => _open.Focus();
    }

    private static StackPanel Row(string label, Control input) => new()
    {
        Orientation = Orientation.Horizontal,
        Margin = new Thickness(0, 6, 0, 0),
        Children = { new TextBlock { Text = label, Width = 150, VerticalAlignment = VerticalAlignment.Center }, input },
    };

    private static TextBlock Hint(string text) => new() { Text = text, Opacity = 0.7, FontSize = 12, Margin = new Thickness(150, 2, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 310 };

    private void Accept()
    {
        _error.Text = "";
        if (_open.Password != _openConfirm.Password) { _error.Text = "Las contraseñas para abrir no coinciden."; return; }
        if (_owner.Password != _ownerConfirm.Password) { _error.Text = "Las contraseñas de permisos no coinciden."; return; }
        if (_open.Password.Length > 0 && _open.Password == _owner.Password)
        {
            _error.Text = "Use contraseñas distintas: con la de permisos se puede quitar toda la protección.";
            return;
        }
        bool restricts = new[] { _print, _copy, _annotate, _modify, _assemble }.Any(c => c.IsChecked != true);
        if (_open.Password.Length == 0 && _owner.Password.Length == 0 && !restricts)
        {
            _error.Text = "Ponga alguna contraseña o quite algún permiso; si no, no habría nada que proteger.";
            return;
        }
        if (_open.Password.Length is > 0 and < 6) { _error.Text = "Use al menos 6 caracteres en la contraseña para abrir."; return; }
        Result = new ProtectRequest(_open.Password, _owner.Password, _print.IsChecked == true, _copy.IsChecked == true,
            _modify.IsChecked == true, _annotate.IsChecked == true, _assemble.IsChecked == true);
        DialogResult = true;
    }

    public static ProtectRequest? Ask(Window owner, string title)
    {
        var dialog = new ProtectDialog(title) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }
}
