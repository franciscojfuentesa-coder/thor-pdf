using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using ThorPdf.App;
using ThorPdf.App.Engine;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Translation;
using ThorPdf.Engine.Tests;
using Xunit;
using Xunit.Abstractions;

namespace ThorPdf.App.Tests;

/// <summary>
/// La calidad del traductor local, con sus modelos de verdad y en su motor aislado: se traducen frases ficticias en los dos sentidos y se comparan con una traducción hecha a mano. El parecido
/// (chrF: letras de a seis en común) no dice si una traducción es buena, pero sí si una versión nueva empeora.
/// </summary>
[Collection("Preferencias")]
public sealed class TranslationTests(ITestOutputHelper output) : ConversionWindow
{
    /// <summary>Español, inglés y lo que debe quedar tal cual en los dos.</summary>
    private static readonly (string Es, string En, string[] Keep)[] Corpus =
    [
        ("El contrato comienza el 15 de marzo de 2026 y termina el 14 de marzo de 2027.", "The contract begins on March 15, 2026 and ends on March 14, 2027.", ["15", "2026", "14", "2027"]),
        ("La persona arrendataria pagará 450.000 pesos dentro de los primeros cinco días de cada mes.", "The tenant shall pay 450,000 pesos within the first five days of each month.", []),
        ("Matilde Araneda vive en Villa Imaginaria y trabaja con Rodolfo Pizarro.", "Matilde Araneda lives in Villa Imaginaria and works with Rodolfo Pizarro.", ["Matilde Araneda", "Rodolfo Pizarro"]),
        ("El total de la factura es de $1.250,50 e incluye un impuesto del 19 %.", "The invoice total is $1,250.50 and includes a 19% tax.", ["19", "$"]),
        ("Si tiene preguntas, escriba a ayuda@ejemplo.cl antes de las 17:30 horas.", "If you have questions, write to ayuda@ejemplo.cl before 17:30.", ["ayuda@ejemplo.cl"]),
        ("La temperatura debe mantenerse entre 2 °C y 8 °C durante el transporte.", "The temperature must be kept between 2 °C and 8 °C during transport.", ["2 °C", "8 °C"]),
        ("Desconecte el equipo de la corriente antes de abrir la cubierta.", "Disconnect the equipment from the power supply before opening the cover.", []),
        ("El paciente debe tomar una dosis de 500 mg cada ocho horas después de las comidas.", "The patient must take a 500 mg dose every eight hours after meals.", ["500 mg"]),
        ("El comité revisará la propuesta y comunicará su decisión por escrito.", "The committee will review the proposal and communicate its decision in writing.", []),
        ("Los datos se guardan cifrados con AES-256 y nunca salen del equipo.", "The data is stored encrypted with AES-256 and never leaves the computer.", ["AES-256"]),
        ("Los resultados muestran un aumento de 12,5 % respecto del año anterior.", "The results show an increase of 12.5% compared to the previous year.", []),
        ("Aunque llovió toda la semana, la obra terminó antes del plazo acordado.", "Although it rained all week, the work was finished before the agreed deadline.", []),
        ("Conserve este documento en un lugar seguro, porque no se entregará otra copia.", "Keep this document in a safe place, because no other copy will be provided.", []),
        ("El motor gira a 3.600 revoluciones por minuto y consume 1,5 kW.", "The motor runs at 3,600 revolutions per minute and consumes 1.5 kW.", ["kW"]),
        ("Ninguna de las partes podrá ceder este contrato sin el consentimiento de la otra.", "Neither party may assign this contract without the consent of the other.", []),
        ("La reunión se realizará en la sala 204 del edificio norte.", "The meeting will be held in room 204 of the north building.", ["204"]),
    ];

    private const int Wrap = 46;

    private static string Wrapped(string text)
    {
        var sb = new StringBuilder();
        int column = 0;
        foreach (string word in text.Split(' '))
        {
            if (column > 0) sb.Append(column + word.Length > Wrap ? "\r\n" : " ");
            column = (column + word.Length > Wrap ? 0 : column) + word.Length + 1;
            sb.Append(word);
        }
        return sb.ToString();
    }

    /// <summary>chrF2, de 0 a 100: qué parte de las secuencias de una a seis letras coincide, con más peso a no perder nada.</summary>
    private static double Similar(string result, string reference)
    {
        double precision = 0, recall = 0;
        for (int n = 1; n <= 6; n++)
        {
            var a = Grams(result, n);
            var b = Grams(reference, n);
            int common = a.Sum(g => Math.Min(g.Value, b.GetValueOrDefault(g.Key)));
            precision += common / (double)Math.Max(1, a.Values.Sum());
            recall += common / (double)Math.Max(1, b.Values.Sum());
        }
        (precision, recall) = (precision / 6, recall / 6);
        return precision + recall == 0 ? 0 : 100 * 5 * precision * recall / (4 * precision + recall);

        static Dictionary<string, int> Grams(string s, int n)
        {
            s = string.Concat(s.Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();
            var found = new Dictionary<string, int>();
            for (int i = 0; i + n <= s.Length; i++) found[s.Substring(i, n)] = found.GetValueOrDefault(s.Substring(i, n)) + 1;
            return found;
        }
    }

    private void Report(string line)
    {
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is not { Length: > 0 } workspace) return;
        string dir = Path.Combine(workspace, "artifacts", "mediciones");
        Directory.CreateDirectory(dir);
        File.AppendAllText(Path.Combine(dir, "traduccion.txt"), line + Environment.NewLine, Encoding.UTF8);
    }

