using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>
/// Preferencias: idioma, tema, modo de lectura, color de acento y archivos recientes. Todo se guarda y se aplica al
/// elegirlo, con los documentos abiertos, y queda solo en este equipo.
/// <para>
/// El contenido se arma una sola vez. Los textos están enlazados al idioma y los colores al tema, así que un cambio actualiza
/// los controles que ya están: la ventana nunca se rearma y ningún control cambia de contenedor.
/// </para>
/// </summary>
internal sealed class PreferencesWindow : Window
{
    private readonly Action _languageChanged;
    private readonly Action? _readingChanged;
    private readonly Button _reset;
    private readonly ComboBox _language, _theme;
    private readonly LiveChoice[] _sizes = [new LiveChoice("Normal"), new LiveChoice("Grande"), new LiveChoice("Muy grande")];
    private readonly ComboBox _commentSize;
    private readonly LiveChoice[] _themes = [new LiveChoice("Según Windows"), new LiveChoice("Claro"), new LiveChoice("Oscuro")];
    private readonly Dictionary<ReadingMode, RadioButton> _readings = [];
    private readonly Dictionary<string, RadioButton> _accents = [];
    private readonly TextBlock _previewName = HintBlock();
    private readonly List<Action<ThorTheme.AccentTone>> _samples = [];
    private readonly CheckBox _smooth = new() { IsChecked = Preferences.SmoothScrolling, Margin = new Thickness(0, 12, 0, 0) };
    private readonly CheckBox _noWord = new() { IsChecked = Preferences.NoWordNotice, Margin = new Thickness(0, 12, 0, 0) };
    private readonly LiveChoice[] _engines = [new LiveChoice("Automático"), new LiveChoice("THOR PDF"), new LiveChoice("Microsoft Word")];
    private readonly ComboBox _engine;
    private readonly ComboBox _recentCount = new() { MinWidth = 88, VerticalAlignment = VerticalAlignment.Center };

    /// <param name="languageChanged">Pasa la ventana principal al idioma nuevo.</param>
    /// <param name="readingChanged">Pone el modo de lectura nuevo en los documentos abiertos.</param>
    public PreferencesWindow(Action? languageChanged = null, Action? readingChanged = null)
    {
        _languageChanged = languageChanged ?? (static () => Localization.Install());
        _readingChanged = readingChanged;
        Confirm = (question, title) => MessageBox.Show(this, question, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        Width = 640;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Thor.Base");
        SetResourceReference(ForegroundProperty, "Thor.Text");
        SetBinding(TitleProperty, new TExtension("Preferencias"));

        _language = LanguageBox();
        _theme = ThemeBox();
        _commentSize = CommentSizeBox();
        _engine = EngineBox();
        _reset = new Button { HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 5, 12, 6), IsEnabled = !Preferences.AreDefaults };
        _reset.SetBinding(ContentProperty, new TExtension("Restablecer valores predeterminados"));
        _reset.Click += (_, _) =>
        {
            if (Confirm(L.T("¿Volver al idioma y tema de Windows, al color Azul Thor, a las páginas originales, al desplazamiento normal, a los comentarios de tamaño normal, a la conversión a Word normal y a 10 archivos recientes?\n\n" +
                    "La lista de recientes y sus documentos abiertos no cambian."), L.T("Restablecer preferencias"))) RestoreDefaults();
        };
        var close = new Button { IsCancel = true, IsDefault = true, MinWidth = 96 };
        close.SetBinding(ContentProperty, new TExtension("Cerrar"));
        close.Click += (_, _) => Close();
        var buttons = new DockPanel { Margin = new Thickness(20, 12, 20, 20) };
        DockPanel.SetDock(close, Dock.Right);
        buttons.Children.Add(close);
        buttons.Children.Add(_reset);

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        var theme = Card(new TExtension("Tema de la aplicación"), _theme);
        Grid.SetColumn(theme, 2);
        top.Children.Add(Card(new TExtension("Idioma"), _language));
        top.Children.Add(theme);

        var cards = new StackPanel
        {
            Margin = new Thickness(20, 16, 16, 0),
            Children =
            {
                top,
                Card(new TExtension("Lectura del documento"), ReadingChoices(), Hint(new TExtension("Solo cambia lo que se ve en pantalla. El PDF, la impresión y lo que exporte quedan con sus colores originales; en oscuro, las fotografías no se invierten.")), SmoothPanel()),
                Card(new TExtension("Color de acento"), AccentChoices(), Preview()),
                Card(new TExtension("Comentarios"), AuthorPanel(), CommentSizePanel()),
                Card(new TExtension("Conversión a Word"), EnginePanel(), NoWordPanel()),
                Card(new TExtension("Archivos recientes"), RecentPanel()),
                Hint(new TExtension("Las preferencias se guardan solo en este equipo.")),
            },
        };
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Content = root;
    }

