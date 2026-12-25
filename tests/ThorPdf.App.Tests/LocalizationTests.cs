using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using ThorPdf.App;
using ThorPdf.Core;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>Interfaz en inglés: diccionario completo y bien formado, y traducción de los mensajes del motor.</summary>
[Collection("Preferencias")]
public sealed partial class LocalizationTests : IDisposable
{
    private readonly Dictionary<string, string> _english = Localization.LoadEnglish();

    public void Dispose() => L.Use(null);

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Placeholder();

    [Fact]
    public void Translations_KeepData_Filters_AndSpaces()
    {
        Assert.True(_english.Count > 1000);
        foreach (var (es, en) in _english)
        {
            Assert.False(string.IsNullOrWhiteSpace(en), es);
            Assert.Equal(Placeholder().Matches(es).Select(m => m.Value).Order(), Placeholder().Matches(en).Select(m => m.Value).Order());
            Assert.True(char.IsWhiteSpace(es[0]) == char.IsWhiteSpace(en[0]) && char.IsWhiteSpace(es[^1]) == char.IsWhiteSpace(en[^1]), es);
            Assert.Equal(Regex.Matches(es, @"\*\.\w+").Select(m => m.Value), Regex.Matches(en, @"\*\.\w+").Select(m => m.Value));
            Assert.Equal(es.Count(c => c == '|'), en.Count(c => c == '|'));
        }
    }

