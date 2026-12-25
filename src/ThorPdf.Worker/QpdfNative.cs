using System.Reflection;
using System.Runtime.InteropServices;

namespace ThorPdf.Worker;

/// <summary>
/// API en C de qpdf (qpdf-c.h), cargada dentro del motor aislado: lee y escribe en memoria, sin archivos.
/// El nombre de la DLL cambia con la versión (p. ej. libqpdf30.dll), así que se busca junto al motor.
/// </summary>
internal static class QpdfNative
{
    private const string Lib = "qpdf";

    public const int QPDF_ERRORS = 1 << 1;
    public const int PrintFull = 0;
    public const int PrintNone = 2;

    static QpdfNative()
    {
        NativeLibrary.SetDllImportResolver(typeof(QpdfNative).Assembly, Resolve);
    }

    /// <summary>Fuerza el constructor estático (registro del resolvedor) antes de la primera llamada.</summary>
    public static bool IsAvailable => FindLibrary() is not null;

    /// <summary>Carpeta propia de qpdf (sus bibliotecas MinGW no deben mezclarse con las de Tesseract).</summary>
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "qpdf");

    internal static string? FindLibrary()
    {
        if (!Directory.Exists(Folder)) return null;
        return Directory.EnumerateFiles(Folder, "*qpdf*.dll")
            .Where(f => !Path.GetFileName(f).Contains("test", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.Length)
            .FirstOrDefault();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr LoadLibraryExW(string fileName, IntPtr reserved, uint flags);

    private const uint LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR = 0x100;
    private const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x800;

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        if (name != Lib) return IntPtr.Zero;
        // Dependencias solo desde la carpeta de qpdf y System32, igual que Tesseract.
        string? file = FindLibrary();
        return file is null ? IntPtr.Zero : LoadLibraryExW(file, IntPtr.Zero, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern IntPtr qpdf_init();

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void qpdf_cleanup(ref IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void qpdf_silence_errors(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_read_memory(IntPtr qpdf, byte[] description, byte[] buffer, ulong size, byte[]? password);

    /// <summary>Lo mismo desde memoria nativa: qpdf la lee sin copiarla, así que debe seguir viva hasta <see cref="qpdf_cleanup"/>.</summary>
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_read_memory(IntPtr qpdf, byte[] description, IntPtr buffer, ulong size, byte[]? password);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_init_write_memory(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void qpdf_set_r6_encryption_parameters2(IntPtr qpdf, byte[] userPassword, byte[] ownerPassword,
        int allowAccessibility, int allowExtract, int allowAssemble, int allowAnnotateAndForm, int allowFormFilling,
        int allowModifyOther, int print, int encryptMetadata);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_write(IntPtr qpdf);

    // Manejo de objetos (qpdf_oh): se usa para quitar claves del catálogo y de las páginas.
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_get_root(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_oh_has_key(IntPtr qpdf, uint oh, byte[] key);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void qpdf_oh_remove_key(IntPtr qpdf, uint oh, byte[] key);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_get_num_pages(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_get_page_n(IntPtr qpdf, UIntPtr index);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void qpdf_oh_release_all(IntPtr qpdf);

    // Recorrer todos los objetos del archivo, uno por uno.
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void qpdf_oh_release(IntPtr qpdf, uint oh);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_get_object_by_id(IntPtr qpdf, int objectNumber, int generation);

    /// <summary>El objeto escrito como en el PDF, con sus nombres sin códigos (no se copia: válido hasta la próxima llamada a qpdf).</summary>
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern IntPtr qpdf_oh_unparse_resolved(IntPtr qpdf, uint oh);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_oh_is_indirect(IntPtr qpdf, uint oh);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_oh_is_stream(IntPtr qpdf, uint oh);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_oh_get_int_value_as_int(IntPtr qpdf, uint oh);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_get_trailer(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_oh_get_key(IntPtr qpdf, uint oh, byte[] key);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void qpdf_oh_replace_key(IntPtr qpdf, uint oh, byte[] key, uint item);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_oh_is_array(IntPtr qpdf, uint oh);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_oh_is_dictionary(IntPtr qpdf, uint oh);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_oh_get_array_n_items(IntPtr qpdf, uint oh);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_oh_get_array_item(IntPtr qpdf, uint oh, int n);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_oh_is_name_and_equals(IntPtr qpdf, uint oh, byte[] name);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_oh_new_array(IntPtr qpdf);

    // Objetos nuevos (crear campos de formulario).
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_oh_new_dictionary(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_oh_new_integer(IntPtr qpdf, long value);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_oh_new_real_from_double(IntPtr qpdf, double value, int decimalPlaces);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_oh_new_unicode_string(IntPtr qpdf, byte[] utf8);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_oh_new_null(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_oh_new_stream(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void qpdf_oh_replace_stream_data(IntPtr qpdf, uint stream, byte[] buffer, UIntPtr length, uint filter, uint decodeParms);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_oh_get_dict(IntPtr qpdf, uint oh);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_make_indirect_object(IntPtr qpdf, uint oh);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_has_error(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_oh_new_name(IntPtr qpdf, byte[] name);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint qpdf_oh_new_bool(IntPtr qpdf, int value);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_oh_is_string(IntPtr qpdf, uint oh);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_oh_is_name(IntPtr qpdf, uint oh);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_oh_is_null(IntPtr qpdf, uint oh);

    /// <summary>Bytes de una cadena PDF (no se copian: válidos hasta la próxima llamada a qpdf).</summary>
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern IntPtr qpdf_oh_get_binary_string_value(IntPtr qpdf, uint oh, out UIntPtr length);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void qpdf_oh_begin_dict_key_iter(IntPtr qpdf, uint dict);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_oh_dict_more_keys(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern IntPtr qpdf_oh_dict_next_key(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int qpdf_more_warnings(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern IntPtr qpdf_next_warning(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void qpdf_oh_append_item(IntPtr qpdf, uint oh, uint item);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern UIntPtr qpdf_get_buffer_length(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern IntPtr qpdf_get_buffer(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern IntPtr qpdf_get_error(IntPtr qpdf);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern IntPtr qpdf_get_error_full_text(IntPtr qpdf, IntPtr error);
}
