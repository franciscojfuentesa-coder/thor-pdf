using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pages;

namespace ThorPdf.App;

/// <summary>Lo que la ventana de organizar le pide a la principal: archivos, otras pestañas, preguntas y guardar.</summary>
internal sealed record OrganizerActions(
    Func<Window, PagePick[], Task<bool>> Save,
    Func<Window, Task<(SourceInfo Info, string Name)?>> FromFile,
    Func<Window, Task<(SourceInfo Info, string Name)?>> FromTab,
    Func<Window, PagePick[], Task<bool>> Copy,
    Func<Window, Task<(SourceInfo Info, string Name)?>> Paste,
    Func<string?> Copied)
{
    /// <summary>Preguntas de esta ventana (las pruebas las reemplazan).</summary>
    public Func<Window, OrganizerItem, bool, BlankPageChoice?> AskBlank { get; init; } = BlankPageDialog.Ask;
    public Func<Window, IReadOnlyList<OrganizerItem>, PageShape?[]?> AskShape { get; init; } = PageShapeDialog.Ask;
}

/// <summary>
/// Vista de miniaturas para reorganizar: arrastrar para mover, selección múltiple con Ctrl o Mayús, girar, eliminar, duplicar, recortar,
/// insertar páginas en blanco o de otros PDF, copiarlas a otra pestaña y deshacer. Al guardar se genera un archivo nuevo; el documento abierto
/// no cambia.
/// </summary>
public sealed class OrganizerWindow : Window
{
    private const string DragFormat = "ThorPdf.OrganizerItems";

    private readonly DocumentViewModel _doc;
    private readonly OrganizerActions _actions;
    private readonly ObservableCollection<OrganizerItem> _items = [];
    private readonly Stack<ItemState[]> _undo = new(), _redo = new();
    private readonly ListBox _list;
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Rectangle _marker = new() { Width = 3, Fill = SystemColors.HighlightBrush, Visibility = Visibility.Collapsed };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private readonly CancellationTokenSource _closing = new();
    private Point _dragStart;
    private OrganizerItem? _pressedItem;
    private bool _deferSingleSelect;
    private bool _busy;

    /// <summary>El avance al guardar.</summary>
    internal WorkIndicator Work { get; } = new();
    private bool _choosing;
    private readonly MenuItem _paste;

    /// <summary>Cómo estaba una página al anotar un paso: con esto, deshacer devuelve también lo que estaba elegido.</summary>
    private readonly record struct ItemState(OrganizerItem Item, int Turns, PageShape? Shape, bool Selected);

