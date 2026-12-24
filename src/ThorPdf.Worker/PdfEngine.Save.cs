using System.Runtime.InteropServices;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Guardar el documento con sus cambios. Lo normal es agregarlos al final (los bytes originales quedan intactos y una firma
/// digital sigue siendo comprobable); reescribirlo entero es la alternativa, y con firma solo si el usuario lo aceptó.
/// </summary>
internal sealed partial class PdfEngine
{
    /// <summary>Hay al menos una firma digital puesta. Un campo de firma todavía vacío no cuenta.</summary>
    private bool HasSignature() => HasSignature(_document);

    private static unsafe bool HasSignature(IntPtr document)
    {
        int count = Math.Min(FPDF_GetSignatureCount(document), 1_000);
        for (int i = 0; i < count; i++)
        {
            if (FPDFSignatureObj_GetByteRange(FPDF_GetSignatureObject(document, i), null, 0) > 0) return true;
        }
        return false;
    }

    /// <summary>El documento está certificado y su autor no permite los cambios hechos.</summary>
    private bool CertificationForbidsChanges()
    {
        int count = Math.Min(FPDF_GetSignatureCount(_document), 1_000);
        for (int i = 0; i < count; i++)
        {
            uint allowed = FPDFSignatureObj_GetDocMDPPermission(FPDF_GetSignatureObject(_document, i));
            if (allowed == 1 || (allowed == 2 && _commented)) return true;
        }
        return false;
    }

    public byte[] SaveWithChanges(SaveDocumentRequest? request = null)
    {
        using var saved = SaveNativeWithChanges(request);
        return saved.Memory.ToArray();
    }

    /// <summary>
    /// El documento con sus cambios, en memoria nativa para enviarlo a la ventana sin pasar por el montón administrado (con PDF
    /// de cientos de MB, una copia más superaba la memoria del motor).
    /// </summary>
    public NativeBuffer SaveNativeWithChanges(SaveDocumentRequest? request = null)
    {
        RequireDocument();
        request ??= new SaveDocumentRequest();
        bool signed = HasSignature();
        if (request.QuarterTurns != 0) RequireAssemblyAllowed(_document);
        if (signed && !request.AllowSignatureLoss && CertificationForbidsChanges())
        {
            throw new EngineException(WorkerErrorCode.SignatureAtRisk,
                "El autor certificó este documento y no permite cambiarlo así: si se guarda, los lectores mostrarán la firma como no válida.");
        }
        PurgeAnnotations();
        OwnObjects();
        if (request.QuarterTurns == 0) return SaveCurrent(signed, request.AllowSignatureLoss);

        int turned = 0;
        try
        {
            for (; turned < _pageCount; turned++) TurnPage(turned, request.QuarterTurns);
            return SaveCurrent(signed, request.AllowSignatureLoss);
        }
        finally
        {
            // El giro es solo de la copia: el documento abierto vuelve a quedar como estaba.
            for (int i = 0; i < turned; i++) TurnPage(i, 4 - request.QuarterTurns);
        }
    }

    private void TurnPage(int index, int quarterTurns)
    {
        IntPtr page = FPDF_LoadPage(_document, index);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo girar la página {index + 1}.");
        FPDFPage_SetRotation(page, (((FPDFPage_GetRotation(page) % 4) + 4) % 4 + quarterTurns) % 4);
        FPDF_ClosePage(page);
    }

    private bool _savedIncrementally;

    private NativeBuffer SaveCurrent(bool signed, bool allowSignatureLoss)
    {
        _savedIncrementally = false;
        var saved = WriteCurrent(signed, allowSignatureLoss);
        try
        {
            ExpectCurrent(_savedIncrementally); // ahora: después el documento abierto puede seguir cambiando
            return saved;
        }
        catch
        {
            ((IDisposable)saved).Dispose();
            throw;
        }
    }

    private unsafe NativeBuffer WriteCurrent(bool signed, bool allowSignatureLoss)
    {
        long hint = (long)_bufferLength + Math.Max(8L * 1024 * 1024, (long)_bufferLength / 10);
        // Agrandar el búfer exige tener el viejo y el nuevo a la vez, y aquí es frecuente llegar al límite: con uno de 300 MB eran 370 MB
        // más. Salvo con firma o contraseña, donde el límite es el general, se pide entero desde el principio.
        long limit = IncrementalLimit(signed);
        try
        {
            var (buffer, length) = SaveNative(_document, FPDF_INCREMENTAL, signed || IsEncrypted ? hint : limit, limit);
            // Defecto de PDFium con catálogos de generación ≠ 0: el resultado no se abriría bien.
            if (PdfAppendix.RootLooksValid(new ReadOnlySpan<byte>((void*)buffer, checked((int)length))))
            {
                WriteXrefProperly(ref buffer, ref length);
                // Un archivo guardado con una versión anterior de THOR puede traer esa tabla mal escrita: se reescribe entero y queda
                // sano. Con firma no: lo firmado no se toca.
                if (signed || XrefStreams.ChainLooksValid(new ReadOnlySpan<byte>((void*)buffer, checked((int)length))))
                {
                    _savedIncrementally = true;
                    // Lo que PDFium volvió a escribir sin que cambiara, fuera. Con contraseña no: cada vez cifra distinto y no se puede comparar.
                    if (!IsEncrypted) length = (nuint)IncrementalTrim.Trim(new Span<byte>((void*)buffer, checked((int)length)), (long)_bufferLength);
                    return new NativeBuffer(buffer, length);
                }
            }
            Marshal.FreeHGlobal(buffer);
        }
        catch (EngineException ex) when (ex.Code != WorkerErrorCode.PageError)
        {
            // No se pudo, o crecía demasiado.
        }
        if (signed && !allowSignatureLoss)
        {
            throw new EngineException(WorkerErrorCode.SignatureAtRisk,
                "No se pudieron agregar los cambios sin tocar lo firmado. Se puede guardar reescribiendo el documento, pero la firma digital dejará de ser válida.");
        }
        var (whole, size) = SaveNative(_document, FPDF_NO_INCREMENTAL, hint);
        if (IsEncrypted && new ReadOnlySpan<byte>((void*)whole, checked((int)size)).LastIndexOf("/Encrypt"u8) < 0)
        {
            Marshal.FreeHGlobal(whole);
            throw new EngineException(WorkerErrorCode.UnsupportedSecurity, "No se guardó: el resultado habría perdido la contraseña o los permisos del original.");
        }
        return new NativeBuffer(whole, size);
    }

    /// <summary>Corrige la tabla de referencias que agregó PDFium, sin copiar el documento (ver <see cref="XrefStreams"/>).</summary>
    private static unsafe void WriteXrefProperly(ref IntPtr buffer, ref nuint length)
    {
        if (XrefStreams.RepairedTail(new ReadOnlySpan<byte>((void*)buffer, checked((int)length)), out int start) is not { } tail) return;
        nuint total = (nuint)(start + tail.Length);
        if (total > length) buffer = Marshal.ReAllocHGlobal(buffer, (nint)total);
        Marshal.Copy(tail, 0, (IntPtr)((byte*)buffer + start), tail.Length);
        length = total;
    }

    /// <summary>
    /// Cuánto puede crecer un guardado incremental. Al escribir en una página, PDFium carga todos los objetos del documento y
    /// después los agrega todos otra vez: un PDF de 90 MB quedaba en 180. Pasado este tamaño se corta y se guarda completo, que
    /// los escribe una sola vez. Con firma digital no se corta, porque el completo la rompería; tampoco con contraseña.
    /// </summary>
    private long IncrementalLimit(bool signed) => signed || IsEncrypted
        ? Limits.MaxDocumentBytes
        : Math.Min(Limits.MaxDocumentBytes, (long)_bufferLength + Math.Max(4L * 1024 * 1024, (long)_bufferLength / 4));
}
