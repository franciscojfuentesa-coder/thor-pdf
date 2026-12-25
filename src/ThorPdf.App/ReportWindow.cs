using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>
/// Informe al terminar una limpieza u ocultación: archivo guardado y, por partes, lo que hay que mirar, lo que se quitó, lo que se
/// conservó, lo comprobado y lo que no se revisó. Devuelve si el usuario quiere abrir la copia.
/// </summary>
public sealed class ReportWindow : Window
{
    internal ReportWindow(string title, string path, ProcessedDocument result)
    {
        Title = title;
        Width = 600;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var list = new StackPanel();
        bool verified = result.Verification is Verification.None or Verification.Complete;
        if (result.Verification != Verification.None)
        {
            var status = new TextBlock { Text = StatusOf(result.Verification), FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
            AutomationProperties.SetHeadingLevel(status, AutomationHeadingLevel.Level1);
            if (!verified) status.Foreground = ThemeBrushes.Danger;
            list.Children.Add(status);
        }
        bool classified = result.Notes.Length > 0 && result.Sections.Length == result.Notes.Length;
        if (classified)
        {
            foreach (var section in Enum.GetValues<NoteSection>())
            {
                var notes = result.Notes.Where((_, i) => result.Sections[i] == section).ToList();
                // Sin una verificación completa no se muestra nada como comprobado, aunque el motor lo mande.
                if (notes.Count == 0 || (section == NoteSection.Checked && !verified)) continue;
                var heading = new TextBlock { Text = HeadingOf(section), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 12, 0, 0), TextWrapping = TextWrapping.Wrap };
                AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
                if (section == NoteSection.Attention) heading.Foreground = ThemeBrushes.Danger;
                list.Children.Add(heading);
                foreach (string note in notes) list.Children.Add(Line(note, section == NoteSection.Attention));
            }
        }
        else
        {
            foreach (string note in result.Notes) list.Children.Add(Line(note, note.StartsWith("ATENCIÓN", StringComparison.Ordinal) || note.StartsWith("Aviso", StringComparison.Ordinal)));
        }

        var open = new Button { Content = L.T("Abrir la copia"), IsDefault = true, MinWidth = 120, Margin = new Thickness(0, 0, 8, 0) };
        open.Click += (_, _) => DialogResult = true;
        var close = new Button { Content = L.T("Cerrar"), IsCancel = true, MinWidth = 88 };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = L.T("Archivo guardado:"), FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = path, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 10) },
                list,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0),
                    Children = { open, close },
                },
            },
        };
    }

    private static TextBlock Line(string note, bool alert)
    {
        var line = new TextBlock
        {
            Text = "• " + L.M(note),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
            FontWeight = alert ? FontWeights.SemiBold : FontWeights.Normal,
        };
        if (alert) line.Foreground = ThemeBrushes.Danger; // el texto normal toma el color del tema (claro u oscuro)
        return line;
    }

    internal static string StatusOf(Verification verification) => verification switch
    {
        Verification.Complete => L.T("Verificación completa"),
        Verification.Partial => L.T("Verificación parcial: no se pudo revisar todo"),
        _ => L.T("Verificación fallida: no comparta la copia sin revisarla"),
    };

    /// <summary>«Comprobado» se limita a lo que se buscó: ninguna revisión puede asegurar que no quede nada.</summary>
    internal static string HeadingOf(NoteSection section) => section switch
    {
        NoteSection.Attention => L.T("Revise esto antes de compartir"),
        NoteSection.Removed => L.T("Se quitó"),
        NoteSection.Kept => L.T("Se conservó"),
        NoteSection.Checked => L.T("Se comprobó en la copia"),
        _ => L.T("No se revisó"),
    };

    public static bool Show(Window owner, string title, string path, ProcessedDocument result) =>
        new ReportWindow(title, path, result) { Owner = owner }.ShowDialog() == true;
}
