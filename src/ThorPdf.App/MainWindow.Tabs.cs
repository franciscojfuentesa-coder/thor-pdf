using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ThorPdf.App.ViewModels;

namespace ThorPdf.App;

/// <summary>Pestañas de documentos: cerrar con el botón central, menú contextual y cierre de varias a la vez.</summary>
public partial class MainWindow
{
    private DocumentViewModel? _middlePressed;
    private DocumentViewModel? _menuDocument;
    private bool _closingSeveral;

    /// <summary>Pregunta antes de cerrar con cambios sin guardar (las pruebas la reemplazan).</summary>
    internal Func<DocumentViewModel, MessageBoxResult>? AskBeforeClosing { get; set; }

    private static DocumentViewModel? TabAt(object source)
    {
        for (var d = source as DependencyObject; d is not null and not ListBox; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is ListBoxItem { DataContext: DocumentViewModel doc }) return doc;
        }
        return null;
    }

    /// <summary>La «×» de la pestaña: cierra, no cambia de documento.</summary>
    private static bool OnButton(object source)
    {
        for (var d = source as DependencyObject; d is not null and not ListBoxItem; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is System.Windows.Controls.Primitives.ButtonBase) return true;
        }
        return false;
    }

    private void DocTabStrip_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        CancelTabDrag();
        if (e.ChangedButton == MouseButton.Middle) _middlePressed = TabAt(e.OriginalSource);
        // Con un párrafo a medio escribir se pregunta antes de cambiar de pestaña: así el cuadro ni se toca.
        if (e.ChangedButton == MouseButton.Left && ParagraphPending && TabAt(e.OriginalSource) is { } tab && tab != Current && !OnButton(e.OriginalSource))
        {
            e.Handled = true;
            LeaveParagraphFor(tab);
        }
        // El menú contextual no cambia de documento: abrirlo no debe despertar el motor de una pestaña en reposo.
        if (e.ChangedButton is MouseButton.Middle or MouseButton.Right) e.Handled = true;
    }

    /// <summary>Las flechas en la barra de pestañas cambian de documento: con un párrafo a medio escribir, también se pregunta antes.</summary>
    private void DocTabStrip_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!ParagraphPending || Current is not { } doc) return;
        int index = _documents.IndexOf(doc), next = e.Key switch
        {
            Key.Left or Key.Up => Math.Max(0, index - 1),
            Key.Right or Key.Down => Math.Min(_documents.Count - 1, index + 1),
            Key.Home or Key.PageUp => 0,
            Key.End or Key.PageDown => _documents.Count - 1,
            _ => index,
        };
        if (next == index) return;
        e.Handled = true;
        LeaveParagraphFor(_documents[next]);
    }

    private void DocTabStrip_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && EndTabDrag()) e.Handled = true;
        if (e.ChangedButton != MouseButton.Middle) return;
        var pressed = _middlePressed;
        _middlePressed = null;
        if (pressed is null || TabAt(e.OriginalSource) != pressed) return;
        e.Handled = true;
        _ = CloseDocumentAsync(pressed);
    }

    private void DocTabStrip_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        _menuDocument = TabAt(e.OriginalSource);
        if (_menuDocument is null)
        {
            e.Handled = true;
            return;
        }
        TabMenuCloseOthers.IsEnabled = _documents.Count > 1;
        int at = _documents.IndexOf(_menuDocument);
        TabMenuLeft.IsEnabled = at > 0;
        TabMenuRight.IsEnabled = at < _documents.Count - 1;
        TabMenuReopen.IsEnabled = _closedTabs.Count > 0;
    }

    private void TabMenuClose_Click(object sender, RoutedEventArgs e)
    {
        if (_menuDocument is { } doc) _ = CloseDocumentAsync(doc);
    }

    private void TabMenuCloseOthers_Click(object sender, RoutedEventArgs e)
    {
        if (_menuDocument is { } doc) _ = CloseSeveralAsync(keep: doc);
    }

    private void TabMenuCloseAll_Click(object sender, RoutedEventArgs e) => _ = CloseSeveralAsync(keep: null);

    private void TabMenuCopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (_menuDocument?.FilePath is not { } path) return;
        try
        {
            Clipboard.SetText(path);
            StatusText.Text = L.T("Ruta del archivo copiada.");
        }
        catch (ExternalException)
        {
            StatusText.Text = L.T("Otro programa está usando el portapapeles. Inténtelo de nuevo.");
        }
    }

    private void TabMenuReveal_Click(object sender, RoutedEventArgs e)
    {
        if (_menuDocument?.FilePath is { } path) RevealInExplorer(path);
    }

    /// <summary>
    /// Cierra todas las pestañas, o todas menos una. Cada documento con cambios pregunta por separado y «Cancelar» detiene el
    /// resto. La que se está mirando va al final: así WPF no elige (ni despierta) otra tras cada cierre.
    /// </summary>
    internal async Task CloseSeveralAsync(DocumentViewModel? keep)
    {
        if (_closingSeveral) return;
        _closingSeveral = true;
        try
        {
            // Con un párrafo a medio escribir se empieza por su documento: si se cancela, no se cerró ni cambió nada.
            if (ParagraphPending && _textDoc is { } editing && editing != keep && !await CloseDocumentAsync(editing)) return;
            if (keep is not null) Tabs.SelectedItem = keep;
            foreach (var doc in _documents.Where(d => d != keep).OrderBy(d => d == Current).ToList())
            {
                if (_documents.Contains(doc) && !await CloseDocumentAsync(doc)) return;
            }
        }
        finally
        {
            _closingSeveral = false;
        }
    }
}

