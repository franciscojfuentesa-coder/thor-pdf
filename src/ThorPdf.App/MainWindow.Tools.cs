using System.Windows;
using System.Windows.Input;
using ThorPdf.App.ViewModels;

namespace ThorPdf.App;

/// <summary>Barra de herramientas: qué se puede usar ahora, por qué no lo demás y qué herramienta está en uso.</summary>
public partial class MainWindow
{
    private ToolRow[] _toolRows = [];
    private EventHandler? _requery; // CommandManager solo guarda una referencia débil

    private void InitTools()
    {
        _toolRows = [.. ToolBars.Children.OfType<ToolRow>()];
        _requery = (_, _) => UpdateTools();
        CommandManager.RequerySuggested += _requery;
        Closed += (_, _) => CommandManager.RequerySuggested -= _requery;
        UpdateTools();
    }

    /// <summary>Se llama con cada cambio que puede afectar a las herramientas: solo toca los botones que cambian.</summary>
    private void UpdateTools()
    {
        var reasons = new Dictionary<(ToolNeed, bool), string>();
        foreach (var row in _toolRows)
        {
            foreach (var button in row.Buttons)
            {
                // Los que tienen comando se activan solos (HasDocument_CanExecute…); aquí se explica por qué no.
                bool command = button.Command is not null;
                var need = Tool.GetNeeds(button);
                if (!reasons.TryGetValue((need, command), out string? why)) reasons[(need, command)] = why = WhyNot(need, command);
                if (Tool.GetWhy(button) != why) Tool.SetWhy(button, why);
                if (!command && button.IsEnabled != (why.Length == 0)) button.IsEnabled = why.Length == 0;
                bool active = Tool.GetId(button) is { Length: > 0 } id && IsInUse(id);
                if (Tool.GetIsActive(button) != active)
                {
                    Tool.SetIsActive(button, active);
                    System.Windows.Automation.AutomationProperties.SetItemStatus(button, active ? L.T("En uso") : "");
                }
            }
        }
    }

    private bool IsInUse(string id) => id switch
    {
        "texto" => InTextEdit,
        "imagenes" => InImageEdit,
        "campos" => InFormReview,
        "nota" => _tool == AnnotTool.Note,
        "cuadro" => _tool == AnnotTool.FreeText,
        "dibujo" => _tool == AnnotTool.Ink,
        "formas" => _tool is AnnotTool.Rectangle or AnnotTool.Ellipse or AnnotTool.Arrow or AnnotTool.Line,
        "sello" => _tool == AnnotTool.Stamp,
        "firma" => _tool == AnnotTool.Signature,
        "ocultar" => _tool == AnnotTool.Redact,
        "sin-comentarios" => Current is { HideComments: true },
        _ => false,
    };

    /// <summary>Por qué no se puede usar ahora una herramienta; vacío si se puede.</summary>
    private string WhyNot(ToolNeed need, bool command)
    {
        if (need == ToolNeed.None) return "";
        if (Current is not { } doc)
        {
            return _documents.Count == 0 ? L.T("No disponible: abra primero un PDF.") : L.T("No disponible: elija la pestaña de un documento.");
        }
        if (!doc.IsLoaded) return doc.HasError ? L.T("No disponible: el documento no se pudo abrir.") : L.T("No disponible: el documento todavía se está abriendo.");
        if (doc.EngineStopped && !command) return L.T("No disponible: el motor de este documento se detuvo. Pulse «Reabrir documento».");
        return need switch
        {
            ToolNeed.Edit when doc.IsEncrypted => L.T("No disponible: el documento está protegido. Quite primero la contraseña (Proteger → Quitar contraseña)."),
            ToolNeed.Edit when !doc.CanAnnotate => L.T("No disponible: el autor de este PDF no permite modificarlo."),
            ToolNeed.Annotate when !doc.CanAnnotate => L.T("No disponible: el autor de este PDF no permite agregar comentarios."),
            ToolNeed.Convert when !doc.CanCopy => L.T("No disponible: el autor de este PDF no permite copiar su contenido. Con la contraseña de permisos, guarde antes una copia sin protección (Proteger → Quitar contraseña)."),
            ToolNeed.Selection when !doc.HasMarkableSelection => L.T("No disponible: seleccione primero texto de la página."),
            ToolNeed.Undo when !doc.CanUndo => L.T("No disponible: no hay cambios para deshacer."),
            ToolNeed.Redo when !doc.CanRedo => L.T("No disponible: no hay nada que rehacer."),
            ToolNeed.Encrypted when !doc.IsEncrypted => L.T("No disponible: este documento no tiene contraseña."),
            ToolNeed.Marks when doc.RedactionCount == 0 => L.T("No disponible: no hay zonas marcadas."),
            _ => "",
        };
    }

    /// <summary>El buscador cede su lugar a las categorías: también ellas quedan siempre en una fila.</summary>
    private void ToolBars_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        double tabs = RibbonTabs.Children.OfType<FrameworkElement>().Sum(t => t.DesiredSize.Width);
        FindButton.Width = Math.Clamp(ToolBars.ActualWidth - tabs - 32, 36, 280);
    }

    /// <summary>Anota cuánto comparte cada nombre con los de las otras pestañas, para recortarlos sin que se confundan.</summary>
    private void UpdateTabNames()
    {
        foreach (var doc in _documents)
        {
            // Compartir una o dos palabras cortas no confunde a nadie.
            int shared = _documents.Where(d => d != doc).Select(d => TabName.SharedStart(d.Title, doc.Title)).DefaultIfEmpty(0).Max();
            doc.SharedTitleStart = shared >= 6 ? shared : 0;
        }
    }
}
