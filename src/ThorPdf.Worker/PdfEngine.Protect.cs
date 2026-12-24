using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Proteger con contraseña (AES-256, revisión 6) usando qpdf dentro del motor aislado, y quitar la protección.
/// PDFium no sabe cifrar; qpdf sí, y su API en C trabaja en memoria.
/// </summary>
internal sealed partial class PdfEngine
{
    private const uint FPDF_REMOVE_SECURITY = 3;

    private bool IsEncrypted => FPDF_GetSecurityHandlerRevision(_document) != -1;

    /// <summary>El documento actual, con cambios y sin cifrado (para volver a cifrarlo o entregarlo sin protección).</summary>
    /// <summary>Reescrito completo (no incremental): qpdf necesita una estructura limpia para volver a cifrarla.</summary>
    private byte[] SaveDecrypted()
    {
        PurgeAnnotations();
        OwnObjects();
        return IsEncrypted ? Save(_document, FPDF_REMOVE_SECURITY) : Save(_document);
    }

    /// <summary>Solo quien tiene todos los permisos (sin restricciones o con la contraseña de permisos) puede cambiar la protección.</summary>
    private void RequireFullPermissions()
    {
        if (!IsEncrypted || _ownerUnlocked) return;
        if (!HasAllPermissions(_document))
        {
            throw new EngineException(WorkerErrorCode.AssemblyNotAllowed,
                "Para cambiar la protección de este PDF hay que abrirlo con su contraseña de permisos (propietario).");
        }
    }

    /// <summary>Imprimir, modificar, copiar, comentar, rellenar, accesibilidad, reorganizar e imprimir en alta calidad.</summary>
    private const uint AllPermissionBits = 0x0F3C;

    private static bool HasAllPermissions(IntPtr document) => (FPDF_GetDocPermissions(document) & AllPermissionBits) == AllPermissionBits;

    /// <summary>Verdadero si se comprobó la contraseña de permisos del documento abierto.</summary>
    private bool _ownerUnlocked;

    /// <summary>
    /// Comprueba la contraseña de permisos abriendo una segunda copia del archivo original. Si da todos los
    /// permisos, se puede cambiar o quitar la protección sin perder los cambios hechos en el documento abierto.
    /// </summary>
    public void UnlockOwner(string password)
    {
        RequireDocument();
        if (!IsEncrypted) throw new EngineException(WorkerErrorCode.InvalidRequest, "Este documento no está protegido.");
        IntPtr probe = LoadCurrentWithPassword(password);
        if (probe == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PasswordRequired, "La contraseña no es correcta.");
        try
        {
            // Con la contraseña de propietario PDFium concede todos los permisos; con la de abrir, solo los del autor.
            if (!HasAllPermissions(probe))
            {
                throw new EngineException(WorkerErrorCode.PasswordRequired,
                    "Esa es la contraseña para abrir, no la de permisos. Para cambiar la protección se necesita la contraseña de permisos.");
            }
            _ownerUnlocked = true;
        }
        finally
        {
            FPDF_CloseDocument(probe);
        }
    }

    public byte[] RemoveProtection()
    {
        RequireDocument();
        if (!IsEncrypted) throw new EngineException(WorkerErrorCode.InvalidRequest, "Este documento no está protegido.");
        RequireFullPermissions();
        PurgeAnnotations();
        OwnObjects();
        return Save(_document, FPDF_REMOVE_SECURITY);
    }

    public byte[] Protect(ProtectRequest request)
    {
        RequireDocument();
        RequireFullPermissions();
        if (!QpdfNative.IsAvailable) throw new EngineException(WorkerErrorCode.Unknown, "No se encontró qpdf junto al motor.");

        byte[] plain = SaveDecrypted();
        string owner = request.PermissionsPassword.Length > 0
            ? request.PermissionsPassword
            : Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)); // nadie la conoce: los permisos quedan fijos
        // Contraseñas en UTF-8 para qpdf: se borran al terminar (finally), igual que la copia sin cifrar.
        byte[] userBytes = Z(request.OpenPassword), ownerBytes = Z(owner);
        IntPtr q = QpdfNative.qpdf_init();
        if (q == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo iniciar qpdf.");
        try
        {
            QpdfNative.qpdf_silence_errors(q);
            Check(q, QpdfNative.qpdf_read_memory(q, Z("documento"), plain, (ulong)plain.Length, null), "leer el documento");
            Check(q, QpdfNative.qpdf_init_write_memory(q), "preparar la escritura");
            QpdfNative.qpdf_set_r6_encryption_parameters2(q, userBytes, ownerBytes,
                allowAccessibility: 1,
                allowExtract: request.AllowCopy ? 1 : 0,
                allowAssemble: request.AllowAssemble ? 1 : 0,
                allowAnnotateAndForm: request.AllowAnnotate ? 1 : 0,
                allowFormFilling: request.AllowAnnotate || request.AllowFillForms ? 1 : 0,
                allowModifyOther: request.AllowModify ? 1 : 0,
                print: request.AllowPrint ? QpdfNative.PrintFull : QpdfNative.PrintNone,
                encryptMetadata: 1);
            Check(q, QpdfNative.qpdf_write(q), "cifrar el documento");
            ulong length = (ulong)QpdfNative.qpdf_get_buffer_length(q);
            if (length == 0 || length > Limits.MaxDocumentBytes) throw new EngineException(WorkerErrorCode.OutOfMemory, "Resultado de tamaño inválido.");
            var result = new byte[length];
            Marshal.Copy(QpdfNative.qpdf_get_buffer(q), result, 0, (int)length);
            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            CryptographicOperations.ZeroMemory(userBytes);
            CryptographicOperations.ZeroMemory(ownerBytes);
            QpdfNative.qpdf_cleanup(ref q);
        }
    }

    /// <summary>Texto UTF-8 terminado en cero, como espera la API en C.</summary>
    private static byte[] Z(string text) => [.. Encoding.UTF8.GetBytes(text), 0];

    private static void Check(IntPtr q, int code, string step)
    {
        if ((code & QpdfNative.QPDF_ERRORS) == 0) return;
        string detail = "";
        IntPtr error = QpdfNative.qpdf_get_error(q);
        if (error != IntPtr.Zero) detail = Marshal.PtrToStringUTF8(QpdfNative.qpdf_get_error_full_text(q, error)) ?? "";
        if (detail.Length > 300) detail = detail[..300];
        throw new EngineException(WorkerErrorCode.Unknown, $"qpdf no pudo {step}. {detail}".Trim());
    }
}