    internal OrganizerWindow(DocumentViewModel doc, OrganizerActions actions)
    {
        _doc = doc;
        _actions = actions;
        Title = L.F($"Organizar páginas — {doc.Title}");
        Width = 980;
        Height = 700;
        MinWidth = 600;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        int viewTurns = ((doc.Rotation % 4) + 4) % 4;
        foreach (var p in doc.Pages)
        {
            _items.Add(new OrganizerItem(0, p.Index, doc.Title, p.WidthPt, p.HeightPt, viewTurns));
        }
        Renumber();

        _list = new ListBox
        {
            ItemsSource = _items,
            SelectionMode = SelectionMode.Extended,
            AllowDrop = true,
            BorderThickness = new Thickness(0),
            ItemTemplate = (DataTemplate)XamlReader.Parse(ItemTemplateXaml),
            ItemsPanel = (ItemsPanelTemplate)XamlReader.Parse(PanelXaml),
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        System.Windows.Automation.AutomationProperties.SetName(_list, L.T("Páginas del documento nuevo"));
        // Se basa en el estilo vigente (tema Fluent) y solo añade el nombre accesible y los márgenes.
        var containerStyle = new Style(typeof(ListBoxItem), _list.TryFindResource(typeof(ListBoxItem)) as Style);
        containerStyle.Setters.Add(new Setter(System.Windows.Automation.AutomationProperties.NameProperty, new System.Windows.Data.Binding(nameof(OrganizerItem.AccessibleName))));
        containerStyle.Setters.Add(new Setter(MarginProperty, new Thickness(4)));
        containerStyle.Setters.Add(new Setter(PaddingProperty, new Thickness(6)));
        _list.ItemContainerStyle = containerStyle;
        _list.PreviewMouseLeftButtonDown += List_PreviewMouseLeftButtonDown;
        _list.PreviewMouseLeftButtonUp += List_PreviewMouseLeftButtonUp;
        _list.PreviewMouseMove += List_PreviewMouseMove;
        _list.DragOver += List_DragOver;
        _list.DragLeave += (_, _) => _marker.Visibility = Visibility.Collapsed;
        _list.Drop += List_Drop;
        _list.SelectionChanged += (_, _) =>
        {
            if (!_choosing) UpdateStatus();
        };
        _overlay.Children.Add(_marker);

        var toolbar = new ToolBar();
        toolbar.Items.Add(ToolButton("\uE7AD", L.T("Girar a la izquierda (Ctrl+L)"), (_, _) => RotateSelected(-1), mirror: true));
        toolbar.Items.Add(ToolButton("\uE7AD", L.T("Girar a la derecha (Ctrl+R)"), (_, _) => RotateSelected(1)));
        toolbar.Items.Add(ToolButton("\uE7A8", L.T("Recortar o cambiar el tamaño de las páginas elegidas"), (_, _) => ShapeSelected()));
        toolbar.Items.Add(ToolButton("\uE8C8", L.T("Duplicar las páginas elegidas (Ctrl+D)"), (_, _) => DuplicateSelected()));
        toolbar.Items.Add(ToolButton("\uE74D", L.T("Eliminar las páginas elegidas (Supr)"), (_, _) => DeleteSelected()));
        toolbar.Items.Add(new Separator());
        toolbar.Items.Add(ToolButton("\uE76B", L.T("Mover a la izquierda (Ctrl+←)"), (_, _) => MoveSelectedBy(-1)));
        toolbar.Items.Add(ToolButton("\uE76C", L.T("Mover a la derecha (Ctrl+→)"), (_, _) => MoveSelectedBy(1)));
        toolbar.Items.Add(new Separator());
        _paste = MenuItem(L.T("Páginas _copiadas"), "Ctrl+V", async () => await InsertAsync(_actions.Paste));
        toolbar.Items.Add(MenuButton(L.T("Insertar"), L.T("Agrega páginas después de las elegidas (o al final)"),
        [
            MenuItem(L.T("Página en _blanco…"), "", InsertBlank),
            MenuItem(L.T("De un _archivo…"), "", async () => await InsertAsync(_actions.FromFile)),
            MenuItem(L.T("De otra _pestaña…"), "", async () => await InsertAsync(_actions.FromTab)),
            _paste,
        ]));
        toolbar.Items.Add(ToolButton("\uF413", L.T("Copiar las páginas elegidas, para pegarlas en otro documento (Ctrl+C)"), async (_, _) => await CopyAsync()));
        toolbar.Items.Add(new Separator());
        toolbar.Items.Add(ToolButton("\uE7A7", L.T("Deshacer (Ctrl+Z)"), (_, _) => Undo()));
        toolbar.Items.Add(ToolButton("\uE7A6", L.T("Rehacer (Ctrl+Y)"), (_, _) => Redo()));
        toolbar.Items.Add(new Separator());
        toolbar.Items.Add(MenuButton(L.T("Elegir"), L.T("Elige varias páginas a la vez, según el orden que se ve"),
        [
            MenuItem(L.T("_Todas"), L.T("Ctrl+A"), () => _list.SelectAll()),
            MenuItem(L.T("_Impares"), "", () => Choose(i => i.Position % 2 == 1)),
            MenuItem(L.T("_Pares"), "", () => Choose(i => i.Position % 2 == 0)),
            MenuItem(L.T("In_vertir la selección"), "", () => { var was = SelectedSet(); Choose(i => !was.Contains(i)); }),
        ]));

        var saveButton = new Button { Content = L.T("Guardar como…"), IsDefault = false, MinWidth = 120, Margin = new Thickness(0, 0, 8, 0) };
        saveButton.Click += async (_, _) => await SaveAsync();
        var close = new Button { Content = L.T("Cerrar"), IsCancel = true, MinWidth = 90 };
        close.Click += (_, _) => Close();

        var hint = new TextBlock
        {
            Text = L.T("Arrastre las miniaturas para cambiar el orden. Ctrl o Mayús + clic para elegir varias. " +
                   "El documento abierto no cambia: al guardar se crea un archivo nuevo."),
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
            Margin = new Thickness(12, 6, 12, 6),
        };

        var bottom = new DockPanel { Margin = new Thickness(12, 8, 12, 12), LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { saveButton, close } };
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(new Grid { Children = { _status, Work } });
        Work.Margin = _status.Margin;
        Work.IsVisibleChanged += (_, _) => _status.Visibility = Work.IsVisible ? Visibility.Hidden : Visibility.Visible;
        Closing += (_, e) => e.Cancel |= Work.IsRunning;

        var center = new Grid();
        center.Children.Add(_list);
        center.Children.Add(_overlay);

        var root = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(hint, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(toolbar);
        root.Children.Add(hint);
        root.Children.Add(bottom);
        root.Children.Add(center);
        Content = root;

        PreviewKeyDown += Window_PreviewKeyDown;
        Loaded += (_, _) =>
        {
            UpdateStatus();
            _list.Focus();
            _ = LoadThumbnailsAsync();
        };
        Closed += (_, _) => _closing.Cancel();
    }

    // ---------------------------------------------------------------- Plantillas

    private const string Ns = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'";

    private const string PanelXaml = "<ItemsPanelTemplate " + Ns + "><WrapPanel IsItemsHost='True' Margin='6' /></ItemsPanelTemplate>";

    /// <summary>La miniatura sola, con su giro, su recorte y su tamaño: la usa también la ventana de recortar.</summary>
    internal const string PageXaml =
        "  <Grid Width='140' Height='140'>" +
        "    <Border Background='White' BorderBrush='#55000000' BorderThickness='1' HorizontalAlignment='Center' VerticalAlignment='Center'" +
        "            Width='{Binding ThumbWidth}' Height='{Binding ThumbHeight}' ToolTip='{Binding SizeText}'>" +
        "      <Border.LayoutTransform><RotateTransform Angle='{Binding Angle}' /></Border.LayoutTransform>" +
        "      <Grid>" +
        "        <Canvas ClipToBounds='True'>" +
        "          <Image Source='{Binding Thumb}' Stretch='Fill' RenderOptions.BitmapScalingMode='HighQuality' Clip='{Binding ImageClip}'" +
        "                 Canvas.Left='{Binding ImageLeft}' Canvas.Top='{Binding ImageTop}' Width='{Binding ImageWidth}' Height='{Binding ImageHeight}' />" +
        "        </Canvas>" +
        "        <TextBlock Text='{Binding Placeholder}' Visibility='{Binding PlaceholderVisibility}' Foreground='#444' FontSize='11'" +
        "                   TextWrapping='Wrap' TextAlignment='Center' VerticalAlignment='Center' Margin='4' />" +
        "      </Grid>" +
        "    </Border>" +
        "  </Grid>";

    internal static DataTemplate PageTemplate => (DataTemplate)XamlReader.Parse("<DataTemplate " + Ns + ">" + PageXaml + "</DataTemplate>");

    private const string ItemTemplateXaml = "<DataTemplate " + Ns + ">" +
        "<StackPanel Width='150'>" + PageXaml +
        "  <TextBlock Text='{Binding Caption}' HorizontalAlignment='Center' Margin='0,4,0,0' FontSize='12' />" +
        "</StackPanel></DataTemplate>";

    private static Button ToolButton(string glyph, string tip, RoutedEventHandler click, bool mirror = false)
    {
        var text = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16 };
        if (mirror)
        {
            text.RenderTransformOrigin = new Point(0.5, 0.5);
            text.RenderTransform = new ScaleTransform(-1, 1);
        }
        var b = new Button { Content = text, ToolTip = tip, Padding = new Thickness(8, 4, 8, 4) };
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        b.Click += click;
        return b;
    }

    private static Button TextButton(string text, string tip, RoutedEventHandler click)
    {
        var b = new Button { Content = text, ToolTip = tip, Padding = new Thickness(8, 4, 8, 4) };
        b.Click += click;
        return b;
    }

    private static MenuItem MenuItem(string text, string keys, Action click)
    {
        var item = new MenuItem { Header = text, InputGestureText = keys };
        item.Click += (_, _) => click();
        return item;
    }

    private Button MenuButton(string text, string tip, MenuItem[] items)
    {
        var menu = new ContextMenu { ItemsSource = items, Placement = PlacementMode.Bottom };
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new TextBlock { Text = text },
                new TextBlock { Text = "\uE70D", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 9, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center },
            },
        };
        var b = new Button { Content = content, ToolTip = tip, Padding = new Thickness(8, 4, 8, 4), ContextMenu = menu };
        System.Windows.Automation.AutomationProperties.SetName(b, text);
        b.Click += (_, _) =>
        {
            _paste.IsEnabled = _actions.Copied() is not null;
            _paste.Header = _actions.Copied() is { } copied ? copied.Replace("_", "__", StringComparison.Ordinal) : L.T("Páginas _copiadas");
            menu.PlacementTarget = b;
            menu.IsOpen = true;
        };
        return b;
    }

    // ---------------------------------------------------------------- Estado

    internal IReadOnlyList<OrganizerItem> Items => _items;
    internal ListBox List => _list;
    internal string StatusText => _status.Text;

    private void Renumber()
    {
        for (int i = 0; i < _items.Count; i++) _items[i].Position = i + 1;
    }

    private void UpdateStatus()
    {
        int selected = _list?.SelectedItems.Count ?? 0;
        int inserted = _items.Count(i => i.IsInserted || i.IsBlank || i.IsCopy);
        int removed = _doc.PageCount - _items.Where(i => i.Source == 0).Select(i => i.PageIndex).Distinct().Count();
        string text = L.F($"{_items.Count} páginas");
        if (selected > 0) text += L.F($" · {selected} elegidas");
        if (removed > 0) text += L.F($" · {removed} eliminadas");
        if (inserted > 0) text += L.F($" · {inserted} insertadas");
        _status.Text = text;
    }

    private ItemState[] State()
    {
        var selected = SelectedSet();
        return [.. _items.Select(i => new ItemState(i, i.Turns, i.Shape, selected.Contains(i)))];
    }

    private void Snapshot()
    {
        _redo.Clear();
        _undo.Push(State());
        if (_undo.Count > 200)
        {
            var keep = _undo.Take(100).Reverse().ToArray();
            _undo.Clear();
            foreach (var s in keep) _undo.Push(s);
        }
    }

    private void Undo() => Restore(_undo, _redo, L.T("No hay nada que deshacer."));
    private void Redo() => Restore(_redo, _undo, L.T("No hay nada que rehacer."));

    private void Restore(Stack<ItemState[]> from, Stack<ItemState[]> to, string nothing)
    {
        if (from.Count == 0)
        {
            _status.Text = nothing;
            return;
        }
        to.Push(State());
        var state = from.Pop();
        _items.Clear();
        foreach (var (item, turns, shape, _) in state)
        {
            item.Turns = turns;
            item.Shape = shape;
            _items.Add(item);
        }
        Renumber();
        Reselect(state.Where(s => s.Selected).Select(s => s.Item));
        UpdateStatus();
    }

    private HashSet<OrganizerItem> SelectedSet() => [.. _list.SelectedItems.Cast<OrganizerItem>()];

    private List<OrganizerItem> SelectedInOrder()
    {
        var selected = SelectedSet();
        return [.. _items.Where(selected.Contains)];
    }

    /// <summary>Dónde van las páginas nuevas: después de las elegidas o, sin ninguna, al final.</summary>
    private int InsertionPoint() => SelectedInOrder() is [.., var last] ? _items.IndexOf(last) + 1 : _items.Count;

    private void Choose(Func<OrganizerItem, bool> which)
    {
        Reselect([.. _items.Where(which)]);
        UpdateStatus();
        _list.Focus();
    }

    private void Reselect(IEnumerable<OrganizerItem> items)
    {
        _choosing = true; // con miles de páginas, contar las elegidas después de cada una se nota
        _list.SelectedItems.Clear();
        foreach (var i in items) _list.SelectedItems.Add(i);
        _choosing = false;
        if (_list.SelectedItems.Count > 0) _list.ScrollIntoView(_list.SelectedItems[0]);
    }

    // ---------------------------------------------------------------- Acciones

    private void RotateSelected(int delta)
    {
        var sel = SelectedInOrder();
        if (sel.Count == 0)
        {
            _status.Text = L.T("Elija primero las páginas que quiere girar.");
            return;
        }
        Snapshot();
        foreach (var i in sel) i.Turns += delta;
        UpdateStatus();
    }

    private void DeleteSelected()
    {
        var sel = SelectedInOrder();
        if (sel.Count == 0)
        {
            _status.Text = L.T("Elija primero las páginas que quiere eliminar.");
            return;
        }
        if (sel.Count == _items.Count)
        {
            _status.Text = L.T("No se pueden eliminar todas las páginas.");
            return;
        }
        Snapshot();
        int first = _items.IndexOf(sel[0]);
        foreach (var i in sel) _items.Remove(i);
        Renumber();
        if (_items.Count > 0) Reselect([_items[Math.Min(first, _items.Count - 1)]]);
        UpdateStatus();
    }

    private void MoveSelectedBy(int delta)
    {
        var sel = SelectedInOrder();
        if (sel.Count == 0) return;
        int first = _items.IndexOf(sel[0]);
        int last = _items.IndexOf(sel[^1]);
        int target = delta < 0 ? Math.Max(0, first - 1) : Math.Min(_items.Count, last + 2);
        MoveTo(sel, target);
    }

    /// <summary>Mueve las páginas elegidas para que queden justo antes del índice <paramref name="insertAt"/> (en la lista original).</summary>
    private void MoveTo(List<OrganizerItem> moving, int insertAt)
    {
        int before = moving.Count(m => _items.IndexOf(m) < insertAt);
        var remaining = _items.Where(i => !moving.Contains(i)).ToList();
        int index = Math.Clamp(insertAt - before, 0, remaining.Count);
        var result = remaining.Take(index).Concat(moving).Concat(remaining.Skip(index)).ToList();
        if (result.SequenceEqual(_items)) return;

        Snapshot();
        _items.Clear();
        foreach (var i in result) _items.Add(i);
        Renumber();
        Reselect(moving);
        UpdateStatus();
    }

    private void DuplicateSelected()
    {
        var sel = SelectedInOrder();
        if (sel.Count == 0)
        {
            _status.Text = L.T("Elija primero las páginas que quiere duplicar.");
            return;
        }
        Insert([.. sel.Select(i => i.Copy())]);
    }

    private void InsertBlank()
    {
        var sel = SelectedInOrder();
        var like = sel.Count > 0 ? sel[^1] : _items[^1];
        if (_actions.AskBlank(this, like, sel.Count > 0) is not { } choice) return;
        Insert([.. Enumerable.Range(0, choice.Count).Select(_ => OrganizerItem.Blank(choice.WidthPt, choice.HeightPt))], choice.Before && sel.Count > 0 ? _items.IndexOf(sel[0]) : null);
    }

    private void ShapeSelected()
    {
        var sel = SelectedInOrder();
        if (sel.Count == 0)
        {
            _status.Text = L.T("Elija primero las páginas que quiere recortar o cambiar de tamaño.");
            return;
        }
        if (_actions.AskShape(this, sel) is not { } shapes) return;
        Snapshot();
        for (int i = 0; i < sel.Count; i++) sel[i].Shape = shapes[i];
        UpdateStatus();
    }

    private bool Insert(List<OrganizerItem> added, int? at = null)
    {
        if (_items.Count + added.Count > Limits.MaxPages)
        {
            _status.Text = L.F($"El documento no puede pasar de {Limits.MaxPages:N0} páginas.");
            return false;
        }
        int index = at ?? InsertionPoint();
        Snapshot();
        for (int i = 0; i < added.Count; i++) _items.Insert(index + i, added[i]);
        Renumber();
        Reselect(added);
        UpdateStatus();
        return true;
    }

    /// <summary>Guarda en memoria las páginas elegidas, para pegarlas en este documento o en otro.</summary>
    private async Task CopyAsync()
    {
        var sel = SelectedInOrder();
        if (_busy || sel.Count == 0)
        {
            if (!_busy) _status.Text = L.T("Elija primero las páginas que quiere copiar.");
            return;
        }
        _busy = true;
        try
        {
            if (await _actions.Copy(this, [.. sel.Select(i => i.Pick)])) _status.Text = L.F($"Copiadas: {sel.Count} páginas. Para pegarlas en otro documento, abra ahí esta ventana y pulse Ctrl+V.");
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task InsertAsync(Func<Window, Task<(SourceInfo Info, string Name)?>> load)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            if (await load(this) is not { } loaded) return;
            var added = loaded.Info.Pages.Select((size, p) => new OrganizerItem(loaded.Info.SourceId, p, loaded.Name, size.WidthPt, size.HeightPt, 0)).ToList();
            if (Insert(added)) _ = LoadSourceThumbnailsAsync(added, loaded.Info);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task LoadSourceThumbnailsAsync(List<OrganizerItem> items, SourceInfo info)
    {
        try
        {
            foreach (var item in items)
            {
                if (_closing.IsCancellationRequested) return;
                ShowThumb(item, await _doc.RenderSourceThumbAsync(info.SourceId, item.PageIndex, info.Pages[item.PageIndex], OrganizerItem.Box, _closing.Token));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or Engine.EngineFaultedException)
        {
            // Sin miniatura se muestra la tarjeta con el nombre del archivo y el número de página.
        }
    }

    /// <summary>También en las copias que se hayan hecho mientras se dibujaba.</summary>
    private void ShowThumb(OrganizerItem item, ImageSource? thumb)
    {
        item.Thumb = thumb;
        foreach (var copy in _items.Where(i => i.IsCopy && i.Thumb is null && i.Source == item.Source && i.PageIndex == item.PageIndex)) copy.Thumb = thumb;
    }

    private async Task SaveAsync()
    {
        if (_busy) return;
        if (_items.Count == 0)
        {
            _status.Text = L.T("No hay páginas que guardar.");
            return;
        }
        _busy = true;
        try
        {
            var picks = _items.Select(i => i.Pick).ToArray();
            if (await _actions.Save(this, picks)) Close();
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task LoadThumbnailsAsync()
    {
        try
        {
            // Una a la vez y en orden: el motor atiende primero las páginas visibles de la ventana principal.
            foreach (var item in _items.Where(i => i.Source == 0 && i.Thumb is null).ToArray())
            {
                if (_closing.IsCancellationRequested) return;
                var thumb = await _doc.RenderOrganizerThumbAsync(item.PageIndex, OrganizerItem.Box, _closing.Token);
                ShowThumb(item, thumb);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or Engine.EngineFaultedException)
        {
            // Sin miniaturas la ventana sigue siendo útil: los números de página bastan para organizar.
        }
    }

    // ---------------------------------------------------------------- Teclado

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        switch (e.Key)
        {
            case Key.Delete:
                DeleteSelected();
                e.Handled = true;
                break;
            case Key.Z when ctrl:
                Undo();
                e.Handled = true;
                break;
            case Key.Y when ctrl:
                Redo();
                e.Handled = true;
                break;
            case Key.D when ctrl:
                DuplicateSelected();
                e.Handled = true;
                break;
            case Key.C when ctrl:
                _ = CopyAsync();
                e.Handled = true;
                break;
            case Key.V when ctrl:
                if (_actions.Copied() is null) _status.Text = L.T("No hay páginas copiadas.");
                else _ = InsertAsync(_actions.Paste);
                e.Handled = true;
                break;
            case Key.L when ctrl:
                RotateSelected(-1);
                e.Handled = true;
                break;
            case Key.R when ctrl:
                RotateSelected(1);
                e.Handled = true;
                break;
            case Key.Left when ctrl:
                MoveSelectedBy(-1);
                e.Handled = true;
                break;
            case Key.Right when ctrl:
                MoveSelectedBy(1);
                e.Handled = true;
                break;
        }
    }

    // ---------------------------------------------------------------- Arrastrar y soltar

    private static ListBoxItem? ContainerAt(DependencyObject? d)
    {
        while (d is not null and not ListBoxItem) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as ListBoxItem;
    }

    private void List_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(_list);
        _pressedItem = ContainerAt(e.OriginalSource as DependencyObject)?.DataContext as OrganizerItem;
        _deferSingleSelect = false;
        // Con varias páginas elegidas, pulsar una de ellas no debe deshacer la selección: puede ser el inicio de un arrastre.
        if (_pressedItem is not null && _list.SelectedItems.Contains(_pressedItem) && _list.SelectedItems.Count > 1 &&
            (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == 0)
        {
            _deferSingleSelect = true;
            e.Handled = true;
            _list.Focus();
        }
    }

    private void List_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_deferSingleSelect && _pressedItem is not null)
        {
            _list.SelectedItems.Clear();
            _list.SelectedItem = _pressedItem;
        }
        _deferSingleSelect = false;
        _pressedItem = null;
    }

    private void List_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pressedItem is null) return;
        var delta = e.GetPosition(_list) - _dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        if (!_list.SelectedItems.Contains(_pressedItem))
        {
            _list.SelectedItems.Clear();
            _list.SelectedItem = _pressedItem;
        }
        var moving = SelectedInOrder();
        _deferSingleSelect = false;
        _pressedItem = null;
        DragDrop.DoDragDrop(_list, new DataObject(DragFormat, moving), DragDropEffects.Move);
        _marker.Visibility = Visibility.Collapsed;
    }

    /// <summary>Índice donde quedaría lo soltado y la posición de la marca de inserción.</summary>
    private (int Index, Rect Marker)? DropTarget(DragEventArgs e)
    {
        var point = e.GetPosition(_list);
        var hit = _list.InputHitTest(point) as DependencyObject;
        if (ContainerAt(hit) is { DataContext: OrganizerItem item } container)
        {
            var topLeft = container.TranslatePoint(new Point(0, 0), _overlay);
            bool after = e.GetPosition(container).X > container.ActualWidth / 2;
            int index = _items.IndexOf(item) + (after ? 1 : 0);
            double x = after ? topLeft.X + container.ActualWidth + 2 : topLeft.X - 4;
            return (index, new Rect(x, topLeft.Y, 3, container.ActualHeight));
        }
        if (_items.Count > 0 && _list.ItemContainerGenerator.ContainerFromItem(_items[^1]) is ListBoxItem last)
        {
            var topLeft = last.TranslatePoint(new Point(0, 0), _overlay);
            return (_items.Count, new Rect(topLeft.X + last.ActualWidth + 2, topLeft.Y, 3, last.ActualHeight));
        }
        return null;
    }

    private void List_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DragFormat) || DropTarget(e) is not { } target)
        {
            e.Effects = DragDropEffects.None;
            _marker.Visibility = Visibility.Collapsed;
            e.Handled = true;
            return;
        }
        e.Effects = DragDropEffects.Move;
        Canvas.SetLeft(_marker, target.Marker.X);
        Canvas.SetTop(_marker, target.Marker.Y);
        _marker.Height = target.Marker.Height;
        _marker.Visibility = Visibility.Visible;

        // Desplazamiento automático cerca de los bordes.
        if (FindScrollViewer(_list) is { } sv)
        {
            double y = e.GetPosition(_list).Y;
            if (y < 40) sv.LineUp();
            else if (y > _list.ActualHeight - 40) sv.LineDown();
        }
        e.Handled = true;
    }

    private void List_Drop(object sender, DragEventArgs e)
    {
        _marker.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(DragFormat) is List<OrganizerItem> moving && DropTarget(e) is { } target)
        {
            MoveTo(moving, target.Index);
        }
        e.Handled = true;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer sv) return sv;
            if (FindScrollViewer(child) is { } found) return found;
        }
        return null;
    }
}
