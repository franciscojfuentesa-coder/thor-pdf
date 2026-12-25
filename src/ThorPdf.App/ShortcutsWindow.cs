using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ThorPdf.App;

/// <summary>Consulta de los atajos de teclado (Ctrl+F1).</summary>
internal sealed class ShortcutsWindow : Window
{
    /// <summary>Las teclas se escriben en español y se traducen por partes: «Ctrl+Mayús+S» es «Ctrl+Shift+S».</summary>
    internal static (string Group, (string Keys, string Action)[] Items)[] Groups =>
    [
        (L.T("Leer"),
        [
            ("↑ / ↓", L.T("Desplazar")), ("← / →", L.T("Página anterior o siguiente")),
            ("AvPág / Espacio", L.T("Avanzar una pantalla")), ("RePág / Mayús+Espacio", L.T("Retroceder una pantalla")),
            ("Inicio / Fin", L.T("Primera o última página")), ("Ctrl+G", L.T("Ir a una página")),
            ("Alt+← / Alt+→", L.T("Volver a donde estaba, o ir adelante (también con los botones laterales del mouse)")),
        ]),
        (L.T("Ver"),
        [
            ("Ctrl++ / Ctrl+−", L.T("Ampliar o reducir (también Ctrl+rueda)")), ("Ctrl+0", L.T("Ajustar a la página")), ("Ctrl+1", L.T("Tamaño real")),
            ("Ctrl+2", L.T("Ajustar al ancho")), ("Ctrl+R / Ctrl+Mayús+R", L.T("Girar la vista a la derecha o a la izquierda")),
            ("F4", L.T("Contraer o desplegar el panel lateral")), ("F11", L.T("Pantalla completa (Esc para salir)")),
        ]),
        (L.T("Documentos"),
        [
            ("Ctrl+O", L.T("Abrir PDF")), ("Ctrl+S", L.T("Guardar")), ("Ctrl+Mayús+S", L.T("Guardar como")), ("Ctrl+P", L.T("Imprimir")),
            ("Ctrl+D", L.T("Propiedades del documento")), ("Ctrl+T", L.T("Inicio y archivos recientes")), ("Ctrl+Tab / Ctrl+Mayús+Tab", L.T("Pestaña siguiente o anterior")),
            ("Ctrl+W", L.T("Cerrar la pestaña (también con el botón central del mouse)")), ("Ctrl+Mayús+T", L.T("Volver a abrir la última pestaña cerrada")),
            ("Ctrl+Mayús+RePág / Ctrl+Mayús+AvPág", L.T("Mover la pestaña (también arrastrándola)")),
        ]),
        (L.T("Buscar y copiar"),
        [
            ("Ctrl+F", L.T("Buscar en el documento")), ("F3 / Mayús+F3", L.T("Coincidencia siguiente o anterior")),
            ("Ctrl+C", L.T("Copiar el texto seleccionado")), ("Ctrl+Mayús+C", L.T("Copiar el texto de la página")),
        ]),
        (L.T("Comentar y editar"),
        [
            ("Ctrl+Mayús+H", L.T("Resaltar")), ("Ctrl+Mayús+U", L.T("Subrayar")), ("Ctrl+Mayús+X", L.T("Tachar")), ("Ctrl+Mayús+N", L.T("Nota adhesiva")),
            ("Ctrl+Mayús+D", L.T("Dibujo a mano alzada")), ("Ctrl+Mayús+O", L.T("Organizar páginas")), ("Ctrl+Enter", L.T("Aplicar el párrafo que se está editando")),
            ("Flechas / Mayús+Flechas", L.T("Mover la imagen elegida 0,5 o 5 mm")), ("Ctrl+Z", L.T("Deshacer")), ("Ctrl+Y / Ctrl+Mayús+Z", L.T("Rehacer un comentario deshecho")), ("Esc", L.T("Terminar o cancelar la herramienta actual")),
        ]),
        ("THOR PDF",
        [
            ("Ctrl+,", L.T("Preferencias")), ("Ctrl+F1", L.T("Esta ventana")), ("F1", L.T("Acerca de THOR PDF")),
        ]),
    ];

    internal static string KeyText(string keys) => !L.IsTranslated ? keys : keys
        .Replace("Mayús", L.T("Mayús"), StringComparison.Ordinal).Replace("Espacio", L.T("Espacio"), StringComparison.Ordinal)
        .Replace("RePág", L.T("RePág"), StringComparison.Ordinal).Replace("AvPág", L.T("AvPág"), StringComparison.Ordinal)
        .Replace("Flechas", L.T("Flechas"), StringComparison.Ordinal)
        .Replace("Inicio", L.T("Inicio (tecla)"), StringComparison.Ordinal).Replace("Fin", L.T("Fin (tecla)"), StringComparison.Ordinal);

    public ShortcutsWindow()
    {
        Title = L.T("Atajos de teclado");
        Width = 860;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Thor.Base");
        SetResourceReference(ForegroundProperty, "Thor.Text");

        var close = new Button { Content = L.T("Cerrar"), MinWidth = 96, IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();
        var buttons = new Border { Padding = new Thickness(20, 12, 20, 14), Child = close };
        DockPanel.SetDock(buttons, Dock.Bottom);

        var left = new StackPanel();
        var right = new StackPanel { Margin = new Thickness(16, 0, 0, 0) };
        var groups = Groups;
        for (int i = 0; i < groups.Length; i++) (i is 0 or 1 or 3 ? left : right).Children.Add(Card(groups[i].Group, groups[i].Items));
        var columns = new Grid { Margin = new Thickness(20, 16, 20, 4), ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() }, Children = { left, right } };
        Grid.SetColumn(right, 1);
        Content = new DockPanel { Children = { buttons, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = columns, Focusable = true } } };
    }

    private static Border Card(string title, (string Keys, string Action)[] items)
    {
        var heading = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level2);
        var panel = new StackPanel { Children = { heading } };
        foreach (var (keys, action) in items)
        {
            var key = new TextBlock { Text = KeyText(keys), FontSize = 12, FontWeight = FontWeights.SemiBold };
            key.SetResourceReference(TextBlock.ForegroundProperty, "Thor.Text");
            var chip = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 2, 7, 3), Child = key, VerticalAlignment = VerticalAlignment.Center };
            chip.SetResourceReference(Border.BackgroundProperty, "Thor.Field");
            DockPanel.SetDock(chip, Dock.Right);
            panel.Children.Add(new DockPanel
            {
                Margin = new Thickness(0, 3, 0, 3),
                Children = { chip, new TextBlock { Text = action, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) } },
            });
        }
        var card = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 12), BorderThickness = new Thickness(1), Child = panel };
        card.SetResourceReference(Border.BackgroundProperty, "Thor.Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Thor.Border");
        return card;
    }
}
