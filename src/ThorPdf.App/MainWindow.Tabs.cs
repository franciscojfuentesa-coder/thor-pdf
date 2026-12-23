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

    private void DocTabStrip_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle) _middlePressed = TabAt(e.OriginalSource);
        // El menú contextual no cambia de documento: abrirlo no debe despertar el motor de una pestaña en reposo.
        if (e.ChangedButton is MouseButton.Middle or MouseButton.Right) e.Handled = true;
    }

    private void DocTabStrip_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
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

    /// <summary>Un párrafo a medio escribir también es un cambio: se ofrece aplicarlo antes de cerrar.</summary>
    /// <returns>Falso si se prefirió seguir editando.</returns>
    private async Task<bool> FinishParagraphAsync(DocumentViewModel doc)
    {
        if (_textDoc != doc || _editingBlock is not { } block || block.EditText.TrimEnd() == (block.IsNew ? "" : block.Info.Text)) return true;
        Tabs.SelectedItem = doc;
        var answer = MessageBox.Show(this, L.T("¿Aplicar los cambios del párrafo que está editando?"), L.T("Editar texto"),
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
        if (answer == MessageBoxResult.Cancel) return false;
        if (answer == MessageBoxResult.Yes)
        {
            await ApplyTextEditAsync();
            if (_editingBlock is not null) return false; // no se pudo aplicar: el aviso ya lo explicó
        }
        return true;
    }
}

/// <summary>
/// Reparte el ancho de la barra de título entre las pestañas: cada una mide lo que necesita su nombre y, si no caben, se
/// acortan primero las más largas.
/// </summary>
public sealed class TabStripPanel : Panel
{
    private const double Smallest = 120, Largest = 420, Compact = 104;

    protected override Size MeasureOverride(Size availableSize)
    {
        var natural = new double[InternalChildren.Count];
        for (int i = 0; i < natural.Length; i++)
        {
            Ui.SetIsCompact(InternalChildren[i], false);
            InternalChildren[i].Measure(new Size(double.PositiveInfinity, availableSize.Height));
            natural[i] = Math.Clamp(InternalChildren[i].DesiredSize.Width, Smallest, Largest);
        }
        double[] widths = Share(natural, availableSize.Width);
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
    internal static double[] Share(IReadOnlyList<double> natural, double available)
    {
        if (double.IsInfinity(available) || natural.Sum() <= available) return [.. natural];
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
