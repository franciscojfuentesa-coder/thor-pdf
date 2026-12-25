using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;

namespace ThorPdf.App;

/// <summary>Cambiar de lugar las pestañas (arrastrando, con el teclado o desde su menú) y volver a abrir las cerradas.</summary>
public partial class MainWindow
{
    // ---------------------------------------------------------------- Arrastrar

    private sealed class TabDrag(DocumentViewModel doc, ListBoxItem tab, Point start)
    {
        public DocumentViewModel Doc { get; } = doc;
        public ListBoxItem Tab { get; } = tab;
        public Point Start { get; } = start;
        public TranslateTransform Shift { get; } = new();

        /// <summary>Ya pasó el umbral: antes de eso es un clic con la mano temblorosa.</summary>
        public bool Moving { get; set; }
        public int Target { get; set; }

        /// <summary>Dónde empieza cada pestaña y cuánto mide.</summary>
        public (double Left, double Width)[] Places { get; set; } = [];
    }

    private TabDrag? _tabDrag;

    /// <summary>
    /// Después de que la lista eligió la pestaña. El mouse queda tomado por la pestaña y no por la lista: así pasar sobre las otras no las
    /// elige (cada una despertaría su motor).
    /// </summary>
    private void DocTabStrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 1 || OnButton(e.OriginalSource) || TabAt(e.OriginalSource) is not { } doc) return;
        // Con un párrafo a medio escribir no se toca nada: la pregunta por él puede estar abierta.
        if (doc != Current || ParagraphPending || _documents.Count < 2 || DocTabStrip.ItemContainerGenerator.ContainerFromItem(doc) is not ListBoxItem tab) return;
        _tabDrag = new TabDrag(doc, tab, e.GetPosition(DocTabStrip));
        Mouse.Capture(tab, CaptureMode.Element);
    }

    private void DocTabStrip_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_tabDrag is null) return;
        if (e.LeftButton != MouseButtonState.Pressed) CancelTabDrag();
        else MoveTabDrag(e.GetPosition(DocTabStrip));
    }

    /// <summary>La pestaña sigue al mouse y una marca muestra dónde quedaría. El orden recién cambia al soltar.</summary>
    internal void MoveTabDrag(Point at)
    {
        if (_tabDrag is not { } drag) return;
        double offset = at.X - drag.Start.X;
        int from = _documents.IndexOf(drag.Doc);
        if (from < 0)
        {
            CancelTabDrag(); // se cerró entretanto
            return;
        }
        if (!drag.Moving)
        {
            if (Math.Abs(offset) < SystemParameters.MinimumHorizontalDragDistance) return;
            drag.Places = [.. _documents.Select(d => DocTabStrip.ItemContainerGenerator.ContainerFromItem(d)).OfType<ListBoxItem>()
                .Select(t => (t.TranslatePoint(default, DocTabStrip).X, t.ActualWidth))];
            if (drag.Places.Length != _documents.Count) return;
            drag.Moving = true;
            drag.Tab.RenderTransform = drag.Shift;
            drag.Tab.Opacity = 0.75;
            Panel.SetZIndex(drag.Tab, 1);
        }
        if (drag.Places.Length != _documents.Count)
        {
            CancelTabDrag();
            return;
        }
        var (left, width) = drag.Places[from];
        offset = Math.Clamp(offset, -left, Math.Max(-left, drag.Places[^1].Left + drag.Places[^1].Width - left - width));
        drag.Shift.X = offset;
        drag.Target = DropIndex(drag.Places, from, offset);
        TabDropMark.Visibility = drag.Target == from ? Visibility.Collapsed : Visibility.Visible;
        if (drag.Target == from) return;
        var (x, w) = drag.Places[drag.Target];
        TabDropMark.Margin = TabDropMark.Margin with { Left = Math.Max(0, (drag.Target < from ? x : x + w) - TabDropMark.Width / 2) };
    }

    /// <summary>El lugar que le toca: pasa a otra cuando su borde cruza la mitad de ella, sin importar cuál es más ancha.</summary>
    internal static int DropIndex(IReadOnlyList<(double Left, double Width)> places, int from, double offset)
    {
        double left = places[from].Left + offset, right = left + places[from].Width;
        int target = from;
        while (offset < 0 && target > 0 && left < places[target - 1].Left + places[target - 1].Width / 2) target--;
        while (offset > 0 && target < places.Count - 1 && right > places[target + 1].Left + places[target + 1].Width / 2) target++;
        return target;
    }

    /// <summary>Al soltar, la pestaña queda en su lugar nuevo.</summary>
    /// <returns>Si se estaba arrastrando.</returns>
    internal bool EndTabDrag()
    {
        if (_tabDrag is not { } drag) return false;
        bool moving = drag.Moving;
        int target = drag.Target;
        CancelTabDrag();
        if (moving) MoveTab(drag.Doc, target);
        return moving;
    }

    /// <summary>Esc, o cualquier cosa que quite el mouse: todo queda como estaba.</summary>
    /// <returns>Si se estaba arrastrando.</returns>
    internal bool CancelTabDrag()
    {
        if (_tabDrag is not { } drag) return false;
        _tabDrag = null; // primero: soltar el mouse vuelve a llamar aquí
        drag.Tab.RenderTransform = Transform.Identity;
        drag.Tab.ClearValue(OpacityProperty);
        drag.Tab.ClearValue(Panel.ZIndexProperty);
        TabDropMark.Visibility = Visibility.Collapsed;
        if (Mouse.Captured == drag.Tab) Mouse.Capture(null);
        return drag.Moving;
    }

    private void DocTabStrip_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_tabDrag is { } drag && e.OriginalSource == drag.Tab) CancelTabDrag();
    }

    /// <summary>Solo cambia el orden: el documento elegido, su lugar de lectura, su zoom y sus cambios siguen igual, y nada se vuelve a abrir.</summary>
    internal void MoveTab(DocumentViewModel doc, int target)
    {
        int from = _documents.IndexOf(doc);
        if (from < 0 || target < 0 || target >= _documents.Count || target == from) return;
        _documents.Move(from, target);
        StatusText.Text = L.F($"{doc.Title}: pestaña {target + 1} de {_documents.Count}.");
    }

    private void MoveTab_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = Current is not null && _documents.Count > 1;

    private void MoveTabLeft_Executed(object sender, ExecutedRoutedEventArgs e) => MoveCurrentTab(-1);

    private void MoveTabRight_Executed(object sender, ExecutedRoutedEventArgs e) => MoveCurrentTab(1);

    private void MoveCurrentTab(int by)
    {
        if (Current is { } doc) MoveTab(doc, _documents.IndexOf(doc) + by);
    }

    private void TabMenuMoveLeft_Click(object sender, RoutedEventArgs e)
    {
        if (_menuDocument is { } doc) MoveTab(doc, _documents.IndexOf(doc) - 1);
    }

    private void TabMenuMoveRight_Click(object sender, RoutedEventArgs e)
    {
        if (_menuDocument is { } doc) MoveTab(doc, _documents.IndexOf(doc) + 1);
    }

    // ---------------------------------------------------------------- Volver a abrir

    private readonly ClosedTabs _closedTabs = new();

    /// <summary>Anota la pestaña que se cierra, si se recuerdan los recientes. Por dónde iba la lectura ya quedó en ellos.</summary>
    private void RememberClosed(DocumentViewModel doc)
    {
        if (_memoryTestRunning || !doc.IsLoaded || !RecentFiles.All.Any(r => string.Equals(r.Path, doc.FilePath, StringComparison.OrdinalIgnoreCase))) return;
        _closedTabs.Add(doc.FilePath, _documents.IndexOf(doc));
    }

    private void ReopenTab_CanExecute(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _closedTabs.Count > 0;

    private async void ReopenTab_Executed(object sender, ExecutedRoutedEventArgs e) => await ReopenTabAsync();

    private async void TabMenuReopen_Click(object sender, RoutedEventArgs e) => await ReopenTabAsync();

    /// <summary>
    /// Abre otra vez la última pestaña cerrada, desde su archivo: lo que se haya descartado al cerrar no vuelve, y uno con contraseña la pide
    /// de nuevo.
    /// </summary>
    internal async Task ReopenTabAsync()
    {
        if (_closedTabs.Take(path => _documents.Any(d => string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase))) is not { } last)
        {
            StatusText.Text = L.T("No hay pestañas cerradas para volver a abrir.");
            return;
        }
        // Una unidad de red apagada puede tardar en contestar.
        if (!await Task.Run(() => File.Exists(last.Path)))
        {
            StatusText.Text = L.F($"«{Path.GetFileName(last.Path)}» ya no está en su carpeta: se movió, se eliminó o su unidad no está conectada.");
            return;
        }
        await OpenFileAsync(last.Path, last.Index);
    }
}

/// <summary>
/// Las últimas pestañas cerradas: solo la ruta y el lugar que ocupaban, y solo en memoria mientras THOR está abierto. Con «Recordar los PDF que
/// abro» apagado no se anota ninguna.
/// </summary>
internal sealed class ClosedTabs
{
    internal const int Max = 10;
    private readonly List<(string Path, int Index)> _items = [];

    public int Count => _items.Count;

    public void Add(string path, int index)
    {
        _items.RemoveAll(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
        _items.Add((path, index));
        if (_items.Count > Max) _items.RemoveAt(0);
    }

    /// <summary>La última que no esté abierta otra vez.</summary>
    public (string Path, int Index)? Take(Func<string, bool> isOpen)
    {
        while (_items.Count > 0)
        {
            var last = _items[^1];
            _items.RemoveAt(_items.Count - 1);
            if (!isOpen(last.Path)) return last;
        }
        return null;
    }

    public void KeepOnly(IReadOnlyCollection<string> paths) => _items.RemoveAll(i => !paths.Contains(i.Path, StringComparer.OrdinalIgnoreCase));
}
