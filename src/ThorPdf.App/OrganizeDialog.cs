using System.Windows;
using System.Windows.Controls;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pages;

namespace ThorPdf.App;

public enum OrganizeOperation
{
    Extract,
    Delete,
    Rotate,
    Split,
}

/// <summary>Lo que el usuario eligió. Indices: páginas desde 0, en el orden escrito.</summary>
public sealed record OrganizeChoice(OrganizeOperation Operation, int[] Indices, int QuarterTurns, SplitChoice? Split = null);

/// <summary>Cómo dividir: en partes ya conocidas (por cantidad de páginas o por marcadores) o que no pasen de un tamaño.</summary>
public sealed record SplitChoice(IReadOnlyList<SplitPart> Parts, long MaxBytes = 0);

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
    private readonly ComboBox _parity = PageParityBox.Create();
    private readonly RadioButton _byPages = new() { Content = L.T("Cada cierta cantidad de páginas:"), GroupName = "split", IsChecked = true };
    private readonly RadioButton _bySize = new() { Content = L.T("Archivos que no pasen de:"), GroupName = "split" };
    private readonly RadioButton _byOutline = new() { Content = L.T("Según el índice (marcadores):"), GroupName = "split" };
    private readonly TextBox _every = new() { MinWidth = 60, Text = "1" };
    private readonly TextBox _megabytes = new() { MinWidth = 60, Text = "10" };
    private readonly ComboBox _level = new() { MinWidth = 220 };
    private readonly TextBlock _splitResult = new() { Opacity = 0.85, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };
    private readonly IReadOnlyList<OutlineItem> _outline;
    private readonly int[] _levels;
    private readonly TextBlock _error = new() { Foreground = ThemeBrushes.Danger, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };
    private readonly StackPanel _rangeRow;
    private readonly StackPanel _turnsRow;
    private readonly StackPanel _splitRows;

    public OrganizeChoice? Choice { get; private set; }

    internal OrganizeDialog(string title, int pageCount, int currentPage, OrganizeOperation initial, IReadOnlyList<OutlineItem> outline)
    {
        _pageCount = pageCount;
        _outline = outline;
        _levels = SplitPlan.Levels(outline, pageCount);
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

        System.Windows.Automation.AutomationProperties.SetName(_parity, L.T("Pares o impares"));
        System.Windows.Automation.AutomationProperties.SetName(_megabytes, L.T("Tamaño máximo de cada archivo, en MB"));
        System.Windows.Automation.AutomationProperties.SetName(_level, L.T("Nivel del índice"));

        _rangeRow = Row(L.T("Páginas:"), _range, L.F($"Ejemplos: 1-3, 5, 8-  ·  «todas»  ·  el documento tiene {pageCount}."));
        _turnsRow = Row(L.T("Giro:"), _turns, null);
        _rangeRow.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0),
            Children = { new TextBlock { Text = L.T("Incluir:"), MinWidth = 140, VerticalAlignment = VerticalAlignment.Center }, _parity },
        });

        foreach (int level in _levels)
        {
            int parts = SplitPlan.ByOutline(outline, level, pageCount, "").Count;
            _level.Items.Add(level == _levels[0] ? L.F($"Solo los principales ({parts} archivos)") : L.F($"Hasta el nivel {level + 1} ({parts} archivos)"));
        }
        if (_levels.Length == 0) _level.Items.Add(L.T("Este documento no tiene índice"));
        _level.SelectedIndex = 0;
        _byOutline.IsEnabled = _level.IsEnabled = _levels.Length > 0;
        _splitRows = new StackPanel
        {
            Margin = new Thickness(0, 8, 0, 0),
            Children = { SplitRow(_byPages, _every, L.T("páginas")), SplitRow(_bySize, _megabytes, "MB"), SplitRow(_byOutline, _level, ""), _splitResult },
        };
        _every.GotKeyboardFocus += (_, _) => _byPages.IsChecked = true;
        _megabytes.GotKeyboardFocus += (_, _) => _bySize.IsChecked = true;
        _level.DropDownOpened += (_, _) => _byOutline.IsChecked = true;
        _every.TextChanged += (_, _) => UpdateSplit();
        _megabytes.TextChanged += (_, _) => UpdateSplit();
        _level.SelectionChanged += (_, _) => UpdateSplit();
        foreach (var rb in new[] { _byPages, _bySize, _byOutline }) rb.Checked += (_, _) => UpdateSplit();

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
                _rangeRow, _turnsRow, _splitRows,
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
        Loaded += (_, _) =>
        {
            var first = _split.IsChecked == true ? _every : _range;
            first.Focus();
            first.SelectAll();
        };
    }

    private static StackPanel SplitRow(RadioButton choice, FrameworkElement input, string unit)
    {
        choice.MinWidth = 230;
        choice.VerticalAlignment = VerticalAlignment.Center;
        return new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0),
            Children = { choice, input, new TextBlock { Text = unit, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } },
        };
    }

    /// <summary>La división pedida, o null con el motivo por el que no sirve.</summary>
    private SplitChoice? ReadSplit(out string error)
    {
        error = "";
        if (_bySize.IsChecked == true)
        {
            if (PageDialogParts.TryNumber(_megabytes.Text, out double mb) && mb is >= 0.1 and <= 2000) return new SplitChoice([], (long)(mb * 1024 * 1024));
            error = L.T("Escriba un tamaño entre 0,1 y 2000 MB.");
            return null;
        }
        if (_byOutline.IsChecked == true)
        {
            var parts = _levels.Length == 0 ? [] : SplitPlan.ByOutline(_outline, _levels[Math.Max(0, _level.SelectedIndex)], _pageCount, L.T("Comienzo"));
            if (parts.Count > 1) return new SplitChoice(parts);
            error = L.T("Con ese nivel quedaría un solo archivo. Elija otro.");
            return null;
        }
        if (int.TryParse(_every.Text.Trim(), out int every) && every >= 1 && every < _pageCount) return new SplitChoice(SplitPlan.Every(_pageCount, every));
        error = _pageCount < 2 ? L.T("El documento tiene una sola página: no hay nada que dividir.") : L.F($"Escriba un número entre 1 y {_pageCount - 1}.");
        return null;
    }

    private void UpdateSplit()
    {
        if (_splitRows is null) return;
        var split = ReadSplit(out _);
        _splitResult.Text = split is null ? "" : split.MaxBytes > 0
            ? L.T("Cada archivo se genera y se mide de verdad. Si una sola página ya pesa más, quedará sola y se avisará cuál es.")
            : L.F($"Se crearán {split.Parts.Count} archivos.");
        _error.Text = "";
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
        _splitRows.Visibility = _split.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _error.Text = "";
        UpdateSplit();
    }

    internal void Accept()
    {
        _error.Text = "";
        if (_split.IsChecked == true)
        {
            if (ReadSplit(out string problem) is not { } split)
            {
                _error.Text = problem;
                return;
            }
            Done(new OrganizeChoice(OrganizeOperation.Split, [], 0, split));
            return;
        }

        if (!PageRanges.TryParse(_range.Text, _pageCount, PageParityBox.Read(_parity), out int[] indices, out string error))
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
            Done(new OrganizeChoice(OrganizeOperation.Delete, indices, 0));
        }
        else if (_rotate.IsChecked == true)
        {
            int turns = _turns.SelectedIndex switch { 1 => 3, 2 => 2, _ => 1 };
            Done(new OrganizeChoice(OrganizeOperation.Rotate, indices, turns));
        }
        else
        {
            Done(new OrganizeChoice(OrganizeOperation.Extract, indices, 0));
        }
    }

    private void Done(OrganizeChoice choice)
    {
        Choice = choice;
        if (IsVisible) DialogResult = true;
    }

    public static OrganizeChoice? Ask(Window owner, string title, int pageCount, int currentPage, OrganizeOperation initial, IReadOnlyList<OutlineItem> outline)
    {
        var dialog = new OrganizeDialog(title, pageCount, currentPage, initial, outline) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Choice : null;
    }
}
