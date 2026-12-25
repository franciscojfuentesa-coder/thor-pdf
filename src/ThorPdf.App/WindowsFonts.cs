using System.IO;
using System.Text;
using System.Windows.Media;
using ThorPdf.Core;
using ThorPdf.Core.Pdf;

namespace ThorPdf.App;

/// <summary>Una fuente de Windows leída, y las letras pedidas que no tiene (vacío: las tiene todas).</summary>
internal sealed record WindowsFont(string Name, byte[] Data, string Missing);

/// <summary>
/// Busca entre las fuentes que trae Windows una que tenga ciertas letras. La lee la ventana porque el motor aislado no tiene acceso a archivos. No instala ni
/// descarga nada.
/// </summary>
internal static class WindowsFonts
{
    // Los cambios sin guardar conservan la fuente que se envió: que todos compartan la misma copia.
    private static readonly Dictionary<string, WeakReference<byte[]>> Shared = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, HashSet<int>> Letters = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Después de las parecidas, las que más letras tienen.</summary>
    private static readonly (string Name, string File)[] Widest = [("Arial", "arial.ttf"), ("Segoe UI", "segoeui.ttf"), ("Segoe UI Symbol", "seguisym.ttf")];

    /// <summary>La primera fuente, de la más parecida a la más general, que tiene todas esas letras; si ninguna, la que tiene más.</summary>
    public static async Task<WindowsFont?> FindAsync(string pdfFontName, bool bold, bool italic, string letters, CancellationToken ct)
    {
        (string Name, string Path, string Missing)? best = null;
        foreach (var (name, file) in FontFallback.Candidates(pdfFontName, bold, italic).Concat(Widest).DistinctBy(c => c.File))
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), file);
            if (LettersOf(path) is not { } has) continue;
            string missing = string.Concat(letters.EnumerateRunes().Where(r => !Rune.IsWhiteSpace(r) && !Rune.IsControl(r) && !(r.IsBmp && has.Contains(r.Value))).Distinct());
            if (best is null || missing.Length < best.Value.Missing.Length) best = (name, path, missing);
            if (missing.Length == 0) break;
        }
        if (best is not { } found) return null;
        try
        {
            if (!Shared.TryGetValue(found.Path, out var shared) || !shared.TryGetTarget(out byte[]? data))
            {
                data = await File.ReadAllBytesAsync(found.Path, ct);
                Shared[found.Path] = new WeakReference<byte[]>(data);
            }
            return new WindowsFont(found.Name, data, found.Missing);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // sin fuente de respaldo: el motor avisará si hace falta
        }
    }

    /// <summary>Lo mismo sin leer el archivo entero, para avisar mientras se escribe.</summary>
    public static (string Name, string Missing)? Name(string letters)
    {
        (string, string)? best = null;
        foreach (var (name, file) in Widest)
        {
            if (LettersOf(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), file)) is not { } has) continue;
            string missing = string.Concat(letters.EnumerateRunes().Where(r => !(r.IsBmp && has.Contains(r.Value))));
            if (best is null || missing.Length < best.Value.Item2.Length) best = (name, missing);
            if (missing.Length == 0) break;
        }
        return best;
    }

    private static HashSet<int>? LettersOf(string path)
    {
        if (Letters.TryGetValue(path, out var known)) return known;
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > Limits.MaxFontBytes) return null;
            return Letters[path] = [.. new GlyphTypeface(new Uri(path)).CharacterToGlyphMap.Keys];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FormatException or ArgumentException)
        {
            return null; // un archivo de fuente dañado: se prueba con la siguiente
        }
    }
}