    /// <summary>Un texto nuevo en la interfaz sin su traducción hace fallar la compilación.</summary>
    [Fact]
    public void EveryInterfaceText_HasATranslation()
    {
        string? root = null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null && root is null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ThorPdf.slnx"))) root = dir.FullName;
        }
        if (root is null) return;
        var missing = new List<string>();
        void Check(string file, string key)
        {
            if (!_english.ContainsKey(key)) missing.Add($"{Path.GetFileName(file)}: {key}");
        }
        string app = Path.Combine(root, "src", "ThorPdf.App");
        foreach (string file in Directory.EnumerateFiles(app, "*.xaml", SearchOption.AllDirectories))
        {
            string text = Regex.Replace(File.ReadAllText(file), "<!--.*?-->", "", RegexOptions.Singleline);
            foreach (Match m in Regex.Matches(text, @"\{local:T '([^']*)'\}")) Check(file, WebUtility.HtmlDecode(m.Groups[1].Value));
            foreach (Match m in Regex.Matches(text, @"\b(?:Text|Content|ToolTip|Header|AutomationProperties\.Name)=""([^""{&]*[a-záéíóúñ]{3}[^""]*)"""))
            {
                if (m.Groups[1].Value is not ("THOR PDF" or "Ctrl+F" or "Word" or "Excel" or "PowerPoint")) missing.Add($"{Path.GetFileName(file)}, sin local:T: {m.Groups[1].Value}");
            }
        }
        foreach (string file in Directory.EnumerateFiles(app, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)) continue;
            // Textos fijos, enteros o partidos en varias líneas con «+».
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\b(?:L\.T|new TExtension|new LiveChoice)\(((?:""(?:[^""\\]|\\.)*""\s*\+?\s*)+)\)"))
            {
                string key = string.Concat(Regex.Matches(m.Groups[1].Value, @"""((?:[^""\\]|\\.)*)""").Select(p => p.Groups[1].Value));
                Check(file, Regex.Unescape(key));
            }
        }
        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing.Take(40)));
    }

    [Fact]
    public void WithoutDictionary_TextStaysInSpanish()
    {
        L.Use(null);
        int n = 3;
        Assert.Equal("Guardar", L.T("Guardar"));
        Assert.Equal("{texto} 3 páginas", L.F($"{"{texto}"} {n} páginas"));
        Assert.Equal("No se pudo cargar la página 4.", L.M("No se pudo cargar la página 4."));
    }

    [Fact]
    public void English_TranslatesFixedTexts_AndTextsWithData()
    {
        L.Use(_english);
        int n = 12;
        Assert.Equal("Save", L.T("Guardar"));
        Assert.Equal("12 pages", L.F($"{n} páginas"));
        Assert.Equal("Texto sin traducir", L.T("Texto sin traducir"));
        Assert.False(ThorPdf.Core.PageRanges.TryParse("99", 5, out _, out string error));
        Assert.Equal("Page 99 does not exist (the document has 5).", error);
        Assert.True(ThorPdf.Core.PageRanges.TryParse("all", 5, out int[] all, out _));
        Assert.Equal(5, all.Length);
    }

    [Fact]
    public void English_TranslatesEngineMessages_ButNotDocumentText()
    {
        L.Use(_english);
        Assert.Equal("Could not load page 12.", L.M("No se pudo cargar la página 12."));
        Assert.Equal("PASS: Child process creation blocked (Win32Exception).", L.M("PASA: Creación de procesos hijo bloqueada (Win32Exception)."));
        // El dato entre comillas es del documento, aunque coincida con una palabra de la interfaz.
        Assert.Equal("WARNING: “Título” still appears in the text of page 3. Mark it too and redact again on this copy.",
            L.M("ATENCIÓN: «Título» todavía aparece en el texto de la página 3. Márquelo también y vuelva a ocultar sobre esta copia."));
        Assert.Equal("algo que nadie tradujo", L.M("algo que nadie tradujo"));
    }

    /// <summary>Cada texto con datos se reconoce ya armado, también si termina en un cambio de línea. Los que son casi todo datos no se buscan.</summary>
    [Fact]
    public void English_RecognizesEveryTextWithData()
    {
        L.Use(_english);
        var missing = new List<string>();
        foreach (var (es, en) in _english)
        {
            if (es == en || !Placeholder().IsMatch(es) || Placeholder().Replace(es, "").Length < 6) continue;
            string message = Placeholder().Replace(es, m => $"z{m.Value[1..^1]}z");
            // Una segunda vez: hay un límite de tiempo a propósito, y si el equipo se detiene un cuarto de segundo justo ahí, el texto queda sin traducir.
            if (!Recognized(message) && !Recognized(message)) missing.Add(es);
        }
        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing.Take(40)));

        static bool Recognized(string message) => L.M(message) != message && L.M(message + "\n") != message + "\n";
    }

    /// <summary>Al cambiar de idioma con la ventana abierta, lo ya escrito pasa al idioma nuevo y vuelve igual.</summary>
    [Fact]
    public void SwitchingLanguage_ConvertsTextsAlreadyShown_BothWays()
    {
        L.Use(null);
        var toEnglish = L.Use(_english);
        string[] spanish =
        [
            "Guardar", "20 páginas", "Página 3 de 20", "Buscando… página 4 de 20 · 2 coincidencias", "Informe.pdf: 20 páginas",
            "«Título».", "Vista girada 90° (el documento no se modifica).", "«Guardar» ya no está en esa ubicación.",
        ];
        Assert.Equal("Save", toEnglish("Guardar"));
        Assert.Equal("Page 3 of 20", toEnglish("Página 3 de 20"));
        Assert.Equal("“Guardar” is no longer in that location.", toEnglish("«Guardar» ya no está en esa ubicación."));
        Assert.Equal("mi archivo.pdf", toEnglish("mi archivo.pdf"));
        var english = spanish.Select(toEnglish).ToList();
        var toSpanish = L.Use(null);
        Assert.Equal(spanish, english.Select(toSpanish));
    }

    /// <summary>«1 página», no «1 páginas»: en los dos idiomas y al cambiar de idioma con la ventana abierta.</summary>
    [Fact]
    public void OnePage_IsSingular()
    {
        L.Use(null);
        string name = "Notas de 1 páginas.pdf";
        Assert.Equal("Notas de 1 páginas.pdf: 1 página", L.F($"{name}: {1} páginas"));
        Assert.Equal("Notas de 1 páginas.pdf: 21 páginas", L.F($"{name}: {21} páginas"));
        Assert.Equal(" · 1 elegida", L.F($" · {1} elegidas"));
        Assert.Equal(" · 2 elegidas", L.F($" · {2} elegidas"));
        var toEnglish = L.Use(_english);
        Assert.Equal("1 page", L.F($"{1} páginas"));
        Assert.Equal("Informe.pdf: 1 page", toEnglish("Informe.pdf: 1 página"));
        var toSpanish = L.Use(null);
        Assert.Equal("Informe.pdf: 1 página", toSpanish("Informe.pdf: 1 page"));
    }

    /// <summary>Un mensaje hostil del motor no puede bloquear la ventana buscando su traducción.</summary>
    [Fact]
    public void HostileEngineMessage_IsQuick()
    {
        L.Use(_english);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _ = L.M(string.Concat(Enumerable.Repeat("Página {0} de la página ({1}) · ", 120)));
        _ = L.M(new string('a', 1_000_000));
        Assert.True(clock.ElapsedMilliseconds < 5000, $"{clock.ElapsedMilliseconds} ms");
    }
}
