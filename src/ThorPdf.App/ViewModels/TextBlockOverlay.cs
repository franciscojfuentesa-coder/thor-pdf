using System.Windows.Media;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App.ViewModels;

/// <summary>
/// Párrafo editable marcado sobre la página en «Editar texto». Al hacer clic se convierte en un cuadro donde se escribe
/// libremente: el texto se acomoda solo dentro del ancho del párrafo, como en Word, con una fuente parecida a la del PDF.
/// </summary>
public sealed class TextBlockOverlay : ObservableObject
{
    public TextBlockOverlay(TextBlockInfo info, int pageIndex)
    {
        Info = info;
        PageIndex = pageIndex;
        _editText = info.Text;
        PreviewFont = new FontFamily(WpfFamily(info.FontName));
        Foreground = new SolidColorBrush(Color.FromRgb((byte)(info.Rgb >> 16), (byte)(info.Rgb >> 8), (byte)info.Rgb));
        Foreground.Freeze();
    }

    public TextBlockInfo Info { get; }
    public int PageIndex { get; }
    public FontFamily PreviewFont { get; }
    public SolidColorBrush Foreground { get; }
    public System.Windows.FontWeight PreviewWeight => Info.Bold ? System.Windows.FontWeights.Bold : System.Windows.FontWeights.Normal;
    public System.Windows.FontStyle PreviewStyle => Info.Italic ? System.Windows.FontStyles.Italic : System.Windows.FontStyles.Normal;

    private bool _isEditing;
    public bool IsEditing { get => _isEditing; set => Set(ref _isEditing, value); }

    private string _editText;
    public string EditText { get => _editText; set => Set(ref _editText, value ?? ""); }

    // Posición en la página mostrada (DIP) y tamaño de letra de la vista previa, recalculados con el zoom.
    private double _left, _top, _width, _height, _fontSize;
    public double Left { get => _left; private set => Set(ref _left, value); }
    public double Top { get => _top; private set => Set(ref _top, value); }
    public double Width { get => _width; private set => Set(ref _width, value); }
    public double Height { get => _height; private set => Set(ref _height, value); }
    public double PreviewFontSize { get => _fontSize; private set => Set(ref _fontSize, value); }

    /// <summary>Texto nuevo (Agregar texto): todavía no es un párrafo del documento.</summary>
    public bool IsNew => Info.Id < 0;

    private bool _isDragging;
    public bool IsDragging { get => _isDragging; set => Set(ref _isDragging, value); }

    /// <summary>Mientras se arrastra: la posición sigue al mouse (en DIP).</summary>
    public void MoveTo(double left, double top)
    {
        Left = left;
        Top = top;
    }

    public const double Pad = 3;

    public void Layout(double displayWidth, double displayHeight, double pixelsPerPoint)
    {
        const double pad = Pad;
        Left = Info.X * displayWidth - pad;
        Top = Info.Y * displayHeight - pad;
        Width = Math.Max(12, Info.W * displayWidth + 2 * pad);
        Height = Math.Max(8, Info.H * displayHeight + 2 * pad);
        PreviewFontSize = Math.Max(4, Info.FontSize * pixelsPerPoint);
    }

    /// <summary>Familia de Windows más parecida al nombre de la fuente del PDF (solo para la vista mientras se escribe).</summary>
    internal static string WpfFamily(string pdfName)
    {
        string n = pdfName.ToUpperInvariant();
        if (n.Contains("COURIER", StringComparison.Ordinal) || n.Contains("MONO", StringComparison.Ordinal)) return "Courier New";
        if (n.Contains("TIMES", StringComparison.Ordinal)) return "Times New Roman";
        if (n.Contains("CALIBRI", StringComparison.Ordinal)) return "Calibri";
        if (n.Contains("CAMBRIA", StringComparison.Ordinal)) return "Cambria";
        if (n.Contains("GEORGIA", StringComparison.Ordinal)) return "Georgia";
        if (n.Contains("VERDANA", StringComparison.Ordinal)) return "Verdana";
        if (n.Contains("TAHOMA", StringComparison.Ordinal)) return "Tahoma";
        if (n.Contains("SEGOE", StringComparison.Ordinal)) return "Segoe UI";
        if (n.Contains("CONSOL", StringComparison.Ordinal)) return "Consolas";
        if (n.Contains("GARAMOND", StringComparison.Ordinal)) return "Garamond";
        if (n.Contains("SERIF", StringComparison.Ordinal) && !n.Contains("SANS", StringComparison.Ordinal)) return "Times New Roman";
        return "Arial";
    }
}
