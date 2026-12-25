using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>El archivo de destino ya no es el que THOR abrió o guardó: otro programa lo cambió.</summary>
public sealed class ChangedOutsideException(bool whileSaving = false) : IOException(whileSaving
    ? L.T("Otro programa cambió ese archivo mientras se guardaba. No se reemplazó, para no perder esos cambios.")
    : L.T("Otro programa cambió este archivo desde que se abrió en THOR. No se reemplazó, para no perder esos cambios."));

/// <summary>El archivo que se iba a reemplazar ya no está en su carpeta: se eliminó, se movió o cambió de nombre.</summary>
public sealed class OriginalMissingException() : IOException(
    L.T("El archivo original ya no está en su carpeta: se eliminó, se movió o cambió de nombre mientras estaba abierto en THOR."));

/// <summary>No cabe en el disco, con las cifras: cuánto hacía falta y cuánto quedaba libre para este usuario.</summary>
public sealed class DiskFullException(long needed, long available, IOException inner) : IOException(inner.Message, inner)
{
    public long Needed { get; } = needed;
    public long Available { get; } = available;
}

/// <summary>El reemplazo quedó a medias y no se pudo deshacer: el archivo anterior está completo, pero con otro nombre.</summary>
public sealed class OriginalMovedException(string where, Exception inner)
    : IOException(L.F($"No se pudo terminar el reemplazo. El archivo anterior está completo, con otro nombre, en:\n{where}"), inner);

/// <summary>
/// Escribir un archivo sin que nunca quede a medias: se escribe entero en un temporal de la misma carpeta, se comprueba y solo
/// entonces reemplaza al anterior. Si algo falla antes, el anterior sigue intacto y el temporal se borra.
/// </summary>
internal static class SafeFile
{
    internal const string TempSuffix = ".thor-tmp", OldSuffix = ".thor-old";

    /// <summary>Punto de paso de la escritura, para simular fallos en las pruebas: «escribir», «escrito», «reemplazar», «reintentar», «apartado».</summary>
    internal static Action<string, string>? Reached { get; set; }