    private static long Private(int pid)
    {
        using var p = Process.GetProcessById(pid);
        return p.PrivateMemorySize64 >> 20;
    }

    [Theory]
    [InlineData("es-en")]
    [InlineData("en-es")]
    public async Task Quality_BothWays(string pair)
    {
        await using var engine = await RenderClient.StartAsync(null, CancellationToken.None);
        long empty = Private(engine.ProcessId);
        Task<string> Translate(string s) => engine.TranslateAsync(new TranslateRequest(pair, s), CancellationToken.None);
        bool toEnglish = pair == "es-en";
        var clock = Stopwatch.StartNew();
        await Translate(toEnglish ? "Hola." : "Hello.");
        double load = clock.Elapsed.TotalSeconds;
        clock.Restart();

        var whole = new List<double>();
        var byLine = new List<double>();
        int kept = 0, keep = 0, numbers = 0;
        foreach (var (es, en, fixedParts) in Corpus)
        {
            string source = toEnglish ? es : en, reference = toEnglish ? en : es, wrapped = Wrapped(source);
            Assert.Equal(source, TranslationText.Join(wrapped));
            var result = await TranslationText.RunAsync(TranslationText.Join(wrapped), Translate);
            string before = (await Translate(wrapped)).ReplaceLineEndings(" "); // como era hasta la 1.3.8
            whole.Add(Similar(result.Text, reference));
            byLine.Add(Similar(before, reference));
            keep += fixedParts.Length;
            kept += fixedParts.Count(f => result.Text.Contains(f, StringComparison.OrdinalIgnoreCase));
            numbers += result.Missing.Length;
            Report($"{pair} {whole[^1]:0} (por renglones {byLine[^1]:0}){(result.Missing.Length > 0 ? " FALTA " + string.Join(", ", result.Missing) : "")}: {result.Text}");
        }
        Report($"{pair}: parecido medio {whole.Average():0.0} (por renglones, {byLine.Average():0.0}); se conservan {kept} de {keep} nombres, símbolos y cifras; {numbers} cifras por revisar; carga {load:0.0} s, " +
               $"{2 * Corpus.Length} traducciones en {clock.Elapsed.TotalSeconds:0.0} s; memoria privada {empty} → {Private(engine.ProcessId)} MB");

        Assert.True(whole.Average() > 60, $"{whole.Average():0.0}");
        Assert.True(whole.Average() > byLine.Average(), $"{whole.Average():0.0} · {byLine.Average():0.0}");
        Assert.True(kept >= 0.85 * keep, $"{kept} de {keep}");

        // Saltos, párrafos y columnas, iguales después de traducir.
        string layout = toEnglish ? "Resumen del año\n\nPrimera frase. Segunda frase.\nDetalle\tMonto\nLuz eléctrica\t12.500\n\n• Una nota" : "Summary of the year\n\nFirst sentence. Second sentence.\nDetail\tAmount\nElectricity\t12,500\n\n• A note";
        var shaped = await TranslationText.RunAsync(layout, Translate);
        Assert.Equal(layout.Where(c => c is '\n' or '\t'), shaped.Text.Where(c => c is '\n' or '\t'));
        Assert.Contains(toEnglish ? "\t12.500\n" : "\t12,500\n", shaped.Text, StringComparison.Ordinal);
    }

    /// <summary>Desde la ventana: la página se traduce por párrafos y, tras un rato sin usarlo, el motor del traductor se cierra y devuelve su memoria.</summary>
    [Fact]
    public void ThePage_IsTranslated_AndTheEngineIsReleased() => With(ScanPdf.Document(null, ScanPdf.Text(ScanPdf.Lines)), (w, doc) =>
    {
        var previous = MainWindow.TranslatorIdle;
        MainWindow.TranslatorIdle = TimeSpan.FromSeconds(1);
        try
        {
            doc.TranslateDirection = 1;
            typeof(MainWindow).GetMethod("TranslatePage_Click", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, [w, new System.Windows.RoutedEventArgs()]);
            WpfThread.PumpUntil(() => doc.TranslationText.Length > 0);
            Assert.Contains("450000", doc.TranslationText, StringComparison.Ordinal);
            Assert.Contains("tenant", doc.TranslationText, StringComparison.OrdinalIgnoreCase); // «contrato de arriendo» puede salir como «lease»
            Assert.DoesNotContain("arrendataria", doc.TranslationText, StringComparison.OrdinalIgnoreCase);
            var field = typeof(MainWindow).GetField("_translator", BindingFlags.NonPublic | BindingFlags.Instance)!;
            int pid = ((RenderClient)field.GetValue(w)!).ProcessId;
            WpfThread.PumpUntil(() => field.GetValue(w) is null && Process.GetProcessesByName("ThorPdf.Worker").All(p => p.Id != pid), "El motor del traductor no se cerró.");
            Assert.False(doc.IsTranslating);
        }
        finally
        {
            MainWindow.TranslatorIdle = previous;
        }
    });
}
