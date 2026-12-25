using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using ThorPdf.Core.Reading;

namespace ThorPdf.App;

/// <summary>
/// Lista de archivos abiertos recientemente. Se guarda solo en este equipo (%LOCALAPPDATA%\ThorPdf\recientes.json):
/// la ruta, la fecha de apertura y por dónde iba la lectura de cada PDF, sin miniaturas ni contenido. Se muestran <see cref="Shown"/> (Preferencias) y se
/// recuerdan <see cref="Remembered"/>: al quitar uno, sube el siguiente. «Quitar» lo borra del registro; «No recordar»
/// borra la lista y deja de anotar.
/// </summary>
internal static class RecentFiles
{
    public static int Shown => Preferences.RecentCount;
    public const int Remembered = 20;

    private static readonly object Gate = new();
    private static Data? _data;

    public static string FilePath { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ThorPdf", "recientes.json");

    public static event Action? Changed;

    /// <summary>Cambió cuántos se muestran: la pantalla de inicio se actualiza.</summary>
    public static void NotifyChanged() => Changed?.Invoke();

    public static bool Enabled
    {
        get { lock (Gate) return Load().Enabled; }
    }

    /// <summary>Los más recientes primero, como máximo <see cref="Shown"/>.</summary>
    public static IReadOnlyList<RecentEntry> Items
    {
        get
        {
            lock (Gate)
            {
                var data = Load();
                return data.Enabled ? data.Items.Take(Shown).Select(i => new RecentEntry(i.Path, i.Opened)).ToList() : [];
            }
        }
    }

    /// <summary>Todos los que se recuerdan, para buscar entre ellos (también los que no se muestran).</summary>
    public static IReadOnlyList<RecentEntry> All
    {
        get
        {
            lock (Gate)
            {
                var data = Load();
                return data.Enabled ? data.Items.Select(i => new RecentEntry(i.Path, i.Opened)).ToList() : [];
            }
        }
    }

    public static void Add(string path)
    {
        lock (Gate)
        {
            var data = Load();
            if (!data.Enabled) return;
            var item = Find(data, path) ?? new Item(); // conserva por dónde iba la lectura
            data.Items.Remove(item);
            item.Path = path;
            item.Opened = DateTime.Now;
            data.Items.Insert(0, item);
            if (data.Items.Count > Remembered) data.Items.RemoveRange(Remembered, data.Items.Count - Remembered);
            Save(data);
        }
        Changed?.Invoke();
    }

    private static Item? Find(Data data, string path) => data.Items.Find(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Por dónde iba la lectura de ese archivo. Null si no se sabe o si el archivo cambió desde entonces: en otro contenido, la misma
    /// página puede ser cualquier cosa.
    /// </summary>
    public static ReadingPlace? PlaceOf(string path, FileStamp now)
    {
        lock (Gate)
        {
            var data = Load();
            return data.Enabled && Find(data, path) is { Place: { } place } item && item.Length == now.Length && item.Written == now.Written ? place : null;
        }
    }

    /// <summary>Anota por dónde iba la lectura, solo de los que siguen en la lista: quitar uno, borrarla o no recordar también borra esto.</summary>
    public static void SavePlaces(IReadOnlyList<(string Path, ReadingPlace Place, FileStamp Stamp)> places)
    {
        lock (Gate)
        {
            var data = Load();
            if (!data.Enabled) return;
            bool changed = false;
            foreach (var (path, place, stamp) in places)
            {
                if (Find(data, path) is not { } item) continue;
                (item.Place, item.Length, item.Written) = (place, stamp.Length, stamp.Written);
                changed = true;
            }
            if (changed) Save(data);
        }
    }

    public static void Remove(string path)
    {
        lock (Gate)
        {
            var data = Load();
            if (data.Items.RemoveAll(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase)) == 0) return;
            Save(data);
        }
        Changed?.Invoke();
    }

    public static void Clear()
    {
        lock (Gate)
        {
            var data = Load();
            data.Items.Clear();
            Save(data);
        }
        Changed?.Invoke();
    }

    /// <summary>Desactivar borra también lo anotado: no queda rastro de los archivos abiertos.</summary>
    public static void SetEnabled(bool enabled)
    {
        lock (Gate)
        {
            var data = Load();
            data.Enabled = enabled;
            if (!enabled) data.Items.Clear();
            Save(data);
        }
        Changed?.Invoke();
    }

    /// <summary>Vuelve a leer el archivo (pruebas o cambios desde otra ventana).</summary>
    internal static void Reset()
    {
        lock (Gate) _data = null;
    }

    private static Data Load()
    {
        if (_data is not null) return _data;
        try
        {
            if (File.Exists(FilePath))
            {
                var info = new FileInfo(FilePath);
                if (info.Length <= 256 * 1024)
                {
                    var loaded = JsonSerializer.Deserialize(File.ReadAllText(FilePath), RecentJson.Default.Data);
                    if (loaded is not null)
                    {
                        // Solo rutas absolutas y bien formadas; lo demás se descarta.
                        loaded.Items = loaded.Items
                            .Where(i => !string.IsNullOrWhiteSpace(i.Path) && i.Path.Length < 32_767 && Path.IsPathFullyQualified(i.Path))
                            .DistinctBy(i => i.Path, StringComparer.OrdinalIgnoreCase)
                            .Take(Remembered).ToList();
                        return _data = loaded;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            // Un archivo dañado no impide usar THOR: se empieza con la lista vacía.
        }
        return _data = new Data();
    }

    private static void Save(Data data)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(data, RecentJson.Default.Data));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sin permiso para escribir: la lista sigue en memoria durante esta sesión.
        }
    }

    internal sealed class Data
    {
        public bool Enabled { get; set; } = true;
        public List<Item> Items { get; set; } = [];
    }

    internal sealed class Item
    {
        public string Path { get; set; } = "";
        public DateTime Opened { get; set; }

        /// <summary>Por dónde iba la lectura, y cómo era el archivo entonces.</summary>
        public ReadingPlace? Place { get; set; }
        public long Length { get; set; }
        public DateTime Written { get; set; }
    }
}

[JsonSerializable(typeof(RecentFiles.Data))]
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class RecentJson : JsonSerializerContext;

/// <summary>Un archivo reciente tal como se muestra en la pantalla de inicio.</summary>
internal sealed class RecentEntry(string path, DateTime opened) : System.ComponentModel.INotifyPropertyChanged
{
    public string Path { get; } = path;
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => FriendlyFolder(System.IO.Path.GetDirectoryName(Path) ?? "");

