using System.IO;
using Microsoft.Win32.SafeHandles;

namespace ThorPdf.App;

/// <summary>El archivo de destino ya no es el que THOR abrió o guardó: otro programa lo cambió.</summary>
public sealed class ChangedOutsideException() : IOException(L.T("Otro programa cambió este archivo desde que se abrió en THOR. No se reemplazó, para no perder esos cambios."));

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

    /// <summary>Punto de paso de la escritura, para simular fallos en las pruebas: «escribir», «escrito», «reemplazar».</summary>
    internal static Action<string, string>? Reached { get; set; }

    /// <param name="write">Escribe el contenido en el temporal.</param>
    /// <param name="check">Comprueba el temporal ya cerrado; si lanza, no se reemplaza nada.</param>
    /// <param name="known">Cómo era el destino la última vez que THOR lo vio, si lo conoce: si cambió, no se reemplaza.</param>
    /// <returns>Cómo quedó el archivo.</returns>
    public static async Task<FileStamp> WriteAsync(string target, Func<FileStream, Task> write, Func<SafeFileHandle, long, Task>? check = null,
        Func<SafeFileHandle, Task<bool>>? known = null)
    {
        target = Path.GetFullPath(target);
        string temp = Beside(target, TempSuffix);
        try
        {
            Reached?.Invoke("escribir", temp);
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.WriteThrough))
            {
                await write(file);
                await Task.Run(() => file.Flush(flushToDisk: true));
            }
            Reached?.Invoke("escrito", temp);
            FileStamp written;
            using (var file = File.OpenHandle(temp, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                written = FileStamp.Of(file);
                if (check is not null) await check(file, written.Length);
            }
            Reached?.Invoke("reemplazar", target);
            // Lo último antes de reemplazar es mirar el destino otra vez. Mientras se reemplaza queda abierto sin permitir escribir en él.
            using (var guard = known is null ? null : OpenExisting(target))
            {
                if (guard is not null && !await known!(guard)) throw new ChangedOutsideException();
                // Windows deja cambiarle el nombre a un archivo de solo lectura: sin esto se reemplazaría igual.
                if (File.Exists(target) && File.GetAttributes(target).HasFlag(FileAttributes.ReadOnly)) throw new UnauthorizedAccessException();
                await ReplaceAsync(temp, target);
            }
            RemoveLeftovers(target);
            return written;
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

    private static string Beside(string target, string suffix) =>
        Path.Combine(Path.GetDirectoryName(target)!, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}{suffix}");

    /// <summary>Un antivirus o el indizador pueden retener un instante el archivo recién escrito: se insiste un poco.</summary>
    private static async Task ReplaceAsync(string temp, string target)
    {
        for (int wait = 100; ; wait *= 2)
        {
            try
            {
                ReplaceWith(temp, target);
                return;
            }
            catch (Exception ex) when (wait <= 400 && ex is IOException or UnauthorizedAccessException && ex is not OriginalMovedException && SaveProblem.IsLocked(ex))
            {
                await Task.Delay(wait);
            }
        }
    }

    /// <summary>
    /// Pone el temporal en lugar del destino. Si el destino es un PDF abierto en THOR (su motor lo lee del disco), en
    /// algunos equipos Windows no deja reemplazarlo directamente: entonces se renombra el anterior y se borra (el
    /// motor sigue leyendo esa versión hasta cerrar la pestaña, y Windows la elimina entonces).
    /// </summary>
    private static void ReplaceWith(string temp, string target)
    {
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
        try
        {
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
