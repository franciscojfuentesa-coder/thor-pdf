using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace ThorPdf.App;

/// <summary>Lo que necesita una herramienta para poder usarse.</summary>
public enum ToolNeed
{
    None,

    /// <summary>Un comentario deshecho que todavía se puede rehacer.</summary>
    Redo,

    /// <summary>Un documento abierto y con su motor en marcha.</summary>
    Document,

    /// <summary>Poder cambiar el texto, las imágenes o los campos de la página.</summary>
    Edit,

    /// <summary>Poder agregar comentarios.</summary>
    Annotate,

    /// <summary>Poder llevar el contenido a otro formato.</summary>
    Convert,

    /// <summary>Texto seleccionado.</summary>
    Selection,

    /// <summary>Algo para deshacer.</summary>
    Undo,

    /// <summary>Un documento protegido con contraseña.</summary>
    Encrypted,

    /// <summary>Zonas marcadas para ocultar.</summary>
    Marks,
}

/// <summary>Datos de los botones de la barra de herramientas: qué necesitan, si están en uso y por qué no se pueden usar.</summary>
public static class Tool
{
    private static DependencyProperty Attached<T>(string name, T value) =>
        DependencyProperty.RegisterAttached(name, typeof(T), typeof(Tool), new FrameworkPropertyMetadata(value));

    public static readonly DependencyProperty NeedsProperty = Attached("Needs", ToolNeed.None);
    public static ToolNeed GetNeeds(DependencyObject element) => (ToolNeed)element.GetValue(NeedsProperty);
    public static void SetNeeds(DependencyObject element, ToolNeed value) => element.SetValue(NeedsProperty, value);

    /// <summary>Nombre interno de la herramienta, para marcarla mientras está en uso.</summary>
    public static readonly DependencyProperty IdProperty = Attached("Id", "");
    public static string GetId(DependencyObject element) => (string)element.GetValue(IdProperty);
    public static void SetId(DependencyObject element, string value) => element.SetValue(IdProperty, value);

    public static readonly DependencyProperty IsActiveProperty = Attached("IsActive", false);
    public static bool GetIsActive(DependencyObject element) => (bool)element.GetValue(IsActiveProperty);
    public static void SetIsActive(DependencyObject element, bool value) => element.SetValue(IsActiveProperty, value);

    /// <summary>Quita información del resultado para siempre: se distingue de las demás.</summary>
    public static readonly DependencyProperty IsFinalProperty = Attached("IsFinal", false);
    public static bool GetIsFinal(DependencyObject element) => (bool)element.GetValue(IsFinalProperty);
    public static void SetIsFinal(DependencyObject element, bool value) => element.SetValue(IsFinalProperty, value);

    /// <summary>Por qué no se puede usar ahora (vacío si se puede).</summary>
    public static readonly DependencyProperty WhyProperty = Attached("Why", "");
    public static string GetWhy(DependencyObject element) => (string)element.GetValue(WhyProperty);
    public static void SetWhy(DependencyObject element, string value) => element.SetValue(WhyProperty, value);

    /// <summary>La ayuda escrita en el XAML; en pantalla se le agrega el motivo.</summary>
    internal static readonly DependencyProperty TipProperty = Attached("Tip", "");

    internal sealed class TipConverter : IMultiValueConverter
    {
        public object? Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
        {
            string tip = values[0] as string ?? "", why = values[1] as string ?? "";
            return why.Length == 0 ? (tip.Length == 0 ? null : tip) : tip.Length == 0 ? why : tip + Environment.NewLine + Environment.NewLine + why;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}

/// <summary>
/// Las herramientas de una categoría, siempre en una sola fila: las que no caben pasan, desde el final, al menú «Más». La
/// barra no cambia de alto y el documento no se mueve.
/// </summary>
public sealed class ToolRow : Panel
{
    private readonly Button _more = new();
    private int _fit = int.MaxValue;

    /// <summary>Botones de la fila, también los que van juntos (Guardar y su flecha).</summary>
    public IReadOnlyList<Button> Buttons { get; private set; } = [];

    /// <summary>Las que pasaron al menú «Más».</summary>
    public IReadOnlyList<Button> Overflow =>
        [.. InternalChildren.OfType<UIElement>().Where(c => c != _more).Skip(_fit).SelectMany(ButtonsOf)];

    public Button More => _more;

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        Buttons = [.. InternalChildren.OfType<UIElement>().SelectMany(ButtonsOf)];
        foreach (var button in Buttons)
        {
            // La ayuda del XAML (que sigue al idioma) más el motivo por el que no se puede usar.
            if (BindingOperations.GetBinding(button, ToolTipProperty) is { } tip) BindingOperations.SetBinding(button, Tool.TipProperty, tip);
            else button.SetValue(Tool.TipProperty, button.ToolTip as string ?? "");
            BindingOperations.SetBinding(button, ToolTipProperty, new MultiBinding
            {
                Converter = new Tool.TipConverter(),
                Bindings =
                {
                    new Binding { Path = new PropertyPath(Tool.TipProperty), RelativeSource = RelativeSource.Self },
                    new Binding { Path = new PropertyPath(Tool.WhyProperty), RelativeSource = RelativeSource.Self },
                },
            });
        }
        _more.SetResourceReference(StyleProperty, "Thor.ToolButton");
        Ui.SetGlyph(_more, "\uE712");
        _more.SetBinding(ContentControl.ContentProperty, new TExtension("Más"));
        _more.SetBinding(ToolTipProperty, new TExtension("Las demás herramientas de esta categoría, que no caben en la ventana"));
        _more.Click += (_, _) => OpenMenu();
        Children.Add(_more);
    }

