using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Security;

namespace ThorPdf.App;

/// <summary>
/// Dos protecciones independientes (cifrado AES-256): contraseña para abrir, y restricciones con su propia
/// contraseña de permisos. Se puede usar una, la otra o ambas.
/// </summary>
public sealed class ProtectDialog : Window
{
    private readonly CheckBox _useOpen = new() { Content = L.T("Pedir contraseña para abrir el documento"), IsChecked = true, FontWeight = FontWeights.SemiBold };
    private readonly PasswordBox _open = new() { Width = 240 };
    private readonly PasswordBox _openConfirm = new() { Width = 240 };

    private readonly CheckBox _useRestrict = new() { Content = L.T("Restringir lo que se puede hacer con el documento"), IsChecked = false, FontWeight = FontWeights.SemiBold };
    private readonly PasswordBox _owner = new() { Width = 240 };
    private readonly PasswordBox _ownerConfirm = new() { Width = 240 };
    // Casillas marcadas = acción BLOQUEADA (más claro que «permitir»: lo que se marca es lo que se impide).
    private readonly CheckBox _print = new() { Content = L.T("Imprimir"), IsChecked = false };
    private readonly CheckBox _copy = new() { Content = L.T("Copiar texto e imágenes"), IsChecked = false };
    private readonly CheckBox _fill = new() { Content = L.T("Rellenar formularios"), IsChecked = true };
    private readonly CheckBox _annotate = new() { Content = L.T("Comentar (resaltar, notas, dibujos, firmas)"), IsChecked = true };
    private readonly CheckBox _modify = new() { Content = L.T("Modificar el contenido"), IsChecked = true };
    private readonly CheckBox _assemble = new() { Content = L.T("Reorganizar páginas (extraer, combinar, girar)"), IsChecked = true };
    private readonly TextBlock _openStrength = StrengthLabel();
    private readonly TextBlock _ownerStrength = StrengthLabel();
    private readonly TextBlock _error = new() { Foreground = ThemeBrushes.Danger, TextWrapping = TextWrapping.Wrap, MaxWidth = 480 };

    public ProtectRequest? Result { get; private set; }

