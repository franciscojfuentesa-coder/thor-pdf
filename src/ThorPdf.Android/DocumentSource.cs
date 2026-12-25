using Android.Content;
using Android.OS;
using Android.Provider;
using Android.Systems;
using ThorPdf.Core;
using Uri = Android.Net.Uri;

namespace ThorPdf.Movil;

/// <summary>Lo que Android entrega cuando la persona elige un documento: su nombre y un descriptor de solo lectura.</summary>
internal static class DocumentSource
{
    public static (ParcelFileDescriptor File, string Title) Open(Context context, Uri uri)
    {
        // Solo lo que otra aplicación comparte de forma explícita: una ruta «file://» podría apuntar a los archivos privados de THOR.
        if (uri.Scheme != ContentResolver.SchemeContent) throw new IOException(L.T("THOR solo abre los documentos que usted elige en el teléfono."));
        var resolver = context.ContentResolver!;
        string title = "PDF";
        using (var row = resolver.Query(uri, [IOpenableColumns.DisplayName], null, null, null))
        {
            if (row is not null && row.MoveToFirst() && row.GetString(0) is { Length: > 0 } name) title = name;
        }
        var file = resolver.OpenFileDescriptor(uri, "r") ?? throw new IOException(L.T("No se pudo abrir el archivo."));
        if (CanSeek(file)) return (file, title);
        using (file) return (Copy(context, file), title);
    }

    /// <summary>Pide a Android poder abrir de nuevo este documento, y solo este. Si no se puede (lo compartió otra aplicación por una vez), da igual.</summary>
    public static bool Keep(Context context, Uri uri)
    {
        try
        {
            context.ContentResolver!.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission);
            return true;
        }
        catch (Java.Lang.SecurityException)
        {
            return false;
        }
    }

    public static void Forget(Context context, string address)
    {
        try
        {
            context.ContentResolver!.ReleasePersistableUriPermission(Uri.Parse(address)!, ActivityFlags.GrantReadUriPermission);
        }
        catch (Java.Lang.SecurityException)
        {
            // Ya no lo tenía.
        }
    }

    private static bool CanSeek(ParcelFileDescriptor file)
    {
        try
        {
            Os.Lseek(file.FileDescriptor, 0, OsConstants.SeekCur);
            return file.StatSize > 0;
        }
        catch (ErrnoException)
        {
            return false; // algunos servicios entregan el archivo como un chorro de datos
        }
    }

    /// <summary>El motor lee por partes: si el origen no lo permite, se usa una copia temporal que pierde su nombre de inmediato y desaparece al cerrar.</summary>
    private static ParcelFileDescriptor Copy(Context context, ParcelFileDescriptor source)
    {
        string path = Path.Combine(context.CacheDir!.AbsolutePath, Guid.NewGuid().ToString("N"));
        try
        {
            using (var from = new ParcelFileDescriptor.AutoCloseInputStream(source))
            using (var to = new FileStream(path, FileMode.CreateNew))
            {
                byte[] part = new byte[1 << 16];
                for (int read; (read = from.Read(part)) > 0;)
                {
                    to.Write(part, 0, read);
                    if (to.Length > Limits.MaxDocumentBytes) throw new InvalidDataException(L.F($"El archivo supera el máximo de {Limits.MaxDocumentBytes >> 20} MB."));
                }
            }
            return ParcelFileDescriptor.Open(new Java.IO.File(path), ParcelFileMode.ReadOnly) ?? throw new IOException(L.T("No se pudo abrir el archivo."));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
