using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ThorPdf.App;

/// <summary>Acerca de: autor, versión, licencia y avisos. Los datos salen de los atributos del ensamblado (Directory.Build.props).</summary>
public sealed class AboutWindow : Window
{
    public AboutWindow()
    {
        var asm = typeof(AboutWindow).Assembly;
        string version = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "?";
        string author = asm.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company ?? "";
        string copyright = asm.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? "";

        Title = "Acerca de THOR PDF";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        TextBlock Line(string text, double size = 14, FontWeight? weight = null, double top = 6, double opacity = 1) => new()
        {
            Text = text,
            FontSize = size,
            FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, top, 0, 0),
            Opacity = opacity,
        };

        var licenses = new Button { Content = "Ver avisos de terceros", MinWidth = 160, Margin = new Thickness(0, 0, 8, 0) };
        licenses.Click += (_, _) => OpenLocalFile("THIRD-PARTY-NOTICES.md");
        var close = new Button { Content = "Cerrar", MinWidth = 88, IsCancel = true, IsDefault = true };
        close.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin = new Thickness(24),
            Children =
            {
                Line("THOR PDF", 26, FontWeights.SemiBold, 0),
                Line($"Versión {version}", 14, null, 2, 0.75),
                Line($"Creado por {author}", 15, FontWeights.SemiBold, 18),
                Line(copyright, 13, null, 4, 0.85),
                Line("Lector y editor de PDF de código abierto. Procesa los documentos solo en este equipo, dentro de un motor aislado, sin publicidad, telemetría ni cuentas.", 13, null, 14),
                Line("Componentes de terceros: PDFium (BSD-3-Clause / Apache-2.0) y .NET (MIT).", 12, null, 14, 0.8),
                Line("Las versiones oficiales firmadas usan firma de código gratuita proporcionada por SignPath.io, con certificado de SignPath Foundation.", 12, null, 4, 0.8),
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 20, 0, 0),
                    Children = { licenses, close },
                },
            },
        };
    }

    /// <summary>Abre un archivo propio de la aplicación con el programa predeterminado, solo por acción explícita del usuario.</summary>
    private void OpenLocalFile(string name)
    {
        string path = Path.Combine(AppContext.BaseDirectory, name);
        if (!File.Exists(path))
        {
            MessageBox.Show(this, $"No se encontró {name} junto a la aplicación.", "THOR PDF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
    }
}
