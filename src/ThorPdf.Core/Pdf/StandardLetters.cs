namespace ThorPdf.Core.Pdf;

/// <summary>Las letras de las fuentes estándar del PDF con la codificación de Windows: ASCII, Latin-1 y unas pocas más. Con ellas se dibujan los cuadros de texto.</summary>
public static class StandardLetters
{
    private const string Extra = "€‚ƒ„…†‡ˆ‰Š‹ŒŽ‘’“”•–—˜™š›œžŸ";

    public static bool Has(char c) => c is >= ' ' and <= '~' or >= '\u00A0' and <= '\u00FF' || Extra.Contains(c, StringComparison.Ordinal);

    /// <summary>Las que no tienen, sin repetir y en orden. Los espacios y saltos de línea no se dibujan: no faltan.</summary>
    public static string Missing(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return string.Concat(text.EnumerateRunes().Where(r => !System.Text.Rune.IsWhiteSpace(r) && !System.Text.Rune.IsControl(r) && !(r.IsBmp && Has((char)r.Value))).Distinct());
    }
}
