using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ThorPdf.App;

public enum AppLanguage { System, Spanish, English }

public enum AppTheme { System, Light, Dark }

/// <summary>
/// Preferencias de THOR (idioma, tema, color de acento y cuántos recientes se muestran). Se guardan solo en este equipo
/// (%LOCALAPPDATA%\ThorPdf\preferencias.json). Un archivo dañado o con valores desconocidos no impide abrir THOR: se
/// usan los valores normales.
/// </summary>
internal static class Preferences
{
    public static readonly int[] RecentChoices = [5, 10, 15, 20];

    private static readonly object Gate = new();
    private static Data? _data;

    public static string FilePath { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ThorPdf", "preferencias.json");

    public static AppLanguage Language { get => Read(d => d.Language); set => Write(d => d.Language = value); }

    public static AppTheme Theme { get => Read(d => d.Theme); set => Write(d => d.Theme = value); }

    /// <summary>Identificador de uno de los tonos de <see cref="ThorTheme.Accents"/>.</summary>
    public static string Accent { get => Read(d => d.Accent); set => Write(d => d.Accent = value); }

    public static int RecentCount { get => Read(d => d.RecentCount); set => Write(d => d.RecentCount = value); }

    /// <summary>La interfaz va en inglés: elegido así, o según Windows cuando su idioma no es el español.</summary>
    public static bool UseEnglish => Language switch
    {
        AppLanguage.English => true,
        AppLanguage.Spanish => false,
        _ => !string.Equals(CultureInfo.InstalledUICulture.TwoLetterISOLanguageName, "es", StringComparison.Ordinal) &&
             !string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "es", StringComparison.Ordinal),
    };

    /// <summary>Vuelve a leer el archivo (pruebas).</summary>
    internal static void Reset()
    {
        lock (Gate) _data = null;
    }

    private static T Read<T>(Func<Data, T> get)
    {
        lock (Gate) return get(_data ??= Load());
    }

    private static void Write(Action<Data> set)
    {
        lock (Gate)
        {
            var data = _data ??= Load();
            set(data);
            Clean(data);
            Save(data);
        }
    }

    private static Data Load()
    {
        try
        {
            if (File.Exists(FilePath) && new FileInfo(FilePath).Length <= 64 * 1024 &&
                JsonSerializer.Deserialize(File.ReadAllText(FilePath), PreferencesJson.Default.Data) is { } loaded)
            {
                return Clean(loaded);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            // Valores normales.
        }
        return new Data();
    }

    private static Data Clean(Data data)
    {
        if (!Enum.IsDefined(data.Language)) data.Language = AppLanguage.System;
        if (!Enum.IsDefined(data.Theme)) data.Theme = AppTheme.System;
        if (!ThorTheme.Accents.Any(a => a.Id == data.Accent)) data.Accent = ThorTheme.Accents[0].Id;
        if (!RecentChoices.Contains(data.RecentCount)) data.RecentCount = 10;
        return data;
    }

    private static void Save(Data data)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(data, PreferencesJson.Default.Data));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sin permiso para escribir: valen durante esta sesión.
        }
    }

    internal sealed class Data
    {
        public AppLanguage Language { get; set; } = AppLanguage.System;
        public AppTheme Theme { get; set; } = AppTheme.System;
        public string Accent { get; set; } = ThorTheme.Accents[0].Id;
        public int RecentCount { get; set; } = 10;
    }
}

[JsonSerializable(typeof(Preferences.Data))]
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
internal sealed partial class PreferencesJson : JsonSerializerContext;
