using System.Text;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Comprobar el archivo que se acaba de escribir, antes de que reemplace al original. Se lee del disco por partes, con otro
/// identificador de solo lectura: el documento abierto no se toca y no hay otra copia en memoria. Lo que se espera se anota en el
/// momento de generar el archivo, porque después el documento abierto puede seguir cambiando.
/// </summary>
internal sealed partial class PdfEngine
{
    /// <summary>Páginas cambiadas que se comparan una por una. Con más, las primeras; las demás solo por tamaño y número.</summary>
    private const int MaxComparedPages = 200;

    /// <summary>Páginas modificadas desde que se abrió el documento (comentarios, texto, imágenes, formulario).</summary>
    private readonly SortedSet<int> _changedPages = [];

    private Expectation? _expected;

    /// <param name="Sizes">Tamaño de cada página, o null si solo importa cuántas son.</param>
    /// <param name="OriginalFirst">El resultado empieza con el documento abierto, byte por byte (guardado incremental).</param>
    private sealed record Expectation(int Pages, bool Encrypted, bool NeedsPassword, PageSize[]? Sizes = null, uint Permissions = 0, int Form = 0,
        int Signatures = 0, int Attachments = 0, bool Outline = false, bool OriginalFirst = false, PageDigest[]? Changed = null);

    private sealed record PageDigest(int Page, string[] Annotations, string Text, int Images);

    /// <summary>Un documento nuevo, que no es el abierto con cambios: basta con que se abra, esté sano y tenga estas páginas.</summary>
    public void ExpectCopy(int pages, bool encrypted = false, bool needsPassword = false) => _expected = new Expectation(pages, encrypted, needsPassword);

    /// <summary>Un documento nuevo con todas las páginas del abierto.</summary>
    public void ExpectCopy(bool encrypted = false, bool needsPassword = false) => ExpectCopy(_pageCount, encrypted, needsPassword);

    /// <summary>El documento abierto, tal como está en este momento.</summary>
    private void ExpectCurrent(bool incremental)
    {
        _expected = Describe(_document, _pageCount) with
        {
            NeedsPassword = _openedWithPassword,
            OriginalFirst = incremental,
            Changed = [.. _changedPages.Where(p => p < _pageCount).Take(MaxComparedPages).Select(p =>
            {
                var (page, owned) = ReadPage(p);
                try
                {
                    return Digest(page, p);
                }
                finally
                {
                    if (owned) FPDF_ClosePage(page);
                }
            })],
        };
    }

    private static Expectation Describe(IntPtr document, int pages) => new(pages, FPDF_GetSecurityHandlerRevision(document) != -1, false,
        PageSizes(document, pages), FPDF_GetDocPermissions(document), FPDF_GetFormType(document), FPDF_GetSignatureCount(document),
        FPDFDoc_GetAttachmentCount(document), FPDFBookmark_GetFirstChild(document, IntPtr.Zero) != IntPtr.Zero);

    /// <summary>
    /// Lo que se puede comparar de una página sin dibujarla: sus anotaciones (tipo, texto, valor y estado del campo), su texto y
    /// cuántas imágenes tiene. Nada de esto sale del motor.
    /// </summary>
    private static PageDigest Digest(IntPtr page, int index)
    {
        var annotations = new List<string>();
        for (int i = 0, n = Math.Min(FPDFPage_GetAnnotCount(page), Limits.MaxListedAnnotations); i < n; i++)
        {
            IntPtr annot = FPDFPage_GetAnnot(page, i);
            if (annot == IntPtr.Zero) continue;
            annotations.Add(string.Join('\u0001', FPDFAnnot_GetSubtype(annot),
                ReadText(annot, "Contents", Limits.MaxNoteChars, out _), ReadText(annot, "V", Limits.MaxFieldValueChars, out _), ReadText(annot, "AS", 256, out _)));
            FPDFPage_CloseAnnot(annot);
        }
        int images = 0;
        for (int i = 0, n = FPDFPage_CountObjects(page); i < n; i++)
        {
            if (FPDFPageObj_GetType(FPDFPage_GetObject(page, i)) == FPDF_PAGEOBJ_IMAGE) images++;
        }
        return new PageDigest(index, [.. annotations], Letters(page), images);
    }

    /// <summary>
    /// Letras y números de la página, ordenados: al volver a escribir el contenido pueden cambiar los espacios y el orden en que
    /// PDFium los entrega, pero no cuáles son.
    /// </summary>
    private static unsafe string Letters(IntPtr page)
    {
        IntPtr text = FPDFText_LoadPage(page);
        if (text == IntPtr.Zero) return "";
        try
        {
            int count = Math.Min(FPDFText_CountChars(text), Limits.MaxPageTextChars);
            if (count <= 0) return "";
            var buffer = new char[count + 1];
            int written;
            fixed (char* p = buffer) written = FPDFText_GetText(text, 0, count, p);
            char[] letters = [.. buffer.AsSpan(0, Math.Clamp(written - 1, 0, count)).ToArray().Where(char.IsLetterOrDigit)];
            Array.Sort(letters);
            return new string(letters);
        }
        finally
        {
            FPDFText_ClosePage(text);
        }
    }