    /// <summary>Pide confirmación con «No» como respuesta normal (las pruebas la reemplazan).</summary>
    internal Func<string, string, bool> Confirm { get; set; }

    /// <summary>Restablece y aplica todo de una vez, y después pone al día los controles.</summary>
    internal void RestoreDefaults()
    {
        bool focused = _reset.IsKeyboardFocused;
        Preferences.RestoreDefaults();
        ThorTheme.Refresh(Application.Current);
        ApplyLanguage();
        _readingChanged?.Invoke();
        RecentFiles.NotifyChanged();

        // Cada control compara con lo guardado: ya es igual, así que no se aplica nada por segunda vez.
        _language.SelectedIndex = (int)Preferences.Language;
        _theme.SelectedIndex = (int)Preferences.Theme;
        _readings[Preferences.Reading].IsChecked = true;
        _accents[Preferences.Accent].IsChecked = true;
        _recentCount.SelectedItem = Preferences.RecentCount;
        _smooth.IsChecked = Preferences.SmoothScrolling;
        _commentSize.SelectedIndex = (int)Preferences.CommentSize;
        _noWord.IsChecked = Preferences.NoWordNotice;
        _engine.SelectedIndex = (int)Preferences.WordEngine;
        Changed();
        if (focused) _language.Focus(); // el botón queda desactivado: el teclado sigue en la ventana
    }

    /// <summary>Los textos enlazados cambian solos; aquí van los que se escriben desde el código.</summary>
    private void ApplyLanguage()
    {
        _languageChanged();
        foreach (var choice in _themes.Concat(_sizes).Concat(_engines)) choice.Refresh();
    }

    /// <summary>Lo que depende de varias preferencias a la vez.</summary>
    private void Changed()
    {
        ShowPreview(CurrentTone);
        _reset.IsEnabled = !Preferences.AreDefaults;
    }

