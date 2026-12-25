using System.IO;
using Microsoft.Win32.SafeHandles;
using ThorPdf.App.Engine;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App.ViewModels;

/// <summary>El documento y sus archivos en el disco: escribirlo con sus cambios y saber si otro programa los tocó.</summary>
public sealed partial class DocumentViewModel
{
    /// <summary>Cómo eran, la última vez que THOR los vio, los archivos que abrió o guardó con este documento.</summary>
    private readonly Dictionary<string, FileStamp> _known = new(StringComparer.OrdinalIgnoreCase);

    internal void Remember(string path, FileStamp stamp) => _known[Path.GetFullPath(path)] = stamp;

    /// <summary>Cómo era el archivo de la pestaña la última vez que THOR lo vio.</summary>
    internal FileStamp? KnownStamp => _known.TryGetValue(FilePath, out var stamp) ? stamp : null;

    /// <summary>
    /// En esa ruta estaba un archivo de este documento y ya no hay ninguno, pero la carpeta sigue ahí. Si tampoco está la carpeta, el
    /// problema es otro: una unidad desconectada.
    /// </summary>
    internal bool HasLost(string path)
    {
        path = Path.GetFullPath(path);
        return _known.ContainsKey(path) && !File.Exists(path) && Directory.Exists(Path.GetDirectoryName(path));
    }

    /// <summary>
    /// El archivo sigue como THOR lo vio la última vez, y se puede reemplazar sin perder nada de otro programa. Si lo sustituyeron por
    /// una copia idéntica (una carpeta sincronizada lo hace), también.
    /// </summary>
    /// <returns>Null si no es un archivo de este documento: entonces ya decidió el usuario.</returns>
    internal async Task<bool?> IsAsKnownAsync(string path, SafeFileHandle now)
    {
        path = Path.GetFullPath(path);
        if (!_known.TryGetValue(path, out var before)) return null;
        var stamp = FileStamp.Of(now);
        if (stamp == before) return true;
        // Es otro archivo en el mismo lugar. THOR todavía tiene abierto el anterior: solo en este caso, raro, se comparan enteros.
        if (stamp.SameFile(before) || stamp.Length != before.Length || _sourceFile is not { SafeFileHandle.IsClosed: false } source ||
            FileStamp.Of(source.SafeFileHandle) != before || !await Task.Run(() => SameContent(source.SafeFileHandle, now, stamp.Length))) return false;
        _known[path] = stamp;
        return true;
    }

    private static bool SameContent(SafeFileHandle a, SafeFileHandle b, long length)
    {
        try
        {
            byte[] left = new byte[1 << 20], right = new byte[1 << 20];
            for (long at = 0; at < length;)
            {
                int read = RandomAccess.Read(a, left, at);
                if (read <= 0) return false;
                for (int filled = 0; filled < read;)
                {
                    int more = RandomAccess.Read(b, right.AsSpan(filled, read - filled), at + filled);
                    if (more <= 0) return false;
                    filled += more;
                }
                if (!left.AsSpan(0, read).SequenceEqual(right.AsSpan(0, read))) return false;
                at += read;
            }
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Escribe el documento tal como quedaría guardado, por partes: la ventana no lo tiene entero en memoria. Sin cambios pendientes
    /// ni giro es exactamente el mismo archivo, byte por byte: así conserva contraseña, firma, formularios y todo lo demás.
    /// </summary>
    /// <returns>Si lo generó el motor y por lo tanto se puede comprobar con <see cref="RenderClient.VerifyFileAsync"/>.</returns>
    public async Task<bool> WriteWithChangesAsync(SaveDocumentRequest request, Stream target)
    {
        if (request.QuarterTurns == 0 && !HasUnsavedChanges && _contentIsSource && _sourceFile is { SafeFileHandle.IsClosed: false } file &&
            file.Length == _sourceLength && file.Length <= Limits.MaxDocumentBytes && File.GetLastWriteTimeUtc(file.SafeFileHandle) == _sourceWritten)
        {
            FrameIO.Reserve(target, _sourceLength); // si no cabe, se sabe antes de empezar
            byte[] part = new byte[1 << 20];
            for (long at = 0; at < _sourceLength;)
            {
                int read = await RandomAccess.ReadAsync(file.SafeFileHandle, part, at, _lifetime.Token);
                if (read == 0) throw new IOException(L.T("El archivo cambió desde que se abrió."));
                await target.WriteAsync(part.AsMemory(0, read), _lifetime.Token);
                at += read;
            }
            return false;
        }
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        await client.SaveToAsync(request, target, _lifetime.Token);
        return true;
    }

    /// <summary>Lo mismo, en memoria.</summary>
    public async Task<byte[]> SaveWithChangesAsync(SaveDocumentRequest? request = null)
    {
        using var memory = new MemoryStream();
        await WriteWithChangesAsync(request ?? new SaveDocumentRequest(AllowSignatureLoss: true), memory);
        return memory.ToArray();
    }

    /// <summary>Los cambios ya quedaron guardados en un archivo: dejan de contar como pendientes.</summary>
    /// <param name="written">Cómo quedó ese archivo, si THOR lo acaba de escribir: si ya no es así, otro programa lo cambió enseguida.</param>
    /// <returns>Falso si se cambió algo mientras se guardaba: eso no está en el archivo y sigue pendiente.</returns>
    internal bool MarkSaved(string? savedTo = null, FileStamp? written = null)
    {
        if (savedTo is not null && written is { } stamp && HasUnsavedChanges && _client is { ChangedSinceSave: true })
        {
            // Todo sigue como antes de guardar: el archivo de partida, abierto, y todos los cambios para recuperarlos si el motor cae.
            Remember(savedTo, stamp);
            return false;
        }
        // Lo que tiene el motor ahora es exactamente el archivo guardado: la pestaña puede volver a dormirse con él.
        if (savedTo is not null)
        {
            if (written is { } expected) Remember(savedTo, expected);
            try
            {
                var file = new FileStream(savedTo, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.None);
                var now = FileStamp.Of(file.SafeFileHandle);
                if (written is { } mine && !mine.SameAfterRename(now))
                {
                    file.Dispose();
                    _contentIsSource = false;
                }
                else
                {
                    Remember(savedTo, now);
                    KeepSource(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _contentIsSource = false;
            }
        }
        _unsavedAnnotations = 0;
        _recoveryLostHidden = false;
        _undoDepth = 0; // lo guardado ya no se deshace desde aquí
        UnsavedChanged();
        return true;
    }
}
