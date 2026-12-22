using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>
/// Preferencias: idioma, tema, modo de lectura, color de acento y archivos recientes. Todo se guarda y se aplica al
/// elegirlo, con los documentos abiertos, y queda solo en este equipo.
/// </summary>
internal sealed class PreferencesWindow : Window
{
    private readonly Action? _languageChanged;
    private readonly Action? _readingChanged;
    private Button _reset = null!;
    private readonly ContentControl _preview = new() { Focusable = false, Margin = new Thickness(0, 10, 0, 0) };

    /// <param name="languageChanged">Pasa la ventana principal al idioma nuevo.</param>
    /// <param name="readingChanged">Pone el modo de lectura nuevo en los documentos abiertos.</param>
    public PreferencesWindow(Action? languageChanged = null, Action? readingChanged = null)
    {
        _languageChanged = languageChanged;
        _readingChanged = readingChanged;
        Width = 640;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Thor.Base");
        SetResourceReference(ForegroundProperty, "Thor.Text");
        Build();
    }

    /// <summary>Arma el contenido con los valores y el idioma actuales (también después de cambiar el idioma o restablecer).</summary>
    private void Build()
    {
        Title = L.T("Preferencias");
        var reset = _reset = new Button { Content = L.T("Restablecer valores predeterminados"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 5, 12, 6) };
        reset.IsEnabled = !Preferences.AreDefaults;
        reset.Click += (_, _) =>
        {
            if (MessageBox.Show(this, L.T("¿Volver al idioma y tema de Windows, al color Azul Thor, a las páginas originales y a 10 archivos recientes?\n\n" +
                    "La lista de recientes y sus documentos abiertos no cambian."),
                    L.T("Restablecer preferencias"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes) RestoreDefaults();
        };
        var close = new Button { Content = L.T("Cerrar"), IsCancel = true, IsDefault = true, MinWidth = 96 };
        close.Click += (_, _) => Close();
        var buttons = new DockPanel { Margin = new Thickness(20, 12, 20, 20) };
        DockPanel.SetDock(close, Dock.Right);
        buttons.Children.Add(close);
        buttons.Children.Add(reset);

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        var theme = Card(L.T("Tema de la aplicación"), ThemeBox());
        Grid.SetColumn(theme, 2);
        top.Children.Add(Card(L.T("Idioma"), LanguageBox()));
        top.Children.Add(theme);

        var cards = new StackPanel
        {
            Margin = new Thickness(20, 16, 16, 0),
            Children =
            {
                top,
                Card(L.T("Lectura del documento"), ReadingChoices(), Hint(L.T("Solo cambia lo que se ve en pantalla. El PDF, la impresión y lo que exporte quedan con sus colores originales; en oscuro, las fotografías no se invierten."))),
                Card(L.T("Color de acento"), AccentChoices(), _preview),
                Card(L.T("Archivos recientes"), RecentPanel()),
                Hint(L.T("Las preferencias se guardan solo en este equipo.")),
            },
        };
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        ShowPreview(CurrentTone);
        Content = root;
    }

    /// <summary>Rearma el contenido cuando la lista o el botón que se usó terminen lo suyo, y deja el foco en el mismo control.</summary>
    private void RebuildLater()
    {
        string? focused = System.Windows.Input.Keyboard.FocusedElement is DependencyObject element ? AutomationProperties.GetAutomationId(element) : null;
        Dispatcher.BeginInvoke(() =>
        {
            Build();
            if (string.IsNullOrEmpty(focused)) return;
            UpdateLayout();
            Find(this, focused)?.Focus();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private static UIElement? Find(DependencyObject root, string id)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is UIElement element && AutomationProperties.GetAutomationId(element) == id) return element;
            if (Find(child, id) is { } found) return found;
        }
        return null;
    }

    /// <summary>Restablece y aplica todo de una vez.</summary>
    internal void RestoreDefaults()
    {
        Preferences.RestoreDefaults();
        ThorTheme.Refresh(Application.Current);
        _languageChanged?.Invoke();
        _readingChanged?.Invoke();
        RecentFiles.NotifyChanged();
        Build();
    }

    private static Border Card(string title, params UIElement[] content)
    {
        var heading = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        var stack = new StackPanel { Children = { heading } };
        foreach (var element in content) stack.Children.Add(element);
        var card = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(0, 0, 0, 10), Child = stack };
        card.SetResourceReference(Border.BackgroundProperty, "Thor.Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Thor.Border");
        return card;
    }

    private static TextBlock Hint(string text)
    {
        var hint = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Thor.SubText");
        return hint;
    }

    private ComboBox LanguageBox()
    {
        // Los nombres de los idiomas van siempre en su propio idioma, para poder volver si uno se equivoca.
        var box = new ComboBox();
        AutomationProperties.SetName(box, L.T("Idioma"));
        AutomationProperties.SetAutomationId(box, "idioma");
        box.Items.Add("Según Windows · System default");
        box.Items.Add("Español");
        box.Items.Add("English");
        box.SelectedIndex = (int)Preferences.Language;
        box.SelectionChanged += (_, _) =>
        {
            Preferences.Language = (AppLanguage)box.SelectedIndex;
            _languageChanged?.Invoke();
            RebuildLater();
        };
        return box;
    }

    private ComboBox ThemeBox()
    {
        var box = new ComboBox();
        AutomationProperties.SetName(box, L.T("Tema de la aplicación"));
        AutomationProperties.SetAutomationId(box, "tema");
        box.Items.Add(L.T("Según Windows"));
        box.Items.Add(L.T("Claro"));
        box.Items.Add(L.T("Oscuro"));
        box.SelectedIndex = (int)Preferences.Theme;
        box.SelectionChanged += (_, _) =>
        {
            Preferences.Theme = (AppTheme)box.SelectedIndex;
            ThorTheme.Refresh(Application.Current);
            RebuildLater();
        };
        return box;
    }

    private Grid ReadingChoices()
    {
        var grid = new Grid();
        foreach (var (mode, name) in new[]
        {
            (ReadingMode.Original, L.T("Original")), (ReadingMode.Sepia, L.T("Sepia")), (ReadingMode.Dark, L.T("Oscuro")), (ReadingMode.Gray, L.T("Gris suave")),
        })
        {
            var choice = new RadioButton
            {
                GroupName = "reading",
                IsChecked = Preferences.Reading == mode,
                Style = (Style)Application.Current.FindResource("Thor.Tile"),
                Content = new StackPanel
                {
                    Children = { MiniPage(mode), new TextBlock { Text = name, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) } },
                },
            };
            AutomationProperties.SetName(choice, name);
            AutomationProperties.SetAutomationId(choice, "lectura-" + mode);
            choice.Checked += (_, _) =>
            {
                Preferences.Reading = mode;
                _readingChanged?.Invoke();
                RebuildLater();
            };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(choice, grid.ColumnDefinitions.Count - 1);
            grid.Children.Add(choice);
        }
        return grid;
    }

