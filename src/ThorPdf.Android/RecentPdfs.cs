using System.Text;
using System.Text.Json;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Movil;

/// <param name="Address">Cómo lo identifica Android; no es una ruta.</param>
/// <param name="Reopens">Android deja volver a abrirlo sin elegirlo de nuevo. Si no, solo se recuerda dónde iba.</param>
public sealed record RecentPdf(string Address, string Title, Place Place, ReadingMode Mode, bool Reopens);

/// <summary>
/// Los últimos documentos y dónde iba cada uno. Vive en la carpeta privada de THOR, no se respalda en la nube y se puede borrar o apagar. Del contenido de los documentos no se guarda nada.
/// </summary>
public sealed class RecentPdfs
{
    public const int Most = 20;
    private const int MaxChars = 200_000;
    private readonly List<RecentPdf> _items = [];

    /// <summary>Si se recuerdan. Al apagarlo se olvida todo lo anterior.</summary>
    public bool Enabled { get; private set; } = true;

    public IReadOnlyList<RecentPdf> Items => _items;

    public RecentPdf? Find(string? address) => _items.Find(i => i.Address == address);

    /// <returns>Los que salieron de la lista por ser los más antiguos: su permiso ya no hace falta.</returns>
    public IReadOnlyList<RecentPdf> Put(RecentPdf item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!Enabled || item.Address.Length is 0 or > 4096) return [item];
        _items.RemoveAll(i => i.Address == item.Address);
        _items.Insert(0, item with { Title = item.Title.Length > 200 ? item.Title[..200] : item.Title });
        var dropped = _items.Skip(Most).ToList();
        _items.RemoveRange(Math.Min(Most, _items.Count), dropped.Count);
        return dropped;
    }

    public void Remove(string address) => _items.RemoveAll(i => i.Address == address);

    public void Clear() => _items.Clear();

    public void Enable(bool on)
    {
        Enabled = on;
        if (!on) Clear();
    }

    /// <remarks>Se escribe campo por campo: el APK va recortado y no trae la conversión automática de objetos.</remarks>
    public string Save()
    {
        using var data = new MemoryStream();
        using (var json = new Utf8JsonWriter(data))
        {
            json.WriteStartObject();
            json.WriteBoolean("recordar", Enabled);
            json.WriteStartArray("documentos");
            foreach (var i in _items)
            {
                json.WriteStartObject();
                json.WriteString("direccion", i.Address);
                json.WriteString("nombre", i.Title);
                json.WriteNumber("pagina", i.Place.Page);
                json.WriteNumber("arriba", i.Place.Top);
                json.WriteNumber("centro", i.Place.Center);
                json.WriteNumber("zoom", i.Place.Zoom);
                json.WriteNumber("modo", (int)i.Mode);
                json.WriteBoolean("reabre", i.Reopens);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        return Encoding.UTF8.GetString(data.ToArray());
    }

    /// <summary>Un archivo dañado no impide abrir THOR: se empieza de nuevo, y lo que no tenga sentido se descarta.</summary>
    public static RecentPdfs Load(string? json)
    {
        var list = new RecentPdfs();
        if (json is null or { Length: 0 or > MaxChars }) return list;
        try
        {
            using var file = JsonDocument.Parse(json);
            list.Enabled = !file.RootElement.TryGetProperty("recordar", out var on) || on.ValueKind != JsonValueKind.False;
            foreach (var d in file.RootElement.GetProperty("documentos").EnumerateArray().Take(Most))
            {
                var place = new Place(d.GetProperty("pagina").GetInt32(), d.GetProperty("arriba").GetDouble(), d.GetProperty("centro").GetDouble(), d.GetProperty("zoom").GetDouble());
                string address = d.GetProperty("direccion").GetString() ?? "", title = d.GetProperty("nombre").GetString() ?? "";
                var mode = (ReadingMode)d.GetProperty("modo").GetInt32();
                if (!address.StartsWith("content://", StringComparison.Ordinal) || title.Length == 0 || place.Page < 0 || !Enum.IsDefined(mode) || list.Find(address) is not null) continue;
                if (list.Enabled) list._items.Add(new RecentPdf(address, title, place, mode, d.GetProperty("reabre").GetBoolean()));
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return new RecentPdfs();
        }
        return list;
    }
}
