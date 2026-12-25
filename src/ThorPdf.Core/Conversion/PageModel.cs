using ThorPdf.Core.Ipc;

namespace ThorPdf.Core.Conversion;

/// <summary>Rectángulo en puntos, desde la esquina superior izquierda de la página.</summary>
public readonly record struct Box(float X0, float Y0, float X1, float Y1)
{
    public float Width => X1 - X0;
    public float Height => Y1 - Y0;
    public float Area => Math.Max(0, Width) * Math.Max(0, Height);
    public float CenterX => (X0 + X1) / 2;
    public float CenterY => (Y0 + Y1) / 2;

    public Box Join(Box o) => new(Math.Min(X0, o.X0), Math.Min(Y0, o.Y0), Math.Max(X1, o.X1), Math.Max(Y1, o.Y1));
    public Box Cut(Box o) => new(Math.Max(X0, o.X0), Math.Max(Y0, o.Y0), Math.Min(X1, o.X1), Math.Min(Y1, o.Y1));
    public Box Grow(float by) => new(X0 - by, Y0 - by, X1 + by, Y1 + by);
    public bool Touches(Box o) => X0 <= o.X1 && o.X0 <= X1 && Y0 <= o.Y1 && o.Y0 <= Y1;
    public bool Has(float x, float y) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1;

    public static Box Of(IEnumerable<Box> boxes)
    {
        Box? all = null;
        foreach (var b in boxes) all = all?.Join(b) ?? b;
        return all ?? default;
    }
}

public enum TextAlign { Left, Center, Right, Justify }

/// <summary>Un trozo de texto con un mismo aspecto. <paramref name="Back"/>: color de fondo, o −1. <paramref name="Raise"/>: 1 superíndice, −1 subíndice.</summary>
public sealed record TextRun(string Text, ContentStyle Style, float Size, bool Underline = false, bool Strike = false, int Back = -1, int Raise = 0, string? Link = null, PageField Field = PageField.None);

/// <summary>Un número que Word calcula solo.</summary>
public enum PageField { None, Page, Total }

public enum ListKind { Bullet, Decimal, LowerLetter, UpperLetter, LowerRoman, UpperRoman }

/// <summary>El comienzo de un elemento de lista: «•», «1.», «b)», «(iv)». <paramref name="Prefix"/> y <paramref name="Suffix"/> rodean al número.</summary>
public sealed record ListMark(ListKind Kind, int Value, string Prefix, string Suffix, string Text);

/// <summary>Algo de la página con su lugar.</summary>
public abstract class PageBlock
{
    public required Box Box { get; set; }
}

public sealed class ParagraphBlock : PageBlock
{
    public required List<TextRun> Runs { get; init; }
    public required float Size { get; init; }

    /// <summary>Distancia entre líneas, de base a base.</summary>
    public required float Pitch { get; init; }
    public required float FirstBaseline { get; init; }
    public required float LastBaseline { get; init; }
    public int Lines { get; init; } = 1;
    public TextAlign Align { get; set; }

    /// <summary>Dónde empiezan la primera línea y las demás, y dónde terminan.</summary>
    public required float FirstX { get; init; }
    public required float LeftX { get; init; }
    public required float RightX { get; init; }
    public ListMark? Mark { get; init; }

    /// <summary>Posiciones de los tabuladores, si los tiene.</summary>
    public float[] Tabs { get; init; } = [];

    /// <summary>1 a 3 si es un título.</summary>
    public int Heading { get; set; }

    /// <summary>El principio de cada línea en el texto, para «conservar diseño».</summary>
    public int[] LineStarts { get; init; } = [];
    public string Text => string.Concat(Runs.Select(r => r.Text));
}

public sealed class TableCell
{
    public required int Row { get; init; }
    public required int Column { get; init; }
    public int RowSpan { get; init; } = 1;
    public int ColumnSpan { get; init; } = 1;
    public required Box Box { get; init; }
    public required List<PageBlock> Blocks { get; init; }
    public int Back { get; init; } = -1;

    /// <summary>Qué bordes se ven: izquierdo, superior, derecho, inferior.</summary>
    public (bool Left, bool Top, bool Right, bool Bottom) Borders { get; init; }
    public string Text => string.Join("\n", Blocks.OfType<ParagraphBlock>().Select(p => p.Text));
    public TextAlign Align => Blocks.OfType<ParagraphBlock>().FirstOrDefault()?.Align ?? TextAlign.Left;
}

