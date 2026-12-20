namespace ThorPdf.Core.Pdf;

/// <summary>
/// Fuente de Windows para escribir letras que la fuente original del PDF no tiene (editar texto): Arial, Times New Roman
/// o Courier New según el nombre de la original, con su negrita y cursiva. Estas fuentes permiten incrustarse en un PDF
/// y cubren el español completo (tildes, ñ, ¿¡, «», €).
/// </summary>
public static class FontFallback
{
    public static (string Name, string File) For(string pdfFontName, bool bold, bool italic)
    {
        string n = pdfFontName.ToUpperInvariant();
        bool mono = n.Contains("COURIER", StringComparison.Ordinal) || n.Contains("MONO", StringComparison.Ordinal) || n.Contains("CONSOL", StringComparison.Ordinal);
        bool serif = !mono && (n.Contains("TIMES", StringComparison.Ordinal) || (n.Contains("SERIF", StringComparison.Ordinal) && !n.Contains("SANS", StringComparison.Ordinal)) ||
                               n.Contains("GEORGIA", StringComparison.Ordinal) || n.Contains("GARAMOND", StringComparison.Ordinal) ||
                               n.Contains("CAMBRIA", StringComparison.Ordinal) || n.Contains("BOOK", StringComparison.Ordinal) ||
                               n.Contains("PALATINO", StringComparison.Ordinal));
        string style = bold && italic ? "bi" : bold ? "bd" : italic ? "i" : "";
        string label = bold && italic ? " negrita cursiva" : bold ? " negrita" : italic ? " cursiva" : "";
        if (mono) return ("Courier New" + label, $"cour{style}.ttf");
        if (serif) return ("Times New Roman" + label, $"times{style}.ttf");
        return ("Arial" + label, $"arial{style}.ttf");
    }
}
