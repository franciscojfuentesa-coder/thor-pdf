namespace ThorPdf.Core.Pdf;

/// <summary>
/// Fuente de Windows para escribir letras que la fuente original del PDF no tiene (editar texto). Primero la misma
/// familia si Windows la trae (Palatino Linotype, Georgia, Calibri, Verdana, Segoe UI, Tahoma), y si no Arial, Times
/// New Roman o Courier New según el estilo, con su negrita y cursiva. Todas permiten incrustarse en un PDF y cubren el
/// español completo (tildes, ñ, ¿¡, «», €).
/// </summary>
public static class FontFallback
{
    // Familia → archivos normal, negrita, cursiva y negrita cursiva en la carpeta Fonts de Windows.
    private static readonly (string Key, string Name, string[] Files)[] Families =
    [
        ("PALATINO", "Palatino Linotype", ["pala.ttf", "palab.ttf", "palai.ttf", "palabi.ttf"]),
        ("GEORGIA", "Georgia", ["georgia.ttf", "georgiab.ttf", "georgiai.ttf", "georgiaz.ttf"]),
        ("CALIBRI", "Calibri", ["calibri.ttf", "calibrib.ttf", "calibrii.ttf", "calibriz.ttf"]),
        ("VERDANA", "Verdana", ["verdana.ttf", "verdanab.ttf", "verdanai.ttf", "verdanaz.ttf"]),
        ("SEGOE", "Segoe UI", ["segoeui.ttf", "segoeuib.ttf", "segoeuii.ttf", "segoeuiz.ttf"]),
        ("TAHOMA", "Tahoma", ["tahoma.ttf", "tahomabd.ttf", "tahoma.ttf", "tahomabd.ttf"]),
    ];

    /// <summary>Fuentes posibles, de la más parecida a la más general; se usa la primera que exista en el equipo.</summary>
    public static IEnumerable<(string Name, string File)> Candidates(string pdfFontName, bool bold, bool italic)
    {
        string n = pdfFontName.ToUpperInvariant();
        int style = (bold ? 1 : 0) + (italic ? 2 : 0);
        string label = bold && italic ? " negrita cursiva" : bold ? " negrita" : italic ? " cursiva" : "";
        foreach (var (key, name, files) in Families)
        {
            if (n.Contains(key, StringComparison.Ordinal)) yield return (name + label, files[style]);
        }
        yield return For(pdfFontName, bold, italic);
    }

    /// <summary>La fuente general: Arial, Times New Roman o Courier New.</summary>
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
