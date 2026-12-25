using System.Reflection;
using System.Runtime.InteropServices;

namespace ThorPdf.Worker;

/// <summary>
/// Cómo se carga cada biblioteca que no está en la carpeta principal. .NET admite un solo buscador por programa: con uno por biblioteca, usar una segunda en el mismo motor fallaba.
/// </summary>
internal static class NativeModules
{
    private static readonly Dictionary<string, Func<IntPtr>> s_loaders = [];

    static NativeModules() => NativeLibrary.SetDllImportResolver(typeof(NativeModules).Assembly, Resolve);

    public static void Register(string name, Func<IntPtr> load)
    {
        lock (s_loaders) s_loaders[name] = load;
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        lock (s_loaders) return s_loaders.TryGetValue(name, out var load) ? load() : IntPtr.Zero;
    }
}