    /// <param name="write">Escribe el contenido en el temporal.</param>
    /// <param name="check">Comprueba el temporal ya cerrado; si lanza, no se reemplaza nada.</param>
    /// <param name="known">Si el destino sigue como THOR lo vio la última vez; null si no lo conoce. Entonces basta con que no cambie
    /// mientras se guarda.</param>
    /// <param name="missing">Se llama si en el destino no hay ningún archivo, al empezar y justo antes de ponerlo; si lanza, no se crea.</param>
    /// <returns>Cómo quedó el archivo.</returns>
    public static async Task<FileStamp> WriteAsync(string target, Func<FileStream, Task> write, Func<SafeFileHandle, long, Task>? check = null,
        Func<SafeFileHandle, Task<bool?>>? known = null, Action? missing = null)
    {
        target = Path.GetFullPath(target);
        string temp = Beside(target, TempSuffix);
        var destination = new Destination(target, known, missing);
        long needed = 0;
        try
        {
            Reached?.Invoke("escribir", temp);
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.WriteThrough))
            {
                try
                {
                    await write(file);
                    await Task.Run(() => file.Flush(flushToDisk: true));
                }
                catch (IOException ex) when (SaveProblem.IsDiskFull(ex))
                {
                    needed = ex.Data[FrameIO.NeededBytes] as long? ?? file.Length;
                    throw;
                }
            }
            Reached?.Invoke("escrito", temp);
            FileStamp written;
            using (var file = File.OpenHandle(temp, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                written = FileStamp.Of(file);
                if (check is not null) await check(file, written.Length);
            }
            Reached?.Invoke("reemplazar", target);
            await ReplaceAsync(temp, destination);
            RemoveLeftovers(target);
            return written;
        }
        catch (IOException ex) when (needed > 0)
        {
            Discard(temp); // primero: lo que alcanzó a ocupar también queda libre
            // Si ahora sí alcanza, o Windows no lo informa, no hay una cifra que explique el error: se avisa sin ella.
            if (Available(Path.GetDirectoryName(target)!) is { } available && available < needed) throw new DiskFullException(needed, available, ex);
            throw;
        }
        finally
        {
            Discard(temp);
        }
    }

    /// <summary>El archivo, para mirarlo, o null si no existe. Lanza si otro programa lo tiene bloqueado.</summary>
    public static SafeFileHandle? OpenExisting(string path)
    {
        try
        {
            return File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Espacio que este usuario puede usar en la unidad de esa carpeta, o null si Windows no lo informa.</summary>
    private static long? Available(string folder) =>
        GetDiskFreeSpaceEx(folder.EndsWith('\\') ? folder : folder + "\\", out ulong available, out _, out _) ? (long)Math.Min(available, long.MaxValue) : null;

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string folder, out ulong available, out ulong total, out ulong free);

    private static string Beside(string target, string suffix) =>
        Path.Combine(Path.GetDirectoryName(target)!, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}{suffix}");

    /// <summary>El archivo que se va a reemplazar, y cómo era al empezar a guardar.</summary>
    private sealed class Destination
    {
        private readonly Func<SafeFileHandle, Task<bool?>>? _known;
        private readonly Action? _missing;
        private FileStamp? _first;
        private bool _seen;

        public string Path { get; }

        public Destination(string path, Func<SafeFileHandle, Task<bool?>>? known, Action? missing)
        {
            (Path, _known, _missing) = (path, known, missing);
            try
            {
                using var now = OpenExisting(path);
                _first = now is null ? null : FileStamp.Of(now);
                _seen = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // En uso o sin permiso: se verá, y se explicará, al reemplazarlo.
            }
            if (_seen && _first is null) missing?.Invoke();
        }

        /// <summary>
        /// Abre el archivo y comprueba que se pueda reemplazar sin perder nada ajeno. Mientras siga abierto nadie puede escribir en él,
        /// pero sí poner otro en su lugar: hay que llamarlo antes de cada intento. No lee el contenido.
        /// </summary>
        /// <returns>El archivo abierto, o null si no hay ninguno.</returns>
        public async Task<SafeFileHandle?> CheckAsync()
        {
            var guard = OpenExisting(Path);
            try
            {
                if (guard is null) _missing?.Invoke();
                FileStamp? now = guard is null ? null : FileStamp.Of(guard);
                bool? same = guard is null || _known is null ? null : await _known(guard);
                if (same == false) throw new ChangedOutsideException();
                if (same is null && now is not null && _seen && now != _first) throw new ChangedOutsideException(whileSaving: true);
                if (!_seen) (_first, _seen) = (now, true);
                // Windows deja cambiarle el nombre a un archivo de solo lectura: sin esto se reemplazaría igual.
                if (IsReadOnly) throw new UnauthorizedAccessException();
                return guard;
            }
            catch
            {
                guard?.Dispose();
                throw;
            }
        }

        public bool IsReadOnly => File.Exists(Path) && File.GetAttributes(Path).HasFlag(FileAttributes.ReadOnly);
    }

    /// <summary>
    /// Un antivirus o el indizador pueden retener un instante el archivo recién escrito: se insiste un poco. En cada intento se mira
    /// otra vez el destino, porque durante la espera otro programa pudo cambiarlo.
    /// </summary>
    private static async Task ReplaceAsync(string temp, Destination destination)
    {
        for (int wait = 100; ; wait *= 2)
        {
            try
            {
                using var guard = await destination.CheckAsync();
                ReplaceWith(temp, destination.Path, guard);
                return;
            }
            catch (Exception ex) when (wait <= 400 && ex is IOException or UnauthorizedAccessException && ex is not OriginalMovedException && SaveProblem.IsLocked(ex) &&
                !destination.IsReadOnly)
            {
                Reached?.Invoke("reintentar", destination.Path);
                await Task.Delay(wait);
            }
        }
    }

    /// <summary>
    /// Pone el temporal en lugar del destino. Si el destino es un PDF abierto en THOR (su motor lo lee del disco), en
    /// algunos equipos Windows no deja reemplazarlo directamente: entonces se renombra el anterior y se borra (el
    /// motor sigue leyendo esa versión hasta cerrar la pestaña, y Windows la elimina entonces).
    /// </summary>
    /// <param name="guard">El archivo que se comprobó. Si no había ninguno, nunca se reemplaza uno que aparezca después.</param>
    private static void ReplaceWith(string temp, string target, SafeFileHandle? guard)
    {
        if (guard is null)
        {
            try
            {
                File.Move(temp, target);
                return;
            }
            catch (IOException) when (File.Exists(target) && File.Exists(temp))
            {
                throw new ChangedOutsideException(whileSaving: true);
            }
        }
        try
        {
            File.Move(temp, target, overwrite: true);
            return;
        }
        catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && File.Exists(target) && File.Exists(temp))
        {
            // sigue abajo
        }
        string old = Beside(target, OldSuffix);
        File.Move(target, old);
        Reached?.Invoke("apartado", old);
        try
        {
            if (!IsSame(old, guard)) throw new ChangedOutsideException(whileSaving: true); // se apartó uno que nadie comprobó
            File.Move(temp, target);
        }
        catch (Exception ex)
        {
            try
            {
                File.Move(old, target); // se deja todo como estaba
            }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException)
            {
                throw new OriginalMovedException(old, ex);
            }
            throw;
        }
        Discard(old);
    }

    /// <summary>Son el mismo archivo ahora. Se preguntan los dos a la vez: en FAT la identidad cambia con el nombre.</summary>
    private static bool IsSame(string path, SafeFileHandle guard)
    {
        using var file = OpenExisting(path);
        return file is not null && FileStamp.Of(file).SameFile(FileStamp.Of(guard));
    }

    /// <summary>
    /// Temporales de este mismo archivo que quedaron de un corte de luz o de un cierre forzado. Solo los de THOR, por su nombre
    /// exacto, y con más de un día. Un «.thor-old» no se toca: podría ser la única copia.
    /// </summary>
    private static void RemoveLeftovers(string target)
    {
        try
        {
            string start = $".{Path.GetFileName(target)}.";
            foreach (string file in Directory.EnumerateFiles(Path.GetDirectoryName(target)!, "*" + TempSuffix))
            {
                string name = Path.GetFileName(file);
                if (name.StartsWith(start, StringComparison.OrdinalIgnoreCase) && Guid.TryParseExact(name[start.Length..^TempSuffix.Length], "N", out _) &&
                    DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(1))
                {
                    Discard(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // limpiar no es parte de guardar
        }
    }

    /// <summary>Borra sin tapar el error que se esté informando ni convertir en error un guardado que salió bien.</summary>
    private static void Discard(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
