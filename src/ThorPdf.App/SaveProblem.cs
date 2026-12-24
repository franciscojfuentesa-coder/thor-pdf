using System.IO;
using ThorPdf.App.Engine;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>Qué hacer cuando no se pudo guardar.</summary>
internal enum SaveChoice
{
    Cancel,
    Retry,
    Elsewhere,
    Recreate,
}

/// <summary>Por qué no se pudo guardar, dicho de forma que se sepa qué hacer.</summary>
/// <param name="Title">Qué pasó, en pocas palabras y sin punto final.</param>
/// <param name="Advice">Qué se puede hacer.</param>
/// <param name="CanRetry">Puede arreglarse sin cambiar de archivo: hacer espacio, cerrar otro programa, volver a conectar la unidad.</param>
/// <param name="Unverified">El resultado no pasó la comprobación: solo se puede guardar aparte, sin reemplazar nada.</param>
/// <param name="CanRecreate">El archivo ya no está: se puede volver a crear en el mismo lugar.</param>
/// <param name="Figures">Espacio disponible, necesario y el que falta, si se conocen.</param>
internal sealed record SaveProblem(string Title, string Advice, bool CanRetry, bool Unverified = false, bool CanRecreate = false, string? Figures = null)
{
    public string Text => Figures is null ? $"{Title}. {Advice}" : $"{Title}. {Advice} {Figures}";

    /// <summary>Null si no es un problema conocido: entonces se muestra el detalle técnico.</summary>
    public static SaveProblem? From(Exception ex) => ex switch
    {
        ChangedOutsideException => new(L.T("Otro programa cambió este archivo"),
            L.T("No se reemplazó, para no perder esos cambios. Guarde su versión con otro nombre."), CanRetry: false),
        OriginalMissingException => new(L.T("El archivo original ya no está en su carpeta"),
            L.T("Se eliminó, se movió o cambió de nombre mientras estaba abierto en THOR."), CanRetry: false, CanRecreate: true),
        OriginalMovedException => null,
        EngineErrorException { Code: WorkerErrorCode.VerificationFailed } => new(L.T("El archivo guardado no pasó la comprobación"),
            $"{Reason(ex.Message)} {L.T("Puede guardar una copia aparte para revisarla.")}", CanRetry: false, Unverified: true),
        PathTooLongException => TooLong,
        DirectoryNotFoundException => Gone,
        UnauthorizedAccessException => Forbidden,
        DiskFullException full => From(full.InnerException!) is { } problem ? problem with { Figures = Space(full.Needed, full.Available) } : null,
        IOException => Code(ex) switch
        {
            39 or 112 => new(L.T("No hay espacio suficiente en el disco"), L.T("Libere espacio y vuelva a intentarlo, o guarde en otra unidad."), CanRetry: true),
            1295 => new(L.T("Se alcanzó el límite de espacio asignado a su usuario en esa unidad"),
                L.T("Libere espacio y vuelva a intentarlo, o guarde en otra unidad."), CanRetry: true),
            32 or 33 => new(L.T("Otro programa tiene abierto ese archivo"), L.T("Ciérrelo y vuelva a intentarlo, o guarde con otro nombre."), CanRetry: true),
            5 or 19 => Forbidden,
            2 or 3 or 15 or 21 or 53 or 55 or 59 or 64 or 67 or 121 or 433 or 483 or 1006 or 1112 or 1167 or 1231 => Gone,
            23 or 29 or 31 or 1117 or 1392 or 1393 => new(L.T("La unidad informó un error al escribir"), L.T("Puede estar dañada: guarde en otra."), CanRetry: true),
            206 => TooLong,
            223 => new(L.T("El archivo es demasiado grande para el formato de esa unidad"), L.T("Guárdelo en otra unidad."), CanRetry: false),
            _ => null,
        },
        _ => null,
    };

    // Propiedades y no campos: el idioma puede cambiar con la aplicación abierta.
    private static SaveProblem TooLong => new(L.T("El nombre o la carpeta son demasiado largos"), L.T("Guárdelo con un nombre más corto o en otra carpeta."), CanRetry: false);
    private static SaveProblem Gone => new(L.T("La carpeta ya no existe o la unidad está desconectada"), L.T("Vuelva a conectarla e inténtelo de nuevo, o guarde en otro lugar."), CanRetry: true);
    private static SaveProblem Forbidden => new(L.T("Windows no permite escribir ahí"),
        L.T("El archivo es de solo lectura, está en uso o no tiene permiso en esa carpeta."), CanRetry: true);

    /// <summary>Se redondea para no quedar corto: lo disponible hacia abajo y lo necesario hacia arriba. Así las tres cifras cuadran.</summary>
    internal static string Space(long needed, long available)
    {
        const double Tenth = 1024 * 1024 / 10.0;
        double free = Math.Floor(available / Tenth) / 10, total = Math.Ceiling(needed / Tenth) / 10;
        return L.F($"Disponible: {free:N1} MB  ·  Necesario: {total:N1} MB  ·  Falta liberar: {total - free:N1} MB");
    }

    /// <summary>El motivo del motor, sin la introducción que ya dice el título.</summary>
    private static string Reason(string message)
    {
        string reason = message[(message.IndexOf(": ", StringComparison.Ordinal) is var at and >= 0 ? at + 2 : 0)..];
        return reason.Length == 0 ? reason : char.ToUpper(reason[0], System.Globalization.CultureInfo.CurrentCulture) + reason[1..];
    }

    private static int Code(Exception ex) => (ex.HResult & unchecked((int)0xFFFF0000)) == unchecked((int)0x80070000) ? ex.HResult & 0xFFFF : 0;

    /// <summary>Otro programa lo está usando en este momento.</summary>
    public static bool IsLocked(Exception ex) => Code(ex) is 5 or 32 or 33;

    /// <summary>No cabe: el disco está lleno o se acabó lo asignado al usuario.</summary>
    public static bool IsDiskFull(Exception ex) => Code(ex) is 39 or 112 or 1295;

    /// <summary>El error de Windows en lenguaje común, o null si no es uno de los que se esperan al escribir.</summary>
    public static string? Describe(Exception ex) => ex switch
    {
        ChangedOutsideException or OriginalMissingException or OriginalMovedException => ex.Message,
        IOException or UnauthorizedAccessException => From(ex)?.Text,
        _ => null,
    };
}
