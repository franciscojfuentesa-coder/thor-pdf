using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Markup;
using ThorPdf.Core;

namespace ThorPdf.App;

/// <summary>Carga la interfaz en inglés (Idiomas/en.json, dentro del programa) si corresponde. Se llama una vez, al iniciar.</summary>
internal static class Localization
{
    public static void Install() => L.Use(Preferences.UseEnglish ? LoadEnglish() : null);

    internal static Dictionary<string, string> LoadEnglish()
    {
        using var stream = typeof(Localization).Assembly.GetManifestResourceStream("ThorPdf.App.Idiomas.en.json")
            ?? throw new FileNotFoundException("en.json");
        return JsonSerializer.Deserialize(stream, LocalizationJson.Default.DictionaryStringString)!;
    }
}

[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class LocalizationJson : JsonSerializerContext;

/// <summary>Texto traducible en XAML: <c>Content="{local:T 'Guardar'}"</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string text) : MarkupExtension
{
    [ConstructorArgument("text")]
    public string Text { get; set; } = text;

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}
