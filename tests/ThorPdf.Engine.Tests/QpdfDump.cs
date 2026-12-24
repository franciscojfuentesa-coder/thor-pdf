using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace ThorPdf.Engine.Tests;

/// <summary>
/// Reescribe un PDF con qpdf sin compresión (flujos decodificados, sin flujos de objetos) para buscar restos en los
/// bytes: así un dato no puede esconderse dentro de un flujo comprimido.
/// </summary>
internal static class QpdfDump
{
    private const string Lib = "qpdf";

    static QpdfDump()
    {
        NativeLibrary.SetDllImportResolver(typeof(QpdfDump).Assembly, (name, _, _) =>
        {
            if (name != Lib) return IntPtr.Zero;
            // La misma DLL y carpeta que usa el motor (carpeta «qpdf»).
            string? file = ThorPdf.Worker.QpdfNative.FindLibrary();
            return file is not null && NativeLibrary.TryLoad(file, out var h) ? h : IntPtr.Zero;
        });
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr qpdf_init();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void qpdf_cleanup(ref IntPtr q);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void qpdf_silence_errors(IntPtr q);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int qpdf_read_memory(IntPtr q, byte[] name, byte[] buffer, ulong size, byte[]? password);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int qpdf_init_write_memory(IntPtr q);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void qpdf_set_stream_data_mode(IntPtr q, int mode);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void qpdf_set_decode_level(IntPtr q, int level);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void qpdf_set_object_stream_mode(IntPtr q, int mode);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void qpdf_set_preserve_encryption(IntPtr q, int value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int qpdf_write(IntPtr q);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern UIntPtr qpdf_get_buffer_length(IntPtr q);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr qpdf_get_buffer(IntPtr q);

    public static byte[] Uncompressed(byte[] pdf, string? password = null, bool strict = false)
    {
        IntPtr q = qpdf_init();
        try
        {
            qpdf_silence_errors(q);
            byte[]? pw = password is null ? null : [.. Encoding.UTF8.GetBytes(password), 0];
            // Estricto: tampoco un aviso (1), que es lo que da si tuvo que reparar el archivo.
            if ((qpdf_read_memory(q, "t\0"u8.ToArray(), pdf, (ulong)pdf.Length, pw) & (strict ? 3 : 2)) != 0) throw new InvalidOperationException("qpdf no pudo leer.");
            if ((qpdf_init_write_memory(q) & 2) != 0) throw new InvalidOperationException("qpdf no pudo preparar la escritura.");
            qpdf_set_preserve_encryption(q, 0);
            qpdf_set_object_stream_mode(q, 0);   // qpdf_o_disable
            qpdf_set_stream_data_mode(q, 0);     // qpdf_s_uncompress
            qpdf_set_decode_level(q, 3);         // qpdf_dl_all
            if ((qpdf_write(q) & 2) != 0) throw new InvalidOperationException("qpdf no pudo escribir.");
            var result = new byte[(int)qpdf_get_buffer_length(q)];
            Marshal.Copy(qpdf_get_buffer(q), result, 0, result.Length);
            return result;
        }
        finally
        {
            qpdf_cleanup(ref q);
        }
    }

    /// <summary>El texto no aparece ni en ASCII ni en UTF-16 (directo o en hexadecimal) en el PDF descomprimido.</summary>
    public static void AssertAbsent(byte[] pdf, string secret)
    {
        byte[] plain = Uncompressed(pdf);
        string latin = Encoding.Latin1.GetString(plain);
        byte[] utf16 = Encoding.BigEndianUnicode.GetBytes(secret);
        string hexAscii = Convert.ToHexString(Encoding.ASCII.GetBytes(secret));
        string hexUtf16 = Convert.ToHexString(utf16);
        Xunit.Assert.False(latin.Contains(secret, StringComparison.Ordinal), $"«{secret}» quedó en el archivo (texto).");
        Xunit.Assert.False(plain.AsSpan().IndexOf(utf16) >= 0, $"«{secret}» quedó en el archivo (UTF-16).");
        Xunit.Assert.False(latin.Contains(hexAscii, StringComparison.OrdinalIgnoreCase), $"«{secret}» quedó en el archivo (hexadecimal).");
        Xunit.Assert.False(latin.Contains(hexUtf16, StringComparison.OrdinalIgnoreCase), $"«{secret}» quedó en el archivo (hexadecimal UTF-16).");
    }

    public static bool Contains(byte[] pdf, string token) => Encoding.Latin1.GetString(Uncompressed(pdf)).Contains(token, StringComparison.Ordinal);
}
