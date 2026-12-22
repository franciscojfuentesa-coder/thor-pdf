using System.Windows;
using System.Windows.Controls;
using ThorPdf.Core;

namespace ThorPdf.App;

public enum OrganizeOperation
{
    Extract,
    Delete,
    Rotate,
    Split,
}

/// <summary>Lo que el usuario eligió. Indices: páginas desde 0, en el orden escrito.</summary>
public sealed record OrganizeChoice(OrganizeOperation Operation, int[] Indices, int QuarterTurns, int SplitEvery);

/// <summary>
/// Ventana «Organizar páginas»: extraer, eliminar, girar o dividir. Nunca modifica el original:
/// el resultado siempre se guarda como un archivo nuevo que el usuario elige.
/// </summary>
public sealed class OrganizeDialog : Window
{
    private readonly int _pageCount;
    private readonly RadioButton _extract = new() { Content = L.T("_Extraer páginas a un archivo nuevo (también sirve para reordenar: 3, 1, 2, 4-)") };
    private readonly RadioButton _delete = new() { Content = L.T("E_liminar páginas (se guarda una copia sin ellas)") };
    private readonly RadioButton _rotate = new() { Content = L.T("_Girar páginas de forma permanente") };
    private readonly RadioButton _split = new() { Content = L.T("_Dividir el documento en varios archivos") };
    private readonly TextBox _range = new() { MinWidth = 220 };
    private readonly ComboBox _turns = new() { MinWidth = 220 };
    private readonly TextBox _every = new() { MinWidth = 60, Text = "1" };
    private readonly TextBlock _error = new() { Foreground = ThemeBrushes.Danger, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };
    private readonly StackPanel _rangeRow;
    private readonly StackPanel _turnsRow;
    private readonly StackPanel _everyRow;

    public OrganizeChoice? Choice { get; private set; }

    private OrganizeDialog(string title, int pageCount, int currentPage, OrganizeOperation initial)
    {
        _pageCount = pageCount;
        Title = L.T("Organizar páginas");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _range.Text = currentPage.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _turns.Items.Add(L.T("90° a la derecha"));
        _turns.Items.Add(L.T("90° a la izquierda"));
        _turns.Items.Add("180°");
        _turns.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(_range, L.T("Páginas"));
        System.Windows.Automation.AutomationProperties.SetName(_turns, L.T("Giro"));
        System.Windows.Automation.AutomationProperties.SetName(_every, L.T("Páginas por archivo"));

        _rangeRow = Row(L.T("Páginas:"), _range, L.F($"Ejemplos: 1-3, 5, 8-  ·  «todas»  ·  el documento tiene {pageCount}."));
        _turnsRow = Row(L.T("Giro:"), _turns, null);
        _everyRow = Row(L.T("Páginas por archivo:"), _every, null);

        foreach (var rb in new[] { _extract, _delete, _rotate, _split })
        {
            rb.GroupName = "op";
            rb.Margin = new Thickness(0, 4, 0, 0);
            rb.Checked += (_, _) => UpdateRows();
        }
        (initial switch
        {
            OrganizeOperation.Delete => _delete,
            OrganizeOperation.Rotate => _rotate,
            OrganizeOperation.Split => _split,
            _ => _extract,
        }).IsChecked = true;

        var ok = new Button { Content = L.T("Continuar…"), IsDefault = true, MinWidth = 100, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = L.T("Cancelar"), IsCancel = true, MinWidth = 88 };
        ok.Click += (_, _) => Accept();

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = L.F($"«{title}» · {pageCount} páginas"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) },
                _extract, _delete, _rotate, _split,
                _rangeRow, _turnsRow, _everyRow,
                new TextBlock
                {
                    Text = L.T("El original no se modifica: el resultado se guarda como un archivo nuevo. " +
                           "El índice y los datos del documento se conservan; la contraseña y los formularios rellenables, no."),
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Opacity = 0.75, Margin = new Thickness(0, 14, 0, 0),
                },
                _error,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 16, 0, 0),
                    Children = { ok, cancel },
                },
            },
        };
        UpdateRows();
        Loaded += (_, _) => { _range.Focus(); _range.SelectAll(); };
    }

    private static StackPanel Row(string label, FrameworkElement input, string? hint)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(new TextBlock { Text = label, MinWidth = 140, VerticalAlignment = VerticalAlignment.Center });
        line.Children.Add(input);
        panel.Children.Add(line);
        if (hint is not null) panel.Children.Add(new TextBlock { Text = hint, Opacity = 0.7, Margin = new Thickness(140, 2, 0, 0) });
        return panel;
    }

    private void UpdateRows()
    {
        if (_rangeRow is null) return;
        _rangeRow.Visibility = _split.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        _turnsRow.Visibility = _rotate.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _everyRow.Visibility = _split.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _error.Text = "";
    }

    private void Accept()
    {
        _error.Text = "";
        if (_split.IsChecked == true)
        {
            if (!int.TryParse(_every.Text.Trim(), out int every) || every < 1 || every >= _pageCount)
            {
                _error.Text = L.F($"Escriba un número entre 1 y {_pageCount - 1}.");
                return;
            }
            Choice = new OrganizeChoice(OrganizeOperation.Split, [], 0, every);
            DialogResult = true;
            return;
        }

        if (!PageRanges.TryParse(_range.Text, _pageCount, out int[] indices, out string error))
        {
            _error.Text = error;
            return;
        }

        if (_delete.IsChecked == true)
        {
            if (indices.Length >= _pageCount)
            {
                _error.Text = L.T("No se pueden eliminar todas las páginas.");
                return;
            }
            Choice = new OrganizeChoice(OrganizeOperation.Delete, indices, 0, 0);
        }
        else if (_rotate.IsChecked == true)
        {
            int turns = _turns.SelectedIndex switch { 1 => 3, 2 => 2, _ => 1 };
            Choice = new OrganizeChoice(OrganizeOperation.Rotate, indices, turns, 0);
        }
        else
        {
            Choice = new OrganizeChoice(OrganizeOperation.Extract, indices, 0, 0);
        }
        DialogResult = true;
    }

    public static OrganizeChoice? Ask(Window owner, string title, int pageCount, int currentPage, OrganizeOperation initial = OrganizeOperation.Extract)
    {
        var dialog = new OrganizeDialog(title, pageCount, currentPage, initial) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Choice : null;
    }
}
