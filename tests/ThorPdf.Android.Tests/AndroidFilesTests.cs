using System.Text.Json;
using System.Text.RegularExpressions;
using ThorPdf.Movil;
using Xunit;

namespace ThorPdf.Android.Tests;

/// <summary>Lo que no debe cambiar sin que nadie lo note: permisos, aislamiento, colores y textos.</summary>
public sealed partial class AndroidFilesTests
{
    private static readonly string s_root = Root();

    private static string Root()
    {
        string? at = AppContext.BaseDirectory;
        while (at is not null && !File.Exists(Path.Combine(at, "ThorPdf.slnx"))) at = Path.GetDirectoryName(at);
        return at ?? throw new DirectoryNotFoundException();
    }

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([s_root, "src", .. path]));

    private static IEnumerable<string> Sources() =>
        Directory.GetFiles(Path.Combine(s_root, "src", "ThorPdf.Android"), "*.cs").Where(f => !Path.GetFileName(f).StartsWith("Pruebas", StringComparison.Ordinal)).Select(File.ReadAllText);

    [Fact]
    public void Manifest_AsksForNoPermission_AndIsolatesTheEngine()
    {
        string manifest = Read("ThorPdf.Android", "AndroidManifest.xml");
        Assert.DoesNotContain("uses-permission", manifest, StringComparison.Ordinal);
        Assert.Contains("android:isolatedProcess=\"true\"", manifest, StringComparison.Ordinal);
        Assert.Contains("android:allowBackup=\"false\"", manifest, StringComparison.Ordinal);
        Assert.All(Sources(), s => Assert.DoesNotContain("UsesPermission", s, StringComparison.Ordinal));
    }

    [Fact]
    public void Colors_AreTheSameAsOnWindows()
    {
        string theme = Read("ThorPdf.App", "ThorTheme.cs");
        foreach (var (key, light, dark) in Palette.Colors.Where(c => c.Key != "Thor.Accent"))
        {
            var tone = Regex.Match(theme, $"\\(\"{Regex.Escape(key)}\", 0x([0-9A-F]{{6}}), 0x([0-9A-F]{{6}})\\)");
            Assert.True(tone.Success, key);
            Assert.Equal((light.ToString("X6"), dark.ToString("X6")), (tone.Groups[1].Value.ToUpperInvariant(), tone.Groups[2].Value.ToUpperInvariant()));
        }
        Assert.Contains("2457D6", theme, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("7AA2FF", theme, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EveryText_IsAlsoInEnglish()
    {
        var english = new HashSet<string>();
        foreach (string file in new[] { Read("ThorPdf.App", "Idiomas", "en.json"), Read("ThorPdf.Android", "Idiomas", "en-android.json") })
        {
            using var json = JsonDocument.Parse(file);
            foreach (var text in json.RootElement.EnumerateObject()) english.Add(text.Name);
        }
        var missing = new List<string>();
        foreach (string source in Sources())
        {
            missing.AddRange(Fixed().Matches(source).Select(m => m.Groups[1].Value.Replace("\\n", "\n", StringComparison.Ordinal)).Where(t => !english.Contains(t)));
            foreach (Match m in WithData().Matches(source))
            {
                int hole = 0;
                string key = Regex.Replace(m.Groups[1].Value, @"\{[^}]*\}", _ => $"{{{hole++}}}").Replace("\\n", "\n", StringComparison.Ordinal);
                if (!english.Contains(key)) missing.Add(key);
            }
        }
        Assert.Empty(missing);
    }

    /// <summary>El avance que se informa sale de la tabla, no de una impresión.</summary>
    [Fact]
    public void Progress_MatchesTheParityTable()
    {
        string text = File.ReadAllText(Path.Combine(s_root, "docs", "android", "paridad-funcional.md"));
        string[] known = ["Pendiente", "En investigación", "En desarrollo", "Implementado", "Compilado", "Verificado automáticamente", "Validado manualmente", "Limitación técnica", "No aplicable"];
        var states = text[..text.IndexOf("## Lo nuevo", StringComparison.Ordinal)].Split('\n').Where(l => l.StartsWith("| ", StringComparison.Ordinal) && !l.StartsWith("| Área", StringComparison.Ordinal))
            .Select(l => l.Split('|')[3].Trim()).ToList();
        Assert.All(states, s => Assert.Contains(s, known));
        int all = states.Count(s => s != "No aplicable"), done = states.Count(s => s is "Verificado automáticamente" or "Validado manualmente");
        Assert.Contains($"Avance: {done} de {all} funciones verificadas ({Math.Round(100.0 * done / all)} %)", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Pixels_ChangeTheirOrder_AndBecomeOpaque()
    {
        var random = new Random(7);
        foreach (int count in new[] { 1, 3, 4, 5, 64, 1000, 1003 })
        {
            byte[] from = new byte[count * 4], to = new byte[count * 4];
            random.NextBytes(from);
            Pixels.ToAndroid(from, to);
            for (int i = 0; i < from.Length; i += 4) Assert.Equal((from[i + 2], from[i + 1], from[i], (byte)255), (to[i], to[i + 1], to[i + 2], to[i + 3]));
        }
        Assert.Throws<ArgumentException>(() => Pixels.ToAndroid(new byte[8], new byte[4]));
    }

    [GeneratedRegex("L\\.T\\(\"([^\"]*)\"\\)")]
    private static partial Regex Fixed();

    [GeneratedRegex("L\\.F\\(\\$\"((?:[^\"{]|\\{[^}]*\\})*)\"\\)")]
    private static partial Regex WithData();
}
