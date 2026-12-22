using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ThorPdf.App;

/// <summary>
/// Preferencias: idioma, tema, color de acento y archivos recientes. Todo se guarda al elegirlo, solo en este equipo. El
/// tema y el color se ven de inmediato; el idioma, al volver a abrir THOR.
/// </summary>
internal sealed class PreferencesWindow : Window
{
    private readonly TextBlock _languageNote = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _accentName = new() { FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
    private readonly CheckBox _remember = new() { Content = L.T("Recordar los PDF que abro") };
    private readonly ComboBox _recentCount = new() { MinWidth = 88, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _clearRecent = new() { Content = L.T("Borrar lista"), MinWidth = 110 };
    private readonly bool _englishNow = Preferences.UseEnglish;

    public PreferencesWindow()
    {
        Title = L.T("Preferencias");
        Width = 560;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Thor.Base");
        SetResourceReference(ForegroundProperty, "Thor.Text");
        _languageNote.SetResourceReference(TextBlock.ForegroundProperty, "Thor.SubText");
        _accentName.SetResourceReference(TextBlock.ForegroundProperty, "Thor.SubText");

        var close = new Button { Content = L.T("Cerrar"), IsCancel = true, IsDefault = true, MinWidth = 96 };
        close.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Margin = new Thickness(20, 16, 20, 20),
            Children =
            {
                Card(L.T("Idioma"), LanguageBox(), _languageNote),
                Card(L.T("Tema"), ThemeChoices()),
                Card(L.T("Color de acento"), AccentChoices(), _accentName),
                Card(L.T("Archivos recientes"), RecentPanel()),
                Hint(L.T("Las preferencias se guardan solo en este equipo.")),
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 12, 0, 0),
                    Children = { close },
                },
            },
        };
        ShowLanguageNote();
        RefreshRecent();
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
        var hint = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Thor.SubText");
        return hint;
    }

    private ComboBox LanguageBox()
    {
        // Los nombres de los idiomas van siempre en su propio idioma, para poder volver si uno se equivoca.
        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 260 };
        AutomationProperties.SetName(box, L.T("Idioma"));
        box.Items.Add("Según Windows · System default");
        box.Items.Add("Español");
        box.Items.Add("English");
        box.SelectedIndex = (int)Preferences.Language;
        box.SelectionChanged += (_, _) =>
        {
            Preferences.Language = (AppLanguage)box.SelectedIndex;
            ShowLanguageNote();
        };
        return box;
    }

    private void ShowLanguageNote()
    {
        bool pending = Preferences.UseEnglish != _englishNow;
        // Pendiente de aplicar: en los dos idiomas, porque quien cambia puede no leer el actual.
        _languageNote.Text = pending
            ? "El idioma cambiará al cerrar THOR y volver a abrirlo.\nThe language will change after you close and reopen THOR."
            : L.T("El cambio de idioma se aplica al volver a abrir THOR.");
        _languageNote.FontWeight = pending ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private static StackPanel ThemeChoices()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (theme, name) in new[] { (AppTheme.System, L.T("Según Windows")), (AppTheme.Light, L.T("Claro")), (AppTheme.Dark, L.T("Oscuro")) })
        {
            var choice = new RadioButton { Content = name, GroupName = "theme", IsChecked = Preferences.Theme == theme, Margin = new Thickness(0, 0, 24, 0) };
            choice.Checked += (_, _) =>
            {
                Preferences.Theme = theme;
                ThorTheme.Refresh(Application.Current);
            };
            row.Children.Add(choice);
        }
        return row;
    }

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
            choice.Checked += (_, _) =>
            {
                Preferences.Accent = accent.Id;
                _accentName.Text = L.T(accent.Name);
                ThorTheme.Refresh(Application.Current);
            };
            if (choice.IsChecked == true) _accentName.Text = L.T(accent.Name);
            row.Children.Add(choice);
        }
        return row;
    }

    private StackPanel RecentPanel()
    {
        AutomationProperties.SetName(_recentCount, L.T("Cuántos mostrar"));
        foreach (int count in Preferences.RecentChoices) _recentCount.Items.Add(count);
        _recentCount.SelectedItem = Preferences.RecentCount;
        _recentCount.SelectionChanged += (_, _) =>
        {
            if (_recentCount.SelectedItem is not int count) return;
            Preferences.RecentCount = count;
            RecentFiles.NotifyChanged();
        };
        _remember.IsChecked = RecentFiles.Enabled;
        _remember.Click += (_, _) =>
        {
            bool enable = _remember.IsChecked == true;
            if (!enable && RecentFiles.Items.Count > 0 &&
                MessageBox.Show(this, L.T("THOR dejará de recordar los PDF que abra y borrará la lista actual. Los archivos no se borran."),
                    L.T("Archivos recientes"), MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
            {
                _remember.IsChecked = true;
                return;
            }
            RecentFiles.SetEnabled(enable);
            RefreshRecent();
        };
        _clearRecent.Click += (_, _) =>
        {
            if (MessageBox.Show(this, L.T("¿Borrar la lista de archivos recientes de este equipo?\n\nLos archivos no se borran; solo la lista."),
                    L.T("Archivos recientes"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            RecentFiles.Clear();
            RefreshRecent();
        };
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(_clearRecent, Dock.Right);
        row.Children.Add(_clearRecent);
        row.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { new TextBlock { Text = L.T("Cuántos mostrar"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) }, _recentCount },
        });
        return new StackPanel { Children = { _remember, row } };
    }

    private void RefreshRecent()
    {
        bool enabled = RecentFiles.Enabled;
        _recentCount.IsEnabled = enabled;
        _clearRecent.IsEnabled = enabled && RecentFiles.Items.Count > 0;
    }
}