    /// <summary>Una hoja en miniatura: texto con el color del modo y una «foto» que no cambia.</summary>
    private static Border MiniPage(ReadingMode mode)
    {
        var ink = new SolidColorBrush(mode == ReadingMode.Dark ? Color.FromRgb(0xE4, 0xE4, 0xE4) : Color.FromRgb(0x22, 0x22, 0x22));
        var lines = new StackPanel { Margin = new Thickness(12, 10, 12, 8) };
        lines.Children.Add(new Rectangle { Height = 5, Width = 52, HorizontalAlignment = HorizontalAlignment.Left, Fill = ink });
        foreach (double width in new double[] { 96, 88, 92 })
        {
            lines.Children.Add(new Rectangle { Height = 2, Width = width, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 5, 0, 0), Fill = ink, Opacity = 0.7 });
        }
        lines.Children.Add(new Rectangle
        {
            Height = 18, Margin = new Thickness(0, 7, 0, 0),
            Fill = new LinearGradientBrush(Color.FromRgb(0x4B, 0x9C, 0xD3), Color.FromRgb(0xE9, 0xB4, 0x5B), 0),
        });
        return new Border
        {
            Background = new SolidColorBrush(ThorTheme.ToColor(ThorTheme.PageColor(mode))),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x80)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Height = 72,
            Child = lines,
        };
    }

    private static ThorTheme.AccentTone CurrentTone => ThorTheme.Accents.First(a => a.Id == Preferences.Accent);

    private WrapPanel AccentChoices()
    {
        var row = new WrapPanel();
        foreach (var accent in ThorTheme.Accents)
        {
            var choice = new RadioButton
            {
                GroupName = "accent",
                IsChecked = Preferences.Accent == accent.Id,
                Margin = new Thickness(0, 0, 10, 0),
                ToolTip = L.T(accent.Name),
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = new SolidColorBrush(ThorTheme.ToColor(accent.Light)),
                Style = (Style)Application.Current.FindResource("Thor.Swatch"),
            };
            AutomationProperties.SetName(choice, L.T(accent.Name));
            // Al pasar por encima se ve cómo quedaría, sin aplicarlo.
            choice.MouseEnter += (_, _) => ShowPreview(accent);
            choice.MouseLeave += (_, _) => ShowPreview(CurrentTone);
            choice.Checked += (_, _) =>
            {
                Preferences.Accent = accent.Id;
                ThorTheme.Refresh(Application.Current);
                ShowPreview(accent);
                _reset.IsEnabled = !Preferences.AreDefaults;
            };
            row.Children.Add(choice);
        }
        return row;
    }

    /// <summary>Vista previa del tono en claro y en oscuro: pestaña activa, botón principal y elemento elegido.</summary>
    private void ShowPreview(ThorTheme.AccentTone tone)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var dark = Sample(tone, dark: true);
        Grid.SetColumn(dark, 2);
        grid.Children.Add(Sample(tone, dark: false));
        grid.Children.Add(dark);
        _preview.Content = new StackPanel { Children = { Hint(L.F($"Vista previa: {L.T(tone.Name)}")), new Border { Height = 6 }, grid } };
        AutomationProperties.SetName(_preview, L.F($"Vista previa: {L.T(tone.Name)}"));
    }

    private static Border Sample(ThorTheme.AccentTone tone, bool dark)
    {
        static SolidColorBrush Brush(uint rgb) => new(ThorTheme.ToColor(rgb));
        uint accent = dark ? tone.Dark : tone.Light, soft = dark ? tone.SoftDark : tone.SoftLight, text = dark ? tone.TextDark : tone.TextLight;
        var tab = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = L.T("Inicio"), FontWeight = FontWeights.SemiBold, Foreground = Brush(text) },
                new Border { Height = 2, Margin = new Thickness(0, 3, 0, 0), Background = Brush(accent) },
            },
        };
        Border Pill(string label, uint background, uint foreground) => new()
        {
            CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 4, 10, 5), Margin = new Thickness(12, 0, 0, 0), Background = Brush(background),
            Child = new TextBlock { Text = label, Foreground = Brush(foreground), FontWeight = FontWeights.SemiBold, FontSize = 12 },
        };
        return new Border
        {
            CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 9), BorderThickness = new Thickness(1),
            Background = Brush(ThorTheme.Rgb("Thor.Surface", dark)), BorderBrush = Brush(ThorTheme.Rgb("Thor.Border", dark)),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { tab, Pill(L.T("Abrir"), accent, ThorTheme.Rgb("Thor.OnAccent", dark)), Pill(L.T("Páginas"), soft, text) },
            },
        };
    }

    private StackPanel RecentPanel()
    {
        var remember = new CheckBox { Content = L.T("Recordar los PDF que abro"), IsChecked = RecentFiles.Enabled };
        var count = new ComboBox { MinWidth = 88, VerticalAlignment = VerticalAlignment.Center };
        var clear = new Button { Content = L.T("Borrar lista"), MinWidth = 110 };
        AutomationProperties.SetName(count, L.T("Cuántos mostrar"));
        AutomationProperties.SetAutomationId(count, "recientes");
        foreach (int choice in Preferences.RecentChoices) count.Items.Add(choice);
        count.SelectedItem = Preferences.RecentCount;

        void Refresh()
        {
            count.IsEnabled = RecentFiles.Enabled;
            clear.IsEnabled = RecentFiles.Enabled && RecentFiles.Items.Count > 0;
        }

        count.SelectionChanged += (_, _) =>
        {
            if (count.SelectedItem is not int choice) return;
            Preferences.RecentCount = choice;
            RecentFiles.NotifyChanged();
            RebuildLater();
        };
        remember.Click += (_, _) =>
        {
            bool enable = remember.IsChecked == true;
            if (!enable && RecentFiles.Items.Count > 0 &&
                MessageBox.Show(this, L.T("THOR dejará de recordar los PDF que abra y borrará la lista actual. Los archivos no se borran."),
                    L.T("Archivos recientes"), MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
            {
                remember.IsChecked = true;
                return;
            }
            RecentFiles.SetEnabled(enable);
            Refresh();
        };
        clear.Click += (_, _) =>
        {
            if (MessageBox.Show(this, L.T("¿Borrar la lista de archivos recientes de este equipo?\n\nLos archivos no se borran; solo la lista."),
                    L.T("Archivos recientes"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            RecentFiles.Clear();
            Refresh();
        };
        Refresh();

        var row = new DockPanel();
        DockPanel.SetDock(clear, Dock.Right);
        row.Children.Add(clear);
        var show = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 14, 0),
            Children = { new TextBlock { Text = L.T("Cuántos mostrar"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) }, count },
        };
        DockPanel.SetDock(show, Dock.Right);
        row.Children.Add(show);
        row.Children.Add(remember);
        return new StackPanel { Children = { row } };
    }
}