/// <summary>
/// Reparte el ancho de la barra de título entre las pestañas: cada una mide lo que necesita su nombre y, si no caben, se
/// acortan primero las más largas. La elegida conserva más lugar que las demás.
/// </summary>
public sealed class TabStripPanel : Panel
{
    private const double Smallest = 120, Largest = 420, Compact = 104;

    public TabStripPanel()
    {
        AddHandler(System.Windows.Controls.Primitives.Selector.SelectedEvent, new RoutedEventHandler((_, _) => InvalidateMeasure()));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var natural = new double[InternalChildren.Count];
        int selected = -1;
        for (int i = 0; i < natural.Length; i++)
        {
            Ui.SetIsCompact(InternalChildren[i], false);
            InternalChildren[i].Measure(new Size(double.PositiveInfinity, availableSize.Height));
            // Un poco más de lo justo: con el ancho exacto, el redondeo basta para que WPF recorte el nombre.
            natural[i] = Math.Clamp(Math.Ceiling(InternalChildren[i].DesiredSize.Width) + 2, Smallest, Largest);
            if (InternalChildren[i] is ListBoxItem { IsSelected: true }) selected = i;
        }
        double[] widths = Share(natural, availableSize.Width, selected);
        double height = 0;
        for (int i = 0; i < widths.Length; i++)
        {
            Ui.SetIsCompact(InternalChildren[i], widths[i] < Compact);
            InternalChildren[i].Measure(new Size(widths[i], availableSize.Height));
            height = Math.Max(height, InternalChildren[i].DesiredSize.Height);
        }
        _widths = widths;
        return new Size(widths.Sum(), height);
    }

    private double[] _widths = [];

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        for (int i = 0; i < InternalChildren.Count && i < _widths.Length; i++)
        {
            InternalChildren[i].Arrange(new Rect(x, 0, _widths[i], finalSize.Height));
            x += _widths[i];
        }
        return finalSize;
    }

    /// <summary>El mayor ancho común que hace caber todo: quien pide menos se queda con lo suyo.</summary>
    internal static double[] Share(IReadOnlyList<double> natural, double available, int selected = -1)
    {
        if (double.IsInfinity(available) || natural.Sum() <= available) return [.. natural];
        if (selected >= 0 && natural.Count > 1)
        {
            // La elegida, hasta 200 (o un tercio de la barra); el resto se reparte lo que queda si no le tocaba más.
            double active = Math.Min(natural[selected], Math.Min(200, available / 3));
            if (Share(natural, available)[selected] < active)
            {
                var others = Share([.. natural.Where((_, i) => i != selected)], available - active).ToList();
                others.Insert(selected, active);
                return [.. others];
            }
        }
        double left = Math.Max(0, available), cap = 0;
        int pending = natural.Count;
        foreach (double width in natural.Order())
        {
            cap = left / pending;
            if (width > cap) break;
            left -= width;
            pending--;
        }
        return [.. natural.Select(w => Math.Min(w, cap))];
    }
}