    /// <summary>Cada palabra buscada está en el nombre o en la carpeta, sin distinguir mayúsculas ni tildes.</summary>
    public bool Matches(string query)
    {
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        string where = Name + "\n" + Folder + "\n" + System.IO.Path.GetDirectoryName(Path);
        return query.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => compare.IndexOf(where, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);
    }

    public string When
    {
        get
        {
            if (!Exists) return L.T("No disponible");
            var today = DateTime.Today;
            if (opened.Date == today) return L.T("Hoy, ") + opened.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (opened.Date == today.AddDays(-1)) return L.T("Ayer, ") + opened.ToString("HH:mm", CultureInfo.InvariantCulture);
            return opened.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
        }
    }

    private bool _exists = true;

    /// <summary>Se comprueba aparte (una unidad USB o de red puede tardar en responder).</summary>
    public bool Exists
    {
        get => _exists;
        set
        {
            if (_exists == value) return;
            _exists = value;
            PropertyChanged?.Invoke(this, new(nameof(Exists)));
            PropertyChanged?.Invoke(this, new(nameof(When)));
            PropertyChanged?.Invoke(this, new(nameof(Missing)));
        }
    }

    public bool Missing => !Exists;

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    /// <summary>«Documentos › Cooperativa» en lugar de C:\Users\…\Documents\Cooperativa.</summary>
    internal static string FriendlyFolder(string folder)
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var known = new (string Path, string Name)[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), L.T("Documentos")),
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), L.T("Escritorio")),
            (System.IO.Path.Combine(profile, "Downloads"), L.T("Descargas")),
            (Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), L.T("Imágenes")),
        };
        foreach (var (path, name) in known)
        {
            if (string.IsNullOrEmpty(path)) continue;
            if (string.Equals(folder, path, StringComparison.OrdinalIgnoreCase)) return name;
            string prefix = path.TrimEnd('\\') + "\\";
            if (folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return name + " › " + folder[prefix.Length..].Replace("\\", " › ", StringComparison.Ordinal);
            }
        }
        return folder;
    }
}
