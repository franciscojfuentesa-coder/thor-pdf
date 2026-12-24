using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ThorPdf.App;

/// <summary>
/// Cómo reconocer si un archivo del disco sigue siendo el que THOR abrió o guardó. La identidad la da el sistema de archivos: si
/// otro programa lo sustituye por otro, cambia aunque el tamaño y la fecha sean los mismos. No se lee el contenido.
/// </summary>
internal readonly record struct FileStamp(ulong Volume, ulong IdLow, ulong IdHigh, long Length, DateTime Written)
{
    public static FileStamp Of(SafeFileHandle file)
    {
        var (volume, low, high) = Identity(file);
        return new FileStamp(volume, low, high, RandomAccess.GetLength(file), File.GetLastWriteTimeUtc(file));
    }

    public bool SameFile(FileStamp other) => (Volume, IdLow, IdHigh) == (other.Volume, other.IdLow, other.IdHigh);

    /// <summary>
    /// El mismo archivo después de cambiarle el nombre. En una memoria USB (FAT, exFAT) la identidad depende de dónde está anotado
    /// el nombre, y la fecha se guarda con hasta dos segundos de diferencia.
    /// </summary>
    public bool SameAfterRename(FileStamp other) => Length == other.Length && (Written - other.Written).Duration() <= TimeSpan.FromSeconds(2);

    private static (ulong Volume, ulong Low, ulong High) Identity(SafeFileHandle file)
    {
        if (GetFileInformationByHandleEx(file, FileIdInfo, out var id, Marshal.SizeOf<FILE_ID_INFO>())) return (id.Volume, id.Low, id.High);
        // FAT, exFAT y algunas unidades de red no tienen el identificador largo.
        if (GetFileInformationByHandle(file, out var info)) return (info.Volume, ((ulong)info.IndexHigh << 32) | info.IndexLow, 0);
        return default;
    }

    private const int FileIdInfo = 18;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_ID_INFO
    {
        public ulong Volume, Low, High;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint Attributes;
        public long Created, Accessed, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, out FILE_ID_INFO info, int size);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out BY_HANDLE_FILE_INFORMATION info);
}
