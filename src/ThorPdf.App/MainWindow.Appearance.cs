using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>Idioma y modo de lectura con la ventana abierta: nada se cierra ni se recarga.</summary>
public partial class MainWindow
{
    /// <summary>
    /// Pasa la ventana al idioma elegido en Preferencias. Los textos del XAML cambian solos; aquí se cambian los que ya
    /// estaban escritos desde el código. Los documentos, sus cambios pendientes, el deshacer y lo que se esté escribiendo no
    /// se tocan.
    /// </summary>
    internal void ApplyLanguage()
    {
        bool translated = L.IsTranslated;
        var convert = Localization.Install();
        if (translated == L.IsTranslated) return; // por ejemplo, de «Según Windows» a «Español» en un Windows en español
        foreach (var field in typeof(AppCommands).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is RoutedUICommand command) command.Text = convert(command.Text);
        }
        foreach (var doc in _documents) doc.RefreshLanguage(convert);
        Translate(RootGrid, convert, []);
        UpdateToolbar();
        ApplyPageBarPin();
        RefreshRecent();
        StatusText.Text = L.T("Idioma cambiado. Sus documentos y cambios pendientes siguen igual.");
    }

    private static readonly DependencyProperty[] TextProperties =
    [
        TextBlock.TextProperty, ContentControl.ContentProperty, HeaderedItemsControl.HeaderProperty, HeaderedContentControl.HeaderProperty,
        ToolTipProperty, AutomationProperties.NameProperty,
    ];

    /// <summary>
    /// Traduce los textos puestos directamente (los enlazados a datos o al idioma no: son del documento o cambian solos).
    /// </summary>
    private static void Translate(DependencyObject element, Func<string, string> convert, HashSet<DependencyObject> seen)
    {
        if (!seen.Add(element)) return;
        // Lo que escribe una plantilla (por ejemplo, el nombre de un archivo) no es un texto de la interfaz.
        if (element is not FrameworkElement { TemplatedParent: ContentPresenter })
        {
            foreach (var property in TextProperties)
            {
                if (element.ReadLocalValue(property) is string text && convert(text) is var translated && translated != text) element.SetValue(property, translated);
            }
        }
        foreach (object child in LogicalTreeHelper.GetChildren(element))
        {
            if (child is DependencyObject d) Translate(d, convert, seen);
        }
        if (element is not Visual) return;
        for (int i = 0, n = VisualTreeHelper.GetChildrenCount(element); i < n; i++) Translate(VisualTreeHelper.GetChild(element, i), convert, seen);
    }

    /// <summary>Pone el modo de lectura elegido en todas las pestañas. Solo cambia lo que se ve en pantalla.</summary>
    internal void ApplyReading()
    {
        if (DocumentViewModel.Reading == Preferences.Reading) return;
        DocumentViewModel.Reading = Preferences.Reading;
        ThorTheme.Refresh(Application.Current);
        foreach (var doc in _documents) doc.RefreshReading();
    }

    private void Reading_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !Enum.TryParse(tag, out ReadingMode mode)) return;
        Preferences.Reading = mode;
        ApplyReading();
        StatusText.Text = mode == ReadingMode.Original
            ? L.T("Las páginas se ven con sus colores originales.")
            : L.T("Modo de lectura cambiado. Solo afecta a la pantalla: el PDF, la impresión y lo que exporte no cambian.");
    }

    private void ReadingMenu_Opened(object sender, RoutedEventArgs e)
    {
        foreach (var item in ((ContextMenu)sender).Items.OfType<MenuItem>()) item.IsChecked = (string)item.Tag == Preferences.Reading.ToString();
    }
}
