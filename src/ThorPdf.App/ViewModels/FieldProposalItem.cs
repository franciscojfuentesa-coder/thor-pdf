using ThorPdf.Core.Ipc;

namespace ThorPdf.App.ViewModels;

/// <summary>
/// Un campo propuesto mientras se revisa «Identificar formularios»: se muestra marcado sobre la página y en la lista,
/// y el usuario puede incluirlo o no, cambiarle el nombre, el tipo y si es obligatorio. Nada se escribe en el
/// documento hasta pulsar «Crear campos».
/// </summary>
public sealed class FieldProposalItem : ObservableObject
{
    public FieldProposalItem(FormFieldProposal p, int pageIndex)
    {
        PageIndex = pageIndex;
        X = p.X; Y = p.Y; W = p.W; H = p.H;
        _kind = p.Kind;
        _name = L.M(p.Name); // «Campo 3» o «Casilla 2» cuando el motor no encontró un texto al lado
        Group = p.Group;
        Option = p.Option;
        _required = p.Required;
    }

    public int PageIndex { get; }
    public float X { get; }
    public float Y { get; }
    public float W { get; }
    public float H { get; }

    /// <summary>Pregunta y respuesta de una opción («Horario preferido» / «Mañana»).</summary>
    public string Group { get; private set; }
    public string Option { get; private set; }

    private FormFieldKind _kind;

    public FormFieldKind Kind
    {
        get => _kind;
        set
        {
            if (!Set(ref _kind, value)) return;
            if (value == FormFieldKind.Radio)
            {
                if (Group.Length == 0) Group = Name;
                if (Option.Length == 0) Option = Name;
            }
            OnPropertyChanged(nameof(KindLabel));
            OnPropertyChanged(nameof(Detail));
            OnPropertyChanged(nameof(Chip));
            OnPropertyChanged(nameof(IsText));
            OnPropertyChanged(nameof(IsCheckBox));
            OnPropertyChanged(nameof(IsRadio));
        }
    }

    public bool IsText { get => _kind == FormFieldKind.Text; set { if (value) Kind = FormFieldKind.Text; } }
    public bool IsCheckBox { get => _kind == FormFieldKind.CheckBox; set { if (value) Kind = FormFieldKind.CheckBox; } }
    public bool IsRadio { get => _kind == FormFieldKind.Radio; set { if (value) Kind = FormFieldKind.Radio; } }

    public string KindLabel => _kind switch
    {
        FormFieldKind.CheckBox => L.T("Casilla"),
        FormFieldKind.Radio => L.T("Opción"),
        _ => L.T("Texto"),
    };

    /// <summary>Segunda línea de la lista: tipo y página.</summary>
    public string Detail => L.F($"{KindLabel} · pág. {PageIndex + 1}");

    /// <summary>Mismo nombre que un campo de otra página: se agrega la página («Nombre (pág. 2)»).</summary>
    public void DistinguishByPage()
    {
        string suffix = L.F($" (pág. {PageIndex + 1})");
        if (_kind == FormFieldKind.Radio)
        {
            Group = (Group.Length > 0 ? Group : _name) + suffix;
            _name = Option.Length > 0 ? $"{Group} · {Option}" : Group;
        }
        else _name += suffix;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Chip));
    }

    private string _name;

    public string Name
    {
        get => _name;
        set
        {
            string v = (value ?? "").Trim();
            if (v.Length > 120) v = v[..120];
            if (!Set(ref _name, v)) return;
            // En una opción, el nombre que se edita es la respuesta; la pregunta se conserva.
            if (_kind == FormFieldKind.Radio)
            {
                string prefix = Group.Length > 0 ? Group + " · " : "";
                Option = v.StartsWith(prefix, StringComparison.Ordinal) ? v[prefix.Length..] : v;
            }
            OnPropertyChanged(nameof(Chip));
        }
    }

    private bool _required;
    public bool Required { get => _required; set => Set(ref _required, value); }

    private bool _included = true;

    public bool Included
    {
        get => _included;
        set { if (Set(ref _included, value)) OnPropertyChanged(nameof(Opacity)); }
    }

    public double Opacity => _included ? 1 : 0.35;

    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }

    /// <summary>Etiqueta sobre el recuadro: «Texto · Nombre».</summary>
    public string Chip => _kind == FormFieldKind.Radio ? L.F($"Opción · {(Option.Length > 0 ? Option : Name)}") : $"{KindLabel} · {Name}";

    public void RefreshLanguage()
    {
        OnPropertyChanged(nameof(KindLabel));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(Chip));
    }

    // Posición en la página mostrada (DIP), recalculada con el zoom.
    private double _left, _top, _width, _height;
    public double Left { get => _left; private set => Set(ref _left, value); }
    public double Top { get => _top; private set => Set(ref _top, value); }
    public double Width { get => _width; private set => Set(ref _width, value); }
    public double Height { get => _height; private set => Set(ref _height, value); }

    public void Layout(double displayWidth, double displayHeight)
    {
        // El recuadro azul queda unos píxeles por fuera del cuadro dibujado para no taparlo.
        const double pad = 3;
        Left = X * displayWidth - pad;
        Top = Y * displayHeight - pad;
        Width = Math.Max(6, W * displayWidth + 2 * pad);
        Height = Math.Max(6, H * displayHeight + 2 * pad);
    }

    public FormFieldProposal ToProposal() => new(_kind, X, Y, W, H,
        _name.Length > 0 ? _name : KindLabel,
        _kind == FormFieldKind.Radio ? (Group.Length > 0 ? Group : _name) : "",
        _kind == FormFieldKind.Radio ? (Option.Length > 0 ? Option : _name) : "",
        _required, PageIndex);
}
