using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>Propiedades y metadatos del documento. Los valores se pueden seleccionar y copiar.</summary>
public sealed class PropertiesWindow : Window
{
    public PropertiesWindow(DocumentViewModel doc, DocumentProperties properties)
    {
        Title = L.F($"Propiedades — {doc.Title}");
        Width = 620;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var rows = new List<(string Name, string Value)>
        {
            (L.T("Archivo"), doc.FilePath),
            (L.T("Tamaño"), FormatSize(doc.FileSize)),
        };
        rows.AddRange(properties.Entries.Select(e => (L.M(e.Name), string.IsNullOrWhiteSpace(e.Value) ? "—" : DateFields.Contains(e.Name) ? Dates.FromPdf(e.Value) : InfoFields.Contains(e.Name) ? e.Value : L.M(e.Value))));

        var grid = new Grid { Margin = new Thickness(16) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < rows.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = new TextBlock { Text = rows[i].Name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 16, 4) };
            var value = new TextBox
            {
                Text = rows[i].Value,
                IsReadOnly = true,
                BorderThickness = new Thickness(0),
                Background = System.Windows.Media.Brushes.Transparent,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 2),
            };
            System.Windows.Automation.AutomationProperties.SetName(value, rows[i].Name);
            Grid.SetRow(name, i);
            Grid.SetRow(value, i);
            Grid.SetColumn(value, 1);
            grid.Children.Add(name);
            grid.Children.Add(value);
        }

        var close = new Button { Content = L.T("Cerrar"), IsCancel = true, IsDefault = true, MinWidth = 88, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 0, 16, 16) };
        close.Click += (_, _) => Close();

        var root = new DockPanel();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);
        root.Children.Add(new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
    }

    /// <summary>Datos escritos por el autor del PDF: se muestran tal cual.</summary>
    private static readonly HashSet<string> InfoFields = ["Título", "Autor", "Asunto", "Palabras clave", "Aplicación de origen", "Generador PDF"];

    /// <summary>Fechas del documento, en el formato de este equipo.</summary>
    private static readonly HashSet<string> DateFields = ["Fecha de creación", "Fecha de modificación"];

    private static string FormatSize(long bytes)
    {
        var c = CultureInfo.CurrentCulture;
        return bytes switch
        {
            < 1024 => string.Format(c, "{0} bytes", bytes),
            < 1024 * 1024 => string.Format(c, "{0:0.#} KB ({1:N0} bytes)", bytes / 1024.0, bytes),
            _ => string.Format(c, "{0:0.##} MB ({1:N0} bytes)", bytes / (1024.0 * 1024.0), bytes),
        };
    }
}
