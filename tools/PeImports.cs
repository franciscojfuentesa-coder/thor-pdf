// THOR PDF: lector mínimo de tablas de importación y exportación de DLL PE32+ (x64), sin dependencias.
// Lo usa tools/Test-NativeImports.ps1 para comprobar, al compilar, que cada DLL nativa de una carpeta encuentra
// todas las funciones que importa (en la misma carpeta) o que la DLL que pide es del sistema.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

public static class PeImports
{
    public sealed class Info
    {
        public HashSet<string> Exports = new HashSet<string>(StringComparer.Ordinal);
        public Dictionary<string, List<string>> Imports = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    }

    public static Info Read(string path)
    {
        byte[] b = File.ReadAllBytes(path);
        var info = new Info();
        int pe = BitConverter.ToInt32(b, 0x3C);
        if (BitConverter.ToUInt32(b, pe) != 0x00004550) throw new InvalidDataException(path + ": no es PE.");
        int sections = BitConverter.ToUInt16(b, pe + 6);
        int optSize = BitConverter.ToUInt16(b, pe + 20);
        int opt = pe + 24;
        ushort magic = BitConverter.ToUInt16(b, opt);
        if (magic != 0x20B) throw new InvalidDataException(path + ": no es PE32+ (x64).");
        int dirs = opt + 112;
        int sectionTable = opt + optSize;

        Func<uint, int> off = rva =>
        {
            for (int i = 0; i < sections; i++)
            {
                int s = sectionTable + i * 40;
                uint va = BitConverter.ToUInt32(b, s + 12);
                uint vsize = Math.Max(BitConverter.ToUInt32(b, s + 8), BitConverter.ToUInt32(b, s + 16));
                uint raw = BitConverter.ToUInt32(b, s + 20);
                if (rva >= va && rva < va + vsize) return (int)(rva - va + raw);
            }
            throw new InvalidDataException(path + ": dirección fuera de las secciones.");
        };
        Func<int, string> cstr = o =>
        {
            int e = o;
            while (b[e] != 0) e++;
            return Encoding.ASCII.GetString(b, o, e - o);
        };

        uint expRva = BitConverter.ToUInt32(b, dirs);
        if (expRva != 0)
        {
            int e = off(expRva);
            int count = BitConverter.ToInt32(b, e + 24);
            int names = off(BitConverter.ToUInt32(b, e + 32));
            for (int i = 0; i < count; i++) info.Exports.Add(cstr(off(BitConverter.ToUInt32(b, names + i * 4))));
        }

        uint impRva = BitConverter.ToUInt32(b, dirs + 8);
        if (impRva != 0)
        {
            for (int d = off(impRva); ; d += 20)
            {
                uint lookup = BitConverter.ToUInt32(b, d);
                uint nameRva = BitConverter.ToUInt32(b, d + 12);
                uint first = BitConverter.ToUInt32(b, d + 16);
                if (nameRva == 0) break;
                string dll = cstr(off(nameRva));
                List<string> list;
                if (!info.Imports.TryGetValue(dll, out list)) { list = new List<string>(); info.Imports[dll] = list; }
                int t = off(lookup != 0 ? lookup : first);
                for (; ; t += 8)
                {
                    ulong thunk = BitConverter.ToUInt64(b, t);
                    if (thunk == 0) break;
                    if ((thunk & 0x8000000000000000UL) != 0) list.Add("#" + (thunk & 0xFFFF));
                    else list.Add(cstr(off((uint)thunk) + 2));
                }
            }
        }
        return info;
    }

    /// <summary>Errores de la carpeta: DLL que falta o función que la DLL de la carpeta no exporta.</summary>
    public static List<string> Check(string folder, string systemFolder)
    {
        var errors = new List<string>();
        var local = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase);
        foreach (string f in Directory.GetFiles(folder, "*.dll")) local[Path.GetFileName(f)] = Read(f);
        foreach (var dll in local)
        {
            foreach (var import in dll.Value.Imports)
            {
                Info target;
                if (local.TryGetValue(import.Key, out target))
                {
                    foreach (string fn in import.Value)
                    {
                        if (!fn.StartsWith("#") && !target.Exports.Contains(fn))
                            errors.Add(dll.Key + " necesita " + import.Key + "!" + fn + " y no está.");
                    }
                }
                else if (!import.Key.StartsWith("api-ms-win-", StringComparison.OrdinalIgnoreCase) &&
                         !import.Key.StartsWith("ext-ms-", StringComparison.OrdinalIgnoreCase) &&
                         !File.Exists(Path.Combine(systemFolder, import.Key)))
                {
                    errors.Add(dll.Key + " necesita " + import.Key + ", que no está en la carpeta ni en Windows.");
                }
            }
        }
        return errors;
    }
}