    private static Border Card(TExtension title, params UIElement[] content)
    {
        var heading = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
        heading.SetBinding(TextBlock.TextProperty, title);
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        var stack = new StackPanel { Children = { heading } };
        foreach (var element in content) stack.Children.Add(element);
        var card = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(0, 0, 0, 10), Child = stack };
        card.SetResourceReference(Border.BackgroundProperty, "Thor.Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Thor.Border");
        return card;
    }

    private static TextBlock Hint(TExtension text)
    {
        var hint = HintBlock();
        hint.SetBinding(TextBlock.TextProperty, text);
        return hint;
    }

    private static TextBlock HintBlock()
    {
        var hint = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Thor.SubText");
        return hint;
    }

    private ComboBox LanguageBox()
    {
        // Los nombres de los idiomas van siempre en su propio idioma, para poder volver si uno se equivoca.
        var box = new ComboBox();
        box.SetBinding(AutomationProperties.NameProperty, new TExtension("Idioma"));
        AutomationProperties.SetAutomationId(box, "idioma");
        box.Items.Add("Según Windows · System default");
        box.Items.Add("Español");
        box.Items.Add("English");
        box.SelectedIndex = (int)Preferences.Language;
        box.SelectionChanged += (_, _) =>
        {
            var language = (AppLanguage)box.SelectedIndex;
            if (Preferences.Language == language) return;
            Preferences.Language = language;
            ApplyLanguage();
            Changed();
        };
        return box;
    }

    private ComboBox ThemeBox()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(LiveChoice.Text)));
        var box = new ComboBox { ItemTemplate = new DataTemplate { VisualTree = text }, ItemsSource = _themes };
        box.SetBinding(AutomationProperties.NameProperty, new TExtension("Tema de la aplicación"));
        AutomationProperties.SetAutomationId(box, "tema");
        box.SelectedIndex = (int)Preferences.Theme;
        box.SelectionChanged += (_, _) =>
        {
            var theme = (AppTheme)box.SelectedIndex;
            if (Preferences.Theme == theme) return;
            Preferences.Theme = theme;
            ThorTheme.Refresh(Application.Current);
            Changed();
        };
        return box;
    }

    private ComboBox CommentSizeBox()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(LiveChoice.Text)));
        var box = new ComboBox { ItemTemplate = new DataTemplate { VisualTree = text }, ItemsSource = _sizes, MinWidth = 140, HorizontalAlignment = HorizontalAlignment.Left };
        box.SetBinding(AutomationProperties.NameProperty, new TExtension("Tamaño de los comentarios en pantalla"));
        AutomationProperties.SetAutomationId(box, "tamano-comentarios");
        box.SelectedIndex = (int)Preferences.CommentSize;
        box.SelectionChanged += (_, _) =>
        {
            var size = (CommentSize)box.SelectedIndex;
            if (Preferences.CommentSize == size) return;
            Preferences.CommentSize = size;
            ThorTheme.RefreshCommentSize(Application.Current);
            Changed();
        };
        return box;
    }

    private DockPanel CommentSizePanel()
    {
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        label.SetBinding(TextBlock.TextProperty, new TExtension("Tamaño de los comentarios en pantalla"));
        DockPanel.SetDock(label, Dock.Left);
        return new DockPanel { Margin = new Thickness(0, 10, 0, 0), Children = { label, _commentSize } };
    }

    private Grid ReadingChoices()
    {
        var grid = new Grid();
        foreach (var (mode, name) in new[]
        {
            (ReadingMode.Original, new TExtension("Original")), (ReadingMode.Sepia, new TExtension("Sepia")),
            (ReadingMode.Dark, new TExtension("Oscuro")), (ReadingMode.Gray, new TExtension("Gris suave")),
        })
        {
            var label = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            label.SetBinding(TextBlock.TextProperty, name);
            var choice = new RadioButton
            {
                GroupName = "reading",
                IsChecked = Preferences.Reading == mode,
                Style = (Style)Application.Current.FindResource("Thor.Tile"),
                Content = new StackPanel { Children = { MiniPage(mode), label } },
            };
            choice.SetBinding(AutomationProperties.NameProperty, name);
            AutomationProperties.SetAutomationId(choice, "lectura-" + mode);
            choice.Checked += (_, _) =>
            {
                if (Preferences.Reading == mode) return;
                Preferences.Reading = mode;
                _readingChanged?.Invoke();
                Changed();
            };
            _readings.Add(mode, choice);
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
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = new SolidColorBrush(ThorTheme.ToColor(accent.Light)),
                Style = (Style)Application.Current.FindResource("Thor.Swatch"),
            };
            choice.SetBinding(ToolTipProperty, new TExtension(accent.Name));
            choice.SetBinding(AutomationProperties.NameProperty, new TExtension(accent.Name));
            // Al pasar por encima se ve cómo quedaría, sin aplicarlo.
            choice.MouseEnter += (_, _) => ShowPreview(accent);
            choice.MouseLeave += (_, _) => ShowPreview(CurrentTone);
            choice.Checked += (_, _) =>
            {
                if (Preferences.Accent == accent.Id) return;
                Preferences.Accent = accent.Id;
                ThorTheme.Refresh(Application.Current);
                Changed();
            };
            _accents.Add(accent.Id, choice);
            row.Children.Add(choice);
        }
        return row;
    }

    /// <summary>Vista previa del tono en claro y en oscuro: pestaña activa, botón principal y elemento elegido.</summary>
    private StackPanel Preview()
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var dark = Sample(dark: true);
        Grid.SetColumn(dark, 2);
        grid.Children.Add(Sample(dark: false));
        grid.Children.Add(dark);
        ShowPreview(CurrentTone);
        return new StackPanel { Margin = new Thickness(0, 10, 0, 0), Children = { _previewName, grid } };
    }

    /// <summary>Cambia el nombre y los colores de la vista previa que ya está en la ventana.</summary>
    private void ShowPreview(ThorTheme.AccentTone tone)
    {
        _previewName.Text = L.F($"Vista previa: {L.T(tone.Name)}");
        foreach (var show in _samples) show(tone);
    }

    private Border Sample(bool dark)
    {
        static SolidColorBrush Brush(uint rgb) => new(ThorTheme.ToColor(rgb));
        SolidColorBrush accent = new(), soft = new(), text = new();
        _samples.Add(tone =>
        {
            accent.Color = ThorTheme.ToColor(dark ? tone.Dark : tone.Light);
            soft.Color = ThorTheme.ToColor(dark ? tone.SoftDark : tone.SoftLight);
            text.Color = ThorTheme.ToColor(dark ? tone.TextDark : tone.TextLight);
        });
        static TextBlock Label(TExtension label, Brush foreground)
        {
            var block = new TextBlock { Foreground = foreground, FontWeight = FontWeights.SemiBold };
            block.SetBinding(TextBlock.TextProperty, label);
            return block;
        }
        static Border Pill(TextBlock label, Brush background)
        {
            label.FontSize = 12;
            return new() { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 4, 10, 5), Margin = new Thickness(12, 0, 0, 0), Background = background, Child = label };
        }
        var tab = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { Label(new TExtension("Inicio"), text), new Border { Height = 2, Margin = new Thickness(0, 3, 0, 0), Background = accent } },
        };
        return new Border
        {
            CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9, 12, 9), BorderThickness = new Thickness(1),
            Background = Brush(ThorTheme.Rgb("Thor.Surface", dark)), BorderBrush = Brush(ThorTheme.Rgb("Thor.Border", dark)),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    tab,
                    Pill(Label(new TExtension("Abrir"), Brush(ThorTheme.Rgb("Thor.OnAccent", dark))), accent),
                    Pill(Label(new TExtension("Páginas"), text), soft),
                },
            },
        };
    }

    private StackPanel SmoothPanel()
    {
        _smooth.SetBinding(ContentProperty, new TExtension("Desplazamiento suave"));
        AutomationProperties.SetAutomationId(_smooth, "suave");
        void Keep(object sender, RoutedEventArgs e)
        {
            bool on = _smooth.IsChecked == true;
            if (Preferences.SmoothScrolling == on) return;
            Preferences.SmoothScrolling = on;
            Changed();
        }
        _smooth.Checked += Keep;
        _smooth.Unchecked += Keep;
        return new StackPanel { Children = { _smooth, Hint(new TExtension("La rueda del mouse, el panel táctil y las flechas deslizan la página en vez de saltar. Si Windows tiene apagadas las animaciones, no se usa.")) } };
    }

    private ComboBox EngineBox()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(LiveChoice.Text)));
        var box = new ComboBox { ItemTemplate = new DataTemplate { VisualTree = text }, ItemsSource = _engines, MinWidth = 180, HorizontalAlignment = HorizontalAlignment.Left };
        box.SetBinding(AutomationProperties.NameProperty, new TExtension("Convertir con"));
        AutomationProperties.SetAutomationId(box, "motor-word");
        box.SelectedIndex = (int)Preferences.WordEngine;
        box.SelectionChanged += (_, _) =>
        {
            var engine = (WordEngine)box.SelectedIndex;
            if (Preferences.WordEngine == engine) return;
            Preferences.WordEngine = engine;
            Changed();
        };
        return box;
    }

    private StackPanel EnginePanel()
    {
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        label.SetBinding(TextBlock.TextProperty, new TExtension("Convertir con"));
        DockPanel.SetDock(label, Dock.Left);
        return new StackPanel
        {
            Children =
            {
                new DockPanel { Children = { label, _engine } },
                Hint(new TExtension("«Automático» usa Microsoft Word si está instalado y puede abrir el documento; si no, THOR PDF. Con Word no se eligen modalidades ni se entrega un informe.")),
            },
        };
    }

    /// <summary>Para volver a ver el aviso que se pidió no mostrar más.</summary>
    private CheckBox NoWordPanel()
    {
        _noWord.SetBinding(ContentProperty, new TExtension("Avisar antes de convertir sin Microsoft Word"));
        AutomationProperties.SetAutomationId(_noWord, "aviso-sin-word");
        void Keep(object sender, RoutedEventArgs e)
        {
            bool on = _noWord.IsChecked == true;
            if (Preferences.NoWordNotice == on) return;
            Preferences.NoWordNotice = on;
            Changed();
        }
        _noWord.Checked += Keep;
        _noWord.Unchecked += Keep;
        return _noWord;
    }

    private StackPanel AuthorPanel()
    {
        var name = new TextBox { Text = Preferences.NoteAuthor, MaxLength = 100, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(name, "autor");
        name.SetBinding(AutomationProperties.NameProperty, new TExtension("Su nombre en los comentarios nuevos (opcional)"));
        void Keep()
        {
            if (name.Text == Preferences.NoteAuthor) return;
            Preferences.NoteAuthor = name.Text;
            name.Text = Preferences.NoteAuthor;
        }
        name.LostKeyboardFocus += (_, _) => Keep();
        Closing += (_, _) => Keep();
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        label.SetBinding(TextBlock.TextProperty, new TExtension("Su nombre en los comentarios nuevos (opcional)"));
        DockPanel.SetDock(label, Dock.Left);
        var row = new DockPanel { Children = { label, name } };
        return new StackPanel { Children = { row, Hint(new TExtension("Queda escrito dentro del PDF, en notas, respuestas, resaltados y dibujos, y lo verá quien lo abra. Vacío: van sin nombre.")) } };
    }

    private StackPanel RecentPanel()
    {
        var remember = new CheckBox { IsChecked = RecentFiles.Enabled };
        var count = _recentCount;
        var clear = new Button { MinWidth = 110 };
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        remember.SetBinding(ContentProperty, new TExtension("Recordar los PDF que abro"));
        clear.SetBinding(ContentProperty, new TExtension("Borrar lista"));
        label.SetBinding(TextBlock.TextProperty, new TExtension("Cuántos mostrar"));
        count.SetBinding(AutomationProperties.NameProperty, new TExtension("Cuántos mostrar"));
        AutomationProperties.SetAutomationId(remember, "recordar");
        AutomationProperties.SetAutomationId(clear, "borrar-recientes");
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
            if (count.SelectedItem is not int choice || Preferences.RecentCount == choice) return;
            Preferences.RecentCount = choice;
            RecentFiles.NotifyChanged();
            Refresh();
            Changed();
        };
        remember.Click += (_, _) =>
        {
            bool enable = remember.IsChecked == true;
            if (!enable && RecentFiles.Items.Count > 0 &&
                !Confirm(L.T("THOR dejará de recordar los PDF que abra y borrará la lista actual. Los archivos no se borran.") + "\n\n" + L.T("¿Continuar?"), L.T("Archivos recientes")))
            {
                remember.IsChecked = true;
                return;
            }
            RecentFiles.SetEnabled(enable);
            Refresh();
        };
        clear.Click += (_, _) =>
        {
            if (!Confirm(L.T("¿Borrar la lista de archivos recientes de este equipo?\n\nLos archivos no se borran; solo la lista."), L.T("Archivos recientes"))) return;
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
            Children = { label, count },
        };
        DockPanel.SetDock(show, Dock.Right);
        row.Children.Add(show);
        row.Children.Add(remember);
        return new StackPanel { Children = { row } };
    }

    /// <summary>Una opción de lista cuyo texto sigue al idioma sin cambiar de elemento (la selección se conserva).</summary>
    private sealed class LiveChoice(string key) : INotifyPropertyChanged
    {
        public string Text => L.T(key);

        public event PropertyChangedEventHandler? PropertyChanged;

        public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));

        public override string ToString() => Text;
    }
}