    private ProtectDialog(string title)
    {
        Title = L.T("Proteger con contraseña");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        foreach (var (box, name) in new[] { (_open, L.T("Contraseña para abrir")), (_openConfirm, L.T("Repetir contraseña para abrir")), (_owner, L.T("Contraseña de permisos")), (_ownerConfirm, L.T("Repetir contraseña de permisos")) })
        {
            System.Windows.Automation.AutomationProperties.SetName(box, name);
        }

        var ok = new Button { Content = L.T("Proteger y guardar como…"), IsDefault = true, MinWidth = 170, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => Accept();
        var cancel = new Button { Content = L.T("Cancelar"), IsCancel = true, MinWidth = 88 };

        var openPanel = new StackPanel
        {
            Margin = new Thickness(24, 0, 0, 0),
            Children =
            {
                Hint(L.T("Sin esta contraseña nadie puede ver el contenido, en ningún programa. Quien la tenga podrá hacer " +
                     "todo, salvo lo que restrinja abajo.")),
                Row(L.T("Contraseña:"), _open),
                _openStrength,
                Row(L.T("Repetir:"), _openConfirm),
            },
        };

        var perms = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        perms.Children.Add(new TextBlock { Text = L.T("Marque lo que quiere BLOQUEAR:"), Margin = new Thickness(0, 8, 0, 2) });
        foreach (var c in new[] { _print, _copy, _fill, _annotate, _modify, _assemble })
        {
            c.Margin = new Thickness(12, 2, 0, 0);
            perms.Children.Add(c);
        }
        // Poder comentar implica poder rellenar (así lo define el estándar PDF): bloquear rellenar bloquea comentar.
        _fill.Checked += (_, _) => _annotate.IsChecked = true;
        _annotate.Unchecked += (_, _) => _fill.IsChecked = false;

        var restrictPanel = new StackPanel
        {
            Margin = new Thickness(24, 0, 0, 0),
            Children =
            {
                Hint(L.T("La contraseña de permisos sirve para quitar estas restricciones más adelante. Acrobat, Edge y " +
                     "THOR PDF las respetan, pero algunos programas las ignoran: no son un candado como la de abrir.")),
                Row(L.T("Contraseña de permisos:"), _owner),
                _ownerStrength,
                Row(L.T("Repetir:"), _ownerConfirm),
                perms,
            },
        };

        void Sync()
        {
            openPanel.IsEnabled = _useOpen.IsChecked == true;
            restrictPanel.IsEnabled = _useRestrict.IsChecked == true;
        }
        _useOpen.Checked += (_, _) => Sync();
        _useOpen.Unchecked += (_, _) => Sync();
        _useRestrict.Checked += (_, _) => Sync();
        _useRestrict.Unchecked += (_, _) => Sync();
        Sync();

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = $"«{title}»", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) },
                _useOpen,
                openPanel,
                new Separator { Margin = new Thickness(0, 14, 0, 10) },
                _useRestrict,
                restrictPanel,
                new TextBlock
                {
                    Text = L.T("Cifrado AES-256. Guarde las contraseñas en un lugar seguro: si olvida la de abrir, no hay forma de " +
                           "recuperar el documento. El original no se modifica."),
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 480, Opacity = 0.75, Margin = new Thickness(0, 14, 0, 0),
                },
                _error,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0),
                    Children = { ok, cancel },
                },
            },
        };
        // La fortaleza se evalúa al salir de la caja (no en cada tecla, para no dejar en memoria una copia por cada
        // pulsación) y solo en memoria: la contraseña no se guarda ni se registra en ningún lado.
        _open.LostKeyboardFocus += (_, _) => ShowStrength(_openStrength, _open.Password);
        _owner.LostKeyboardFocus += (_, _) => ShowStrength(_ownerStrength, _owner.Password);
        Loaded += (_, _) => _open.Focus();
        // Al cerrar se vacían las cajas (la contraseña solo sigue en la solicitud que se envía al motor).
        Closed += (_, _) =>
        {
            foreach (var box in new[] { _open, _openConfirm, _owner, _ownerConfirm }) box.Clear();
        };
    }

    private static StackPanel Row(string label, Control input) => new()
    {
        Orientation = Orientation.Horizontal,
        Margin = new Thickness(0, 6, 0, 0),
        Children = { new TextBlock { Text = label, Width = 160, VerticalAlignment = VerticalAlignment.Center }, input },
    };

    private static TextBlock StrengthLabel() => new()
    {
        Margin = new Thickness(160, 2, 0, 0), FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 300,
        Text = L.F($"Recomendado: {PasswordStrength.RecommendedLength} caracteres o más, o una frase de 4 o 5 palabras."), Opacity = 0.7,
    };

    private static void ShowStrength(TextBlock label, string password)
    {
        var result = PasswordStrength.Evaluate(password);
        label.Opacity = 1;
        Brush? color = result.Level switch
        {
            PasswordLevel.Weak => ThemeBrushes.Danger,
            PasswordLevel.Acceptable => ThemeBrushes.Warning,
            PasswordLevel.Strong => ThemeBrushes.Success,
            _ => null,
        };
        label.Text = result.Level == PasswordLevel.Empty
            ? L.F($"Recomendado: {PasswordStrength.RecommendedLength} caracteres o más, o una frase de 4 o 5 palabras.")
            : result.Message;
        if (color is null) label.ClearValue(TextBlock.ForegroundProperty); // color del tema (claro u oscuro)
        else label.Foreground = color;
    }

    private static TextBlock Hint(string text) => new() { Text = text, Opacity = 0.7, FontSize = 12, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 456 };

    private void Accept()
    {
        _error.Text = "";
        bool useOpen = _useOpen.IsChecked == true, restrict = _useRestrict.IsChecked == true;
        if (!useOpen && !restrict) { _error.Text = L.T("Elija al menos una de las dos protecciones."); return; }
        string open = useOpen ? _open.Password : "";
        string owner = restrict ? _owner.Password : "";
        if (useOpen)
        {
            if (open.Length < 6) { _error.Text = L.T("Use al menos 6 caracteres en la contraseña para abrir."); return; }
            if (open != _openConfirm.Password) { _error.Text = L.T("Las contraseñas para abrir no coinciden."); return; }
        }
        if (restrict)
        {
            if (owner.Length < 6) { _error.Text = L.T("Use al menos 6 caracteres en la contraseña de permisos."); return; }
            if (owner != _ownerConfirm.Password) { _error.Text = L.T("Las contraseñas de permisos no coinciden."); return; }
            if (owner == open) { _error.Text = L.T("Use contraseñas distintas: con la de permisos se puede quitar toda la protección."); return; }
            if (new[] { _print, _copy, _fill, _annotate, _modify, _assemble }.All(c => c.IsChecked != true))
            {
                _error.Text = L.T("No marcó nada para bloquear: así el documento no tendría ninguna restricción.");
                return;
            }
        }
        // Contraseña débil: se avisa y se pide confirmación explícita (por defecto, No).
        var weak = new List<string>();
        if (useOpen && PasswordStrength.Evaluate(open).Level == PasswordLevel.Weak) weak.Add(L.T("la contraseña para abrir"));
        if (restrict && PasswordStrength.Evaluate(owner).Level == PasswordLevel.Weak) weak.Add(L.T("la contraseña de permisos"));
        if (weak.Count > 0 &&
            MessageBox.Show(this,
                L.F($"{char.ToUpperInvariant(weak[0][0])}{string.Join(" y ", weak)[1..]} {(weak.Count > 1 ? L.T("son débiles") : L.T("es débil"))}: " +
                $"alguien con el archivo podría adivinarla " +
                $"probando contraseñas en su propio computador, sin límite de intentos.\n\n" +
                $"Se recomienda una contraseña de {PasswordStrength.RecommendedLength} caracteres o más, o una frase de 4 o 5 palabras.\n\n" +
                $"¿Usar de todos modos la contraseña débil?"),
                L.T("Contraseña débil"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }
        // Sin restricciones se permite todo; la contraseña de permisos la genera el motor al azar.
        bool Allowed(CheckBox c) => !restrict || c.IsChecked != true;
        Result = new ProtectRequest(open, owner, Allowed(_print), Allowed(_copy), Allowed(_modify), Allowed(_annotate), Allowed(_assemble), Allowed(_fill));
        DialogResult = true;
    }

    public static ProtectRequest? Ask(Window owner, string title)
    {
        var dialog = new ProtectDialog(title) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }
}
