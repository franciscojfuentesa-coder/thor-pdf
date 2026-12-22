using System.Windows;
using System.Windows.Controls;
using ThorPdf.Core;

namespace ThorPdf.App;

/// <summary>Pide el texto de una nota adhesiva.</summary>
public sealed class NoteDialog : Window
{
    private readonly TextBox _text = new()
    {
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        MinHeight = 120,
        Width = 380,
        MaxLength = Limits.MaxNoteChars,
    };

    private NoteDialog()
    {
        Title = L.T("Nota adhesiva");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        System.Windows.Automation.AutomationProperties.SetName(_text, L.T("Texto de la nota"));

        var ok = new Button { Content = L.T("Añadir nota"), IsDefault = false, MinWidth = 100, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) =>
        {
            if (_text.Text.Trim().Length > 0) DialogResult = true;
        };
        var cancel = new Button { Content = L.T("Cancelar"), IsCancel = true, MinWidth = 88 };
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = L.T("Texto de la nota (Ctrl+Enter para añadir):"), Margin = new Thickness(0, 0, 0, 6) },
                _text,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 12, 0, 0),
                    Children = { ok, cancel },
                },
            },
        };
        _text.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0 && _text.Text.Trim().Length > 0)
            {
                DialogResult = true;
            }
        };
        Loaded += (_, _) => _text.Focus();
    }

    public static string? Ask(Window owner)
    {
        var dialog = new NoteDialog { Owner = owner };
        return dialog.ShowDialog() == true ? dialog._text.Text.Trim() : null;
    }
}