public enum TableKind
{
    /// <summary>Con líneas dibujadas.</summary>
    Ruled,

    /// <summary>Datos en filas y columnas, sin líneas.</summary>
    Open,

    /// <summary>No es una tabla: cosas puestas una al lado de la otra.</summary>
    Layout,

    /// <summary>Un recuadro con texto.</summary>
    Panel,
}

public sealed class TableBlock : PageBlock
{
    public required TableKind Kind { get; init; }

    /// <summary>Los límites de las columnas y las filas: uno más que la cantidad.</summary>
    public required float[] Xs { get; init; }
    public required float[] Ys { get; init; }
    public required List<TableCell> Cells { get; init; }
    public int BorderRgb { get; init; }
    public int Columns => Xs.Length - 1;
    public int Rows => Ys.Length - 1;
    public bool IsData => Kind is TableKind.Ruled or TableKind.Open;
}

public enum FigurePlace
{
    /// <summary>En su propio renglón.</summary>
    Inline,

    /// <summary>En un lugar fijo de la página, junto al texto.</summary>
    Floating,

    /// <summary>Detrás del texto.</summary>
    Behind,
}

/// <summary>Una zona que se dibuja como imagen. <see cref="Labels"/>: el texto que quedó dentro del dibujo.</summary>
public sealed class FigureBlock : PageBlock
{
    public FigurePlace Place { get; set; }
    public bool WithText { get; set; }

    /// <summary>El color, si es solo un fondo liso; si no, −1.</summary>
    public int Plain { get; init; } = -1;

    /// <summary>Un sello, una firma u otro comentario puesto sobre la página.</summary>
    public bool Overlay { get; init; }
    public string Labels { get; set; } = "";

    /// <summary>La resolución de la imagen más fina que contiene; 0 si solo hay dibujos.</summary>
    public float Dpi { get; init; }

    /// <summary>La imagen ya preparada. Null: no se veía nada, o no se incluyó.</summary>
    public PictureData? Picture { get; set; }
}

public sealed record PictureData(byte[] Data, bool IsJpeg);

/// <summary>Una línea que separa partes del texto.</summary>
public sealed class RuleBlock : PageBlock
{
    public int Rgb { get; init; }
}

/// <summary>Texto en varias columnas.</summary>
public sealed class ColumnsBlock : PageBlock
{
    public required List<List<PageBlock>> Columns { get; init; }
    public required float[] Lefts { get; init; }
    public required float[] Rights { get; init; }
}

/// <summary>Texto girado, como el de un margen o una marca de agua: nunca se mezcla con los párrafos.</summary>
public sealed class RotatedText : PageBlock
{
    public required List<TextRun> Runs { get; init; }
    public required int Angle { get; init; }

    /// <summary>Las letras van derechas, una debajo de otra: la distancia entre ellas. Cero, escrito de corrido.</summary>
    public float Stacked { get; init; }
}

public enum PageKind
{
    Text,

    /// <summary>Sin texto: va como imagen.</summary>
    Picture,
    Blank,

    /// <summary>El texto viene de un reconocimiento (OCR) sobre la imagen de la página.</summary>
    Recognized,
}

public sealed class PageModel
{
    public required int Index { get; init; }
    public required float Width { get; init; }
    public required float Height { get; init; }
    public required PageKind Kind { get; set; }
    public List<PageBlock> Blocks { get; init; } = [];

    /// <summary>Lo que se repite arriba y abajo de las páginas, fuera de los párrafos.</summary>
    public List<ParagraphBlock> Header { get; init; } = [];
    public List<ParagraphBlock> Footer { get; init; } = [];

    /// <summary>Imágenes en un lugar fijo o detrás del texto.</summary>
    public List<FigureBlock> Fixed { get; init; } = [];
    public List<RotatedText> Rotated { get; init; } = [];
    public int Covered { get; set; }
    public bool Truncated { get; init; }

    /// <summary>Todo lo que hay, también dentro de tablas y columnas, en orden de lectura.</summary>
    public IEnumerable<PageBlock> All() => Walk(Blocks).Concat(Fixed);

    public static IEnumerable<PageBlock> Walk(IEnumerable<PageBlock> blocks)
    {
        foreach (var b in blocks)
        {
            yield return b;
            var inside = b switch
            {
                TableBlock t => t.Cells.SelectMany(c => c.Blocks),
                ColumnsBlock c => c.Columns.SelectMany(x => x),
                _ => [],
            };
            foreach (var x in Walk(inside)) yield return x;
        }
    }
}
