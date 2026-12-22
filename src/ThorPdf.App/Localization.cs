using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Data;

namespace ThorPdf.App;

/// <summary>Carga la interfaz en inglés (Idiomas/en.json, dentro del programa) si corresponde.</summary>
internal static class Localization
{
    /// <summary>
    /// Pone el idioma elegido en Preferencias, al iniciar o con la ventana abierta. Devuelve cómo pasar al idioma nuevo un
    /// texto ya escrito con el anterior.
    /// </summary>
    public static Func<string, string> Install()
    {
        bool english = Preferences.UseEnglish;
        // Los mensajes propios de .NET (errores de disco, menús de los cuadros de texto) siguen al mismo idioma.
        var culture = Preferences.Language == AppLanguage.System ? Preferences.WindowsCulture : CultureInfo.GetCultureInfo(english ? "en" : "es");
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        if (english == L.IsTranslated) return text => text;
        var convert = L.Use(english ? LoadEnglish() : null);
        LiveText.Instance.Refresh();
        return convert;
    }

    internal static Dictionary<string, string> LoadEnglish()
    {
        using var stream = typeof(Localization).Assembly.GetManifestResourceStream("ThorPdf.App.Idiomas.en.json")
            ?? throw new FileNotFoundException("en.json");
        return JsonSerializer.Deserialize(stream, LocalizationJson.Default.DictionaryStringString)!;
    }
}

[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class LocalizationJson : JsonSerializerContext;

/// <summary>Avisa a los textos del XAML que cambió el idioma.</summary>
internal sealed class LiveText : INotifyPropertyChanged, IValueConverter
{
    public static LiveText Instance { get; } = new();

    public int Version { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Refresh()
    {
        Version++;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Version)));
    }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => L.T((string)parameter);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Texto traducible en XAML, que cambia solo con el idioma: <c>Content="{local:T 'Guardar'}"</c>.</summary>
public sealed class TExtension : Binding
{
    public TExtension(string text) : base(nameof(LiveText.Version))
    {
        Source = LiveText.Instance;
        Converter = LiveText.Instance;
        ConverterParameter = text;
        Mode = BindingMode.OneWay;
    }
}
