using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;

namespace ThorPdf.App.Signatures;

/// <summary>Una firma manuscrita guardada: trazos con puntos de 0 a 1 dentro de su recuadro, y la proporción ancho/alto.</summary>
public sealed record SavedSignature(Guid Id, string Name, double Aspect, List<List<Point>> Strokes, DateTime Created);

/// <summary>
/// Firmas guardadas en el equipo, en %LOCALAPPDATA%\ThorPdf\Firmas, cifradas con DPAPI para el usuario de Windows
/// actual: otro usuario del mismo equipo, o el archivo copiado a otro equipo, no puede leerlas. Nunca salen del equipo.
/// </summary>
public static class SignatureStore
{
    public const int MaxSignatures = 20;
    private const string Extension = ".firma";
    private static readonly byte[] Entropy = "THOR PDF · firmas manuscritas · v1"u8.ToArray();

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ThorPdf", "Firmas");

    private sealed record Stored(Guid Id, string Name, double Aspect, double[][] Strokes, DateTime Created);

    public static List<SavedSignature> LoadAll()
    {
        var result = new List<SavedSignature>();
        if (!Directory.Exists(Folder)) return result;
        foreach (string file in Directory.EnumerateFiles(Folder, "*" + Extension).Take(MaxSignatures * 2))
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length > 4 * 1024 * 1024) continue;
                byte[] json = Dpapi.Unprotect(File.ReadAllBytes(file), Entropy);
                var stored = JsonSerializer.Deserialize<Stored>(json);
                if (stored is null || stored.Strokes.Length == 0 || !double.IsFinite(stored.Aspect) || stored.Aspect <= 0) continue;
                var strokes = stored.Strokes
                    .Select(s => Enumerable.Range(0, s.Length / 2)
                        .Select(i => new Point(Math.Clamp(s[2 * i], 0, 1), Math.Clamp(s[2 * i + 1], 0, 1))).ToList())
                    .Where(s => s.Count > 0).ToList();
                result.Add(new SavedSignature(stored.Id, stored.Name, stored.Aspect, strokes, stored.Created));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicFailure)
            {
                // Una firma ilegible (de otro usuario o dañada) se ignora.
            }
        }
        return [.. result.OrderBy(s => s.Created)];
    }

    public static void Save(SavedSignature signature)
    {
        Directory.CreateDirectory(Folder);
        var stored = new Stored(signature.Id, signature.Name, signature.Aspect,
            [.. signature.Strokes.Select(s => s.SelectMany(p => new[] { Math.Round(p.X, 4), Math.Round(p.Y, 4) }).ToArray())],
            signature.Created);
        byte[] data = Dpapi.Protect(JsonSerializer.SerializeToUtf8Bytes(stored), Entropy);
        string target = Path.Combine(Folder, signature.Id.ToString("N") + Extension);
        string temp = target + ".tmp";
        File.WriteAllBytes(temp, data);
        File.Move(temp, target, overwrite: true);
    }

    public static void Delete(Guid id)
    {
        string file = Path.Combine(Folder, id.ToString("N") + Extension);
        if (!File.Exists(file)) return;
        // Se sobrescribe antes de borrar (el contenido ya está cifrado; esto evita dejar el cifrado en disco sin necesidad).
        long length = new FileInfo(file).Length;
        File.WriteAllBytes(file, new byte[length]);
        File.Delete(file);
    }
}

public sealed class CryptographicFailure(string message) : Exception(message);

/// <summary>DPAPI (CryptProtectData) por P/Invoke: cifra con la clave del usuario de Windows actual.</summary>
internal static class Dpapi
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    private const int UiForbidden = 0x1;

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob dataIn, string? description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr LocalFree(IntPtr memory);

    public static byte[] Protect(byte[] data, byte[] entropy) => Run(data, entropy, protect: true);

    public static byte[] Unprotect(byte[] data, byte[] entropy) => Run(data, entropy, protect: false);

    private static byte[] Run(byte[] data, byte[] entropy, bool protect)
    {
        var input = GCHandle.Alloc(data, GCHandleType.Pinned);
        var salt = GCHandle.Alloc(entropy, GCHandleType.Pinned);
        try
        {
            var inBlob = new DataBlob { Size = data.Length, Data = input.AddrOfPinnedObject() };
            var saltBlob = new DataBlob { Size = entropy.Length, Data = salt.AddrOfPinnedObject() };
            DataBlob outBlob;
            bool ok = protect
                ? CryptProtectData(ref inBlob, "THOR PDF", ref saltBlob, IntPtr.Zero, IntPtr.Zero, UiForbidden, out outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, ref saltBlob, IntPtr.Zero, IntPtr.Zero, UiForbidden, out outBlob);
            if (!ok) throw new CryptographicFailure(L.F($"DPAPI falló (error {Marshal.GetLastWin32Error()})."));
            try
            {
                var result = new byte[outBlob.Size];
                Marshal.Copy(outBlob.Data, result, 0, outBlob.Size);
                return result;
            }
            finally
            {
                LocalFree(outBlob.Data);
            }
        }
        finally
        {
            input.Free();
            salt.Free();
        }
    }
}
