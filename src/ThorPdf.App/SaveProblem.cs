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
}

/// <summary>Por qué no se pudo guardar, dicho de forma que se sepa qué hacer.</summary>
/// <param name="CanRetry">Puede arreglarse sin cambiar de archivo: hacer espacio, cerrar otro programa, volver a conectar la unidad.</param>
/// <param name="Unverified">El resultado no pasó la comprobación: solo se puede guardar aparte, sin reemplazar nada.</param>
internal sealed record SaveProblem(string Text, bool CanRetry, bool Unverified = false)
{
    /// <summary>Null si no es un problema conocido: entonces se muestra el detalle técnico.</summary>
    public static SaveProblem? From(Exception ex) => ex switch
    {
        ChangedOutsideException => new(ex.Message, CanRetry: false),
        OriginalMovedException => null,
        EngineErrorException { Code: WorkerErrorCode.VerificationFailed } => new(ex.Message, CanRetry: false, Unverified: true),
        IOException or UnauthorizedAccessException when Describe(ex) is { } text => new(text, CanRetry: true),
        _ => null,
    };

    private static int Code(Exception ex) => (ex.HResult & unchecked((int)0xFFFF0000)) == unchecked((int)0x80070000) ? ex.HResult & 0xFFFF : 0;

    /// <summary>Otro programa lo está usando en este momento.</summary>
    public static bool IsLocked(Exception ex) => Code(ex) is 5 or 32 or 33;

    /// <summary>El error de Windows en lenguaje común, o null si no es uno de los que se esperan al escribir.</summary>
    public static string? Describe(Exception ex) => ex switch
    {
        ChangedOutsideException or OriginalMovedException => ex.Message,
        PathTooLongException => L.T("El nombre o la carpeta son demasiado largos."),
        DirectoryNotFoundException => L.T("La carpeta ya no existe o la unidad está desconectada."),
        UnauthorizedAccessException => L.T("Windows no permite escribir ahí: el archivo es de solo lectura, está en uso o no tiene permiso en esa carpeta."),
        _ => Code(ex) switch
        {
            39 or 112 => L.T("No hay espacio suficiente en el disco."),
            1295 => L.T("Se alcanzó el límite de espacio asignado a su usuario en esa unidad."),
            32 or 33 => L.T("Otro programa tiene abierto ese archivo. Ciérrelo e inténtelo de nuevo."),
            5 or 19 => L.T("Windows no permite escribir ahí: el archivo es de solo lectura, está en uso o no tiene permiso en esa carpeta."),
            2 or 3 or 15 or 21 or 53 or 55 or 59 or 64 or 67 or 121 or 433 or 483 or 1006 or 1112 or 1167 or 1231 =>
                L.T("La carpeta ya no existe o la unidad está desconectada."),
            23 or 29 or 31 or 1117 or 1392 or 1393 => L.T("La unidad informó un error al escribir. Puede estar dañada: guarde en otra."),
            206 => L.T("El nombre o la carpeta son demasiado largos."),
            223 => L.T("El archivo es demasiado grande para el formato de esa unidad."),
            _ => null,
        },
    };
}