    /// <summary>
    /// Comprueba el archivo recién escrito contra lo último que generó este motor. Lanza <see cref="WorkerErrorCode.VerificationFailed"/>
    /// con el motivo si no es lo que se esperaba.
    /// </summary>
    public unsafe void VerifyFile(OpenFileHandleRequest request)
    {
        using var file = new Microsoft.Win32.SafeHandles.SafeFileHandle((IntPtr)request.Handle, ownsHandle: true);
        RequireDocument();
        if (_expected is not { } expected) throw new EngineException(WorkerErrorCode.InvalidRequest, "No hay ningún archivo que comprobar.");
        if (file.IsInvalid) throw new EngineException(WorkerErrorCode.InvalidRequest, "Identificador de archivo inválido.");
        if (RandomAccess.GetLength(file) != request.Length) throw Failed("el archivo escrito no tiene el tamaño esperado.");
        if (expected.OriginalFirst && !StartsWithOriginal(file)) throw Failed("el contenido original no quedó intacto.");

        s_written = file;
        var access = new FPDF_FILEACCESS { FileLength = checked((uint)request.Length), GetBlock = &ReadWrittenBlock, Param = null };
        IntPtr document = FPDF_LoadCustomDocument(&access, null);
        try
        {
            if (document == IntPtr.Zero)
            {
                // La contraseña para abrir no se conserva: que la pida ya indica que la estructura y el cifrado se leen bien.
                if (expected.NeedsPassword && FPDF_GetLastError() == FPDF_ERR_PASSWORD) return;
                throw Failed("el archivo escrito no se puede abrir.");
            }
            if (expected.NeedsPassword) throw Failed("el archivo escrito se abre sin contraseña.");
            Compare(expected, document);
        }
        finally
        {
            if (document != IntPtr.Zero) FPDF_CloseDocument(document);
            s_written = null;
        }
    }

    private void Compare(Expectation expected, IntPtr document)
    {
        // PDFium reconstruye en silencio una tabla de referencias dañada, y otros lectores no. Si el original ya venía así, no es
        // algo que haya hecho THOR.
        if (FPDF_DocumentHasValidCrossReferenceTable(document) == 0 && (!expected.OriginalFirst || FPDF_DocumentHasValidCrossReferenceTable(_document) != 0))
        {
            throw Failed("la estructura del archivo escrito está dañada.");
        }
        int pages = FPDF_GetPageCount(document);
        if (pages != expected.Pages) throw Failed("no tiene todas las páginas.");
        if (expected.Encrypted != (FPDF_GetSecurityHandlerRevision(document) != -1)) throw Failed("no conserva la protección esperada.");
        if (expected.Sizes is not { } sizes) return;

        var written = Describe(document, pages);
        if (!sizes.AsSpan().SequenceEqual(written.Sizes)) throw Failed("alguna página cambió de tamaño.");
        if (written.Permissions != expected.Permissions) throw Failed("no conserva la protección esperada.");
        if (written.Form != expected.Form) throw Failed("no conserva el formulario.");
        if (written.Signatures != expected.Signatures) throw Failed("no conserva las firmas.");
        if (written.Attachments != expected.Attachments) throw Failed("no conserva los archivos adjuntos.");
        if (written.Outline != expected.Outline) throw Failed("no conserva el índice.");
        foreach (var before in expected.Changed ?? [])
        {
            IntPtr page = FPDF_LoadPage(document, before.Page);
            if (page == IntPtr.Zero) throw Failed("una página modificada no se puede leer.");
            try
            {
                var after = Digest(page, before.Page);
                if (!before.Annotations.AsSpan().SequenceEqual(after.Annotations)) throw Failed("faltan comentarios o datos del formulario.");
                if (before.Text != after.Text) throw Failed("el texto de una página modificada no quedó igual.");
                if (before.Images != after.Images) throw Failed("las imágenes de una página modificada no quedaron igual.");
            }
            finally
            {
                FPDF_ClosePage(page);
            }
        }
    }

    private static EngineException Failed(string reason) => new(WorkerErrorCode.VerificationFailed, "La comprobación del archivo guardado falló: " + reason);

    private unsafe bool StartsWithOriginal(Microsoft.Win32.SafeHandles.SafeFileHandle file)
    {
        long length = (long)_bufferLength;
        if (RandomAccess.GetLength(file) < length) return false;
        const int Block = 1 << 20;
        byte[] written = new byte[Block], original = _buffer == IntPtr.Zero ? new byte[Block] : [];
        for (long at = 0; at < length; at += Block)
        {
            var now = written.AsSpan(0, (int)Math.Min(Block, length - at));
            if (!ReadAt(file, now, at)) return false;
            if (_buffer != IntPtr.Zero)
            {
                if (!now.SequenceEqual(new ReadOnlySpan<byte>((byte*)_buffer + at, now.Length))) return false;
            }
            else if (s_file is not { IsClosed: false } source || !ReadAt(source, original.AsSpan(0, now.Length), at) || !now.SequenceEqual(original.AsSpan(0, now.Length)))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>El archivo que se está comprobando.</summary>
    private static Microsoft.Win32.SafeHandles.SafeFileHandle? s_written;

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    private static unsafe int ReadWrittenBlock(void* param, uint position, byte* buffer, uint size) => ReadBlock(s_written, position, buffer, size);
}
