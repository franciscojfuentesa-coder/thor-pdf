using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Worker;

/// <summary>
/// Traductor local (bergamot-translator, el motor de Firefox) dentro del motor aislado. Los modelos se cargan bajo
/// demanda, solo la dirección que se use, y antes de entregarlos al motor se comprueba en memoria el tamaño y el
/// SHA-256 de cada archivo contra traductor/manifest.json (así no hay diferencia entre lo verificado y lo cargado).
/// Para actualizar los modelos basta con reemplazar la carpeta «traductor» y su manifiesto.
/// </summary>
internal static class TranslatorEngine
{
    private const string Lib = "thorbergamot";
    private const uint LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR = 0x100;
    private const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x800;
    private static readonly Dictionary<string, IntPtr> s_engines = [];
    private static IntPtr s_library;

    public static string Folder => Path.Combine(AppContext.BaseDirectory, "traductor");

    static TranslatorEngine() => NativeLibrary.SetDllImportResolver(typeof(TranslatorEngine).Assembly, Resolve);

    public static bool IsAvailable => File.Exists(Path.Combine(Folder, "thorbergamot.dll")) && File.Exists(Path.Combine(Folder, "manifest.json"));

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr LoadLibraryExW(string fileName, IntPtr reserved, uint flags);

    private static IntPtr Resolve(string name, System.Reflection.Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Lib) return IntPtr.Zero;
        if (s_library == IntPtr.Zero)
        {
            s_library = LoadLibraryExW(Path.Combine(Folder, "thorbergamot.dll"), IntPtr.Zero, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
        }
        return s_library;
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern IntPtr thor_translator_create(byte[] sourceLanguage, byte[] targetLanguage, byte[] model, nuint modelSize,
        byte[]? lex, nuint lexSize, byte[] vocab, nuint vocabSize, byte[] error, int errorCapacity);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern IntPtr thor_translator_translate(IntPtr handle, byte[] text, byte[] error, int errorCapacity);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void thor_translator_free(IntPtr text);

    public static TranslateResult Translate(TranslateRequest request)
    {
        if (!IsAvailable) throw new EngineException(WorkerErrorCode.Unknown, "No se encontró el traductor (carpeta «traductor») junto al programa.");
        IntPtr engine = GetEngine(request.Pair);
        var error = new byte[512];
        byte[] text = [.. Encoding.UTF8.GetBytes(request.Text), 0];
        IntPtr result = thor_translator_translate(engine, text, error, error.Length);
        if (result == IntPtr.Zero) throw new EngineException(WorkerErrorCode.Unknown, "No se pudo traducir: " + ErrorText(error));
        try
        {
            return new TranslateResult(Marshal.PtrToStringUTF8(result) ?? "");
        }
        finally
        {
            thor_translator_free(result);
        }
    }

    private static IntPtr GetEngine(string pair)
    {
        if (s_engines.TryGetValue(pair, out var existing)) return existing;
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Folder, "manifest.json")));
        if (!manifest.RootElement.TryGetProperty("pairs", out var pairs) || !pairs.TryGetProperty(pair, out var entry))
        {
            throw new EngineException(WorkerErrorCode.InvalidRequest, $"El traductor no tiene modelos para {pair}.");
        }
        byte[] model = LoadVerified(entry, "model");
        byte[] lex = LoadVerified(entry, "lex");
        byte[] vocab = LoadVerified(entry, "vocab");
        string[] langs = pair.Split('-');
        var error = new byte[512];
        IntPtr handle = thor_translator_create([.. Encoding.ASCII.GetBytes(langs[0]), 0], [.. Encoding.ASCII.GetBytes(langs[1]), 0],
            model, (nuint)model.Length, lex, (nuint)lex.Length, vocab, (nuint)vocab.Length, error, error.Length);
        if (handle == IntPtr.Zero) throw new EngineException(WorkerErrorCode.Unknown, "No se pudo cargar el modelo de traducción: " + ErrorText(error));
        s_engines[pair] = handle;
        return handle;
    }

    /// <summary>Lee un archivo del modelo y comprueba tamaño y SHA-256 en memoria, antes de usarlo.</summary>
    private static byte[] LoadVerified(JsonElement entry, string kind)
    {
        var item = entry.GetProperty(kind);
        string relative = item.GetProperty("file").GetString() ?? "";
        long size = item.GetProperty("size").GetInt64();
        string expected = item.GetProperty("sha256").GetString() ?? "";
        string full = Path.GetFullPath(Path.Combine(Folder, relative));
        if (!full.StartsWith(Path.GetFullPath(Folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || expected.Length != 64)
        {
            throw new EngineException(WorkerErrorCode.Unknown, "El manifiesto del traductor no es válido.");
        }
        byte[] data = File.ReadAllBytes(full);
        string actual = Convert.ToHexStringLower(SHA256.HashData(data));
        if (data.Length != size || !string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new EngineException(WorkerErrorCode.Unknown, $"El archivo del traductor «{relative}» no coincide con su SHA-256: no se carga.");
        }
        return data;
    }

    private static string ErrorText(byte[] error)
    {
        int end = Array.IndexOf(error, (byte)0);
        return Encoding.UTF8.GetString(error, 0, end < 0 ? error.Length : end);
    }
}