    private static IEnumerable<Button> ButtonsOf(UIElement element) => element switch
    {
        Button button => [button],
        Panel panel => panel.Children.OfType<Button>(),
        _ => [],
    };

    private static bool IsTool(UIElement element) => element is Button or Panel;

    protected override Size MeasureOverride(Size availableSize)
    {
        double total = 0, height = 0;
        var children = InternalChildren.OfType<UIElement>().Where(c => c != _more).ToList();
        foreach (var child in children)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            total += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        _more.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        _fit = children.Count;
        if (total > availableSize.Width)
        {
            double room = availableSize.Width - _more.DesiredSize.Width;
            total = 0;
            _fit = 0;
            while (_fit < children.Count && total + children[_fit].DesiredSize.Width <= room) total += children[_fit++].DesiredSize.Width;
            // Ni un separador ni un rótulo quedan solos al final.
            while (_fit > 0 && !IsTool(children[_fit - 1])) total -= children[--_fit].DesiredSize.Width;
            total += _more.DesiredSize.Width;
        }
        return new Size(Math.Min(total, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        int i = 0;
        foreach (var child in InternalChildren.OfType<UIElement>().Where(c => c != _more).ToList())
        {
            // Oculta (no colapsada): conserva su medida, y ni el teclado ni el mouse la encuentran.
            bool shown = i++ < _fit;
            child.SetCurrentValue(VisibilityProperty, shown ? Visibility.Visible : Visibility.Hidden);
            child.Arrange(new Rect(shown ? x : 0, 0, child.DesiredSize.Width, finalSize.Height));
            if (shown) x += child.DesiredSize.Width;
        }
        bool more = _fit < i;
        _more.SetCurrentValue(VisibilityProperty, more ? Visibility.Visible : Visibility.Hidden);
        _more.Arrange(new Rect(more ? x : 0, 0, _more.DesiredSize.Width, finalSize.Height));
        return finalSize;
    }

    private void OpenMenu()
    {
        var menu = BuildMenu();
        menu.PlacementTarget = _more;
        menu.Placement = PlacementMode.Bottom;
        _more.ContextMenu = menu;
        menu.Closed += (_, _) => _more.ContextMenu = null;
        menu.IsOpen = true;
    }

    /// <summary>Lo que no cabe, con los mismos nombres, íconos, atajos, ayudas y estados que en la barra.</summary>
    internal ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        bool separate = false;
        foreach (var child in InternalChildren.OfType<UIElement>().Where(c => c != _more).Skip(_fit))
        {
            if (!IsTool(child))
            {
                separate = menu.Items.Count > 0;
                continue;
            }
            foreach (var button in ButtonsOf(child))
            {
                if (separate) menu.Items.Add(new Separator());
                separate = false;
                menu.Items.Add(Item(button));
            }
        }
        return menu;
    }

    private MenuItem Item(Button button)
    {
        var item = new MenuItem
        {
            Header = new TextBlock { Text = Label(button) + (button.ContextMenu is null ? "" : "…") },
            ToolTip = button.ToolTip,
            IsEnabled = button.IsEnabled,
            IsChecked = Tool.GetIsActive(button),
            Tag = button,
        };
        System.Windows.Automation.AutomationProperties.SetName(item, Label(button));
        ToolTipService.SetShowOnDisabled(item, true);
        if (Ui.GetGlyph(button) is { Length: > 0 } glyph)
        {
            var icon = new TextBlock { Text = glyph, FontSize = 14 };
            icon.SetResourceReference(TextBlock.FontFamilyProperty, "Thor.IconFont");
            if (Tool.GetIsFinal(button)) icon.SetResourceReference(TextBlock.ForegroundProperty, "Thor.Danger");
            item.Icon = icon;
        }
        if (button.Command is System.Windows.Input.RoutedCommand command && command.InputGestures.OfType<System.Windows.Input.KeyGesture>().FirstOrDefault() is { } gesture)
        {
            item.InputGestureText = L.T(gesture.GetDisplayStringForCulture(CultureInfo.InvariantCulture).Replace("Shift", "Mayús", StringComparison.Ordinal));
        }
        item.Click += (_, _) =>
        {
            if (button.ContextMenu is { } sub)
            {
                // Sus opciones se abren en el mismo lugar, cuando este menú termine de cerrarse.
                Dispatcher.InvokeAsync(() =>
                {
                    sub.PlacementTarget = _more;
                    sub.Placement = PlacementMode.Bottom;
                    sub.IsOpen = true;
                }, System.Windows.Threading.DispatcherPriority.Input);
            }
            else if (button.Command is System.Windows.Input.RoutedCommand routed) routed.Execute(button.CommandParameter, button.CommandTarget ?? button);
            else button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        };
        return item;
    }

    internal static string Label(Button button)
    {
        if (button.Content is string text) return text;
        if (System.Windows.Automation.AutomationProperties.GetName(button) is { Length: > 0 } name) return name;
        return button.Content is Panel panel ? panel.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? "" : "";
    }
}
