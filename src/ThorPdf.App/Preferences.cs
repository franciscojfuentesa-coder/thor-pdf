using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using ThorPdf.Core.Conversion;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

public enum AppLanguage { System, Spanish, English }

public enum AppTheme { System, Light, Dark }

/// <summary>Tamaño de las letras y tarjetas de los comentarios en pantalla.</summary>
public enum CommentSize { Normal, Large, Larger }

/// <summary>
/// Preferencias de THOR (idioma, tema, color de acento, modo de lectura y cuántos recientes se muestran). Se guardan solo en este equipo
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

    /// <summary>Aspecto de las páginas en pantalla, aparte del tema de la aplicación.</summary>
    public static ReadingMode Reading { get => Read(d => d.Reading); set => Write(d => d.Reading = value); }

    /// <summary>La rueda, el panel táctil y las flechas deslizan la página en vez de saltar. Apagado mientras no se pida.</summary>
    public static bool SmoothScrolling { get => Read(d => d.SmoothScrolling); set => Write(d => d.SmoothScrolling = value); }

    /// <summary>Avisar antes de convertir a Word sin tener Word.</summary>
    public static bool NoWordNotice { get => Read(d => d.NoWordNotice); set => Write(d => d.NoWordNotice = value); }

    /// <summary>Con qué programa se convierte a Word.</summary>
    public static WordEngine WordEngine { get => Read(d => d.WordEngine); set => Write(d => d.WordEngine = value); }

    /// <summary>La última modalidad elegida al convertir a Word con THOR.</summary>
    public static SheetMode SheetMode { get => Read(d => d.SheetMode); set => Write(d => d.SheetMode = value); }
    public static WordMode WordMode { get => Read(d => d.WordMode); set => Write(d => d.WordMode = value); }

    public static CommentSize CommentSize { get => Read(d => d.CommentSize); set => Write(d => d.CommentSize = value); }

    /// <summary>La tarjeta de comentarios quedó ampliada. Como el ancho del panel, se cambia con su botón y no es parte de «Restablecer».</summary>
    public static bool NoteCardWide { get => Read(d => d.NoteCardWide); set => Write(d => d.NoteCardWide = value); }

    /// <summary>Al mover una imagen, alinearla con lo demás de la página. Se cambia en la barra de Imágenes y no es parte de «Restablecer».</summary>
    public static bool ImageGuides { get => Read(d => d.ImageGuides); set => Write(d => d.ImageGuides = value); }

    public static int RecentCount { get => Read(d => d.RecentCount); set => Write(d => d.RecentCount = value); }

    /// <summary>El panel lateral quedó desplegado la última vez. No es parte de «Restablecer»: se cambia con F4 o sus botones.</summary>
    public static bool SidePanelOpen { get => Read(d => d.SidePanelOpen); set => Write(d => d.SidePanelOpen = value); }

    /// <summary>
    /// Nombre que llevan las notas nuevas. Vacío hasta que el usuario lo escriba: queda dentro del PDF, a la vista de quien lo
    /// abra. No es parte de «Restablecer».
    /// </summary>
    public static string NoteAuthor { get => Read(d => d.NoteAuthor); set => Write(d => d.NoteAuthor = value); }

    public const int NormalPanelWidth = 292, MinPanelWidth = 240, MaxPanelWidth = 520;

    /// <summary>Ancho del panel lateral desplegado. Vuelve al normal con doble clic en su borde.</summary>
    public static int SidePanelWidth { get => Read(d => d.SidePanelWidth); set => Write(d => d.SidePanelWidth = value); }

    /// <summary>La barra de página queda fija debajo del documento en vez de ocultarse sola.</summary>
    public static bool PageBarPinned { get => Read(d => d.PageBarPinned); set => Write(d => d.PageBarPinned = value); }

    /// <summary>La interfaz va en inglés: elegido así, o según Windows cuando su idioma no es el español.</summary>
    public static bool UseEnglish => Language switch
    {
        AppLanguage.English => true,
        AppLanguage.Spanish => false,
        _ => !string.Equals(CultureInfo.InstalledUICulture.TwoLetterISOLanguageName, "es", StringComparison.Ordinal) &&
             !string.Equals(WindowsCulture.TwoLetterISOLanguageName, "es", StringComparison.Ordinal),
    };

    /// <summary>Idioma de pantalla de Windows, tal como estaba al iniciar THOR.</summary>
    public static CultureInfo WindowsCulture { get; } = CultureInfo.CurrentUICulture;

    /// <summary>
    /// Vuelve a los valores normales: idioma y tema de Windows, Azul Thor, páginas originales y 10 recientes. No borra la lista
    /// de recientes ni cambia si se recuerdan: eso es una decisión de privacidad aparte.
    /// </summary>
    public static void RestoreDefaults() => Write(d =>
    {
        var normal = new Data();
        d.Language = normal.Language;
        d.Theme = normal.Theme;
        d.Accent = normal.Accent;
        d.Reading = normal.Reading;
        d.RecentCount = normal.RecentCount;
        d.SmoothScrolling = normal.SmoothScrolling;
        d.CommentSize = normal.CommentSize;
        d.NoWordNotice = normal.NoWordNotice;
        d.WordEngine = normal.WordEngine;
        d.WordMode = normal.WordMode;
        d.SheetMode = normal.SheetMode;
    });

    public static bool AreDefaults => Read(d => new Data() is var n && d.Language == n.Language && d.Theme == n.Theme && d.Accent == n.Accent &&
        d.Reading == n.Reading && d.RecentCount == n.RecentCount && d.SmoothScrolling == n.SmoothScrolling && d.CommentSize == n.CommentSize &&
        d.NoWordNotice == n.NoWordNotice && d.WordEngine == n.WordEngine && d.WordMode == n.WordMode && d.SheetMode == n.SheetMode);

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
        if (!Enum.IsDefined(data.Reading)) data.Reading = ReadingMode.Original;
        if (!Enum.IsDefined(data.WordEngine)) data.WordEngine = WordEngine.Automatic;
        if (!Enum.IsDefined(data.WordMode)) data.WordMode = WordMode.Balanced;
        if (!Enum.IsDefined(data.SheetMode)) data.SheetMode = SheetMode.Pages;
        if (!Enum.IsDefined(data.CommentSize)) data.CommentSize = CommentSize.Normal;
        if (!RecentChoices.Contains(data.RecentCount)) data.RecentCount = 10;
        string author = string.Concat((data.NoteAuthor ?? "").Where(c => !char.IsControl(c))).Trim();
        data.NoteAuthor = author.Length <= 100 ? author : author[..100].Trim();
        data.SidePanelWidth = Math.Clamp(data.SidePanelWidth, MinPanelWidth, MaxPanelWidth);
        return data;
    }

    private static void Save(Data data)
    {
        // Con cambios muy seguidos, el antivirus o el indexador de Windows pueden tener tomado el archivo un instante.
        for (int attempt = 1; attempt <= 4; attempt++)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                string temp = FilePath + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(data, PreferencesJson.Default.Data));
                File.Move(temp, FilePath, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Si de verdad no hay permiso para escribir, valen durante esta sesión.
                if (attempt < 4) Thread.Sleep(10 * attempt);
            }
        }
    }

    internal sealed class Data
    {
        public AppLanguage Language { get; set; } = AppLanguage.System;
        public AppTheme Theme { get; set; } = AppTheme.System;
        public string Accent { get; set; } = ThorTheme.Accents[0].Id;
        public ReadingMode Reading { get; set; } = ReadingMode.Original;
        public int RecentCount { get; set; } = 10;
        public bool SmoothScrolling { get; set; }
        public CommentSize CommentSize { get; set; }
        public bool NoWordNotice { get; set; } = true;
        public WordEngine WordEngine { get; set; } = WordEngine.Automatic;
        public WordMode WordMode { get; set; } = WordMode.Balanced;
        public SheetMode SheetMode { get; set; }
        public bool NoteCardWide { get; set; }
        public bool SidePanelOpen { get; set; } = true;
        public int SidePanelWidth { get; set; } = NormalPanelWidth;
        public bool PageBarPinned { get; set; }
        public bool ImageGuides { get; set; } = true;
        public string NoteAuthor { get; set; } = "";
    }
}

[JsonSerializable(typeof(Preferences.Data))]
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
internal sealed partial class PreferencesJson : JsonSerializerContext;
