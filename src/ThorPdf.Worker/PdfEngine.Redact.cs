using System.Runtime.InteropServices;
using System.Security.Cryptography;
using ThorPdf.Core;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Ocultación permanente (redacción). Cada página con zonas marcadas se convierte en una imagen con las zonas en
/// negro y se le quita todo lo demás (texto, imágenes, dibujos, comentarios y campos). Así no queda nada debajo
/// del recuadro que se pueda copiar, buscar o recuperar. Después qpdf reescribe el archivo y descarta todo objeto
/// que ya no se use, porque un guardado normal conservaría el contenido viejo dentro del archivo.
/// </summary>
internal sealed partial class PdfEngine
{
    /// <summary>Resolución de las páginas ocultadas: suficiente para leer e imprimir con nitidez.</summary>
    private const double RedactDpi = 200;
    private const long MaxRedactPixels = 40L * 1000 * 1000;

    public unsafe byte[] Redact(RedactRequest request)
    {
        RequireDocument();
        RequireFullPermissions();
        if (!QpdfNative.IsAvailable) throw new EngineException(WorkerErrorCode.Unknown, "No se encontró qpdf junto al motor.");
        foreach (var a in request.Areas) RequirePage(a.PageIndex);

        byte[] plain = SaveDecrypted();
        IntPtr buffer = Marshal.AllocHGlobal(plain.Length);
        IntPtr temp = IntPtr.Zero;
        try
        {
            Marshal.Copy(plain, 0, buffer, plain.Length);
            temp = FPDF_LoadMemDocument64(buffer, (nuint)plain.Length, (byte[]?)null);
            if (temp == IntPtr.Zero) throw new EngineException(WorkerErrorCode.FileCorrupt, "No se pudo preparar la copia para ocultar.");

            var pages = request.Areas.GroupBy(a => a.PageIndex).ToDictionary(g => g.Key, g => g.ToList());
            bool hadFields = false;
            foreach (var (index, areas) in pages)
            {
                hadFields |= RasterizePage(temp, index, areas);
            }

            // Los campos de las páginas ocultadas siguen enlazados desde el formulario del documento (con sus valores).
            // Se quita el formulario completo y, para no perder lo que ya se ve, los demás campos se fijan en la página.
            int count = FPDF_GetPageCount(temp);
            if (hadFields)
            {
                for (int i = 0; i < count; i++)
                {
                    if (pages.ContainsKey(i)) continue;
                    IntPtr page = FPDF_LoadPage(temp, i);
                    if (page == IntPtr.Zero) continue;
                    try
                    {
                        _ = FPDFPage_Flatten(page, FLAT_NORMALDISPLAY);
                    }
                    finally
                    {
                        FPDF_ClosePage(page);
                    }
                }
            }

            byte[] saved = Save(temp);
            try
            {
                return RewriteWithoutLeftovers(saved, pages.Keys, hadFields, stripStructure: true);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(saved);
            }
        }
        finally
        {
            if (temp != IntPtr.Zero) FPDF_CloseDocument(temp);
            new Span<byte>((void*)buffer, plain.Length).Clear();
            Marshal.FreeHGlobal(buffer);
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>Convierte una página en imagen con las zonas en negro. Devuelve si tenía campos de formulario.</summary>
    private unsafe bool RasterizePage(IntPtr temp, int index, List<RedactArea> areas)
    {
        IntPtr page = FPDF_LoadPage(temp, index);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {index + 1}.");
        try
        {
            if (FPDF_GetPageBoundingBox(page, out var box) == 0) throw new EngineException(WorkerErrorCode.PageError, $"Página {index + 1} sin tamaño.");
            float bw = box.Right - box.Left, bh = box.Top - box.Bottom;
            if (!(bw > 0 && bh > 0)) throw new EngineException(WorkerErrorCode.PageError, $"Página {index + 1} sin tamaño.");

            double scale = RedactDpi / 72;
            if (bw * scale * bh * scale > MaxRedactPixels) scale = Math.Sqrt(MaxRedactPixels / (double)(bw * bh));
            int pw = Math.Max(1, (int)Math.Ceiling(bw * scale)), ph = Math.Max(1, (int)Math.Ceiling(bh * scale));

            // Se dibuja la página sin su giro propio (/Rotate), para que la imagen ocupe la página tal cual está en
            // el archivo. Se usa el documento abierto, con su motor de formularios, para ver los valores actuales.
            int pageRotation = ((FPDFPage_GetRotation(page) % 4) + 4) % 4;
            int rot = (4 - pageRotation) % 4;
            bool odd = rot % 2 == 1;
            byte[] render = Render(_document, new RenderPageRequest(index, odd ? ph : pw, odd ? pw : ph, rot), _form);
            int offset = MessageCodec.PageBitmapHeaderSize;

            fixed (byte* raw = render)
            {
                uint* pixels = (uint*)(raw + offset);
                foreach (var a in areas)
                {
                    // Zona (0..1 de la página tal como se ve) → coordenadas PDF → píxeles de la imagen sin girar.
                    FPDF_DeviceToPage(page, 0, 0, NormScale, NormScale, 0, (int)Math.Round(a.X1 * NormScale), (int)Math.Round(a.Y1 * NormScale), out double x1, out double y1);
                    FPDF_DeviceToPage(page, 0, 0, NormScale, NormScale, 0, (int)Math.Round(a.X2 * NormScale), (int)Math.Round(a.Y2 * NormScale), out double x2, out double y2);
                    FPDF_PageToDevice(page, 0, 0, pw, ph, rot, x1, y1, out int dx1, out int dy1);
                    FPDF_PageToDevice(page, 0, 0, pw, ph, rot, x2, y2, out int dx2, out int dy2);
                    int l = Math.Clamp(Math.Min(dx1, dx2) - 1, 0, pw), r = Math.Clamp(Math.Max(dx1, dx2) + 1, 0, pw);
                    int t = Math.Clamp(Math.Min(dy1, dy2) - 1, 0, ph), b = Math.Clamp(Math.Max(dy1, dy2) + 1, 0, ph);
                    for (int y = t; y < b; y++)
                    {
                        new Span<uint>(pixels + (long)y * pw + l, r - l).Fill(0xFF000000);
                    }
                }
            }

            var rgb = new byte[pw * ph * 3];
            for (int i = 0, o = 0, s = offset; i < pw * ph; i++, s += 4)
            {
                rgb[o++] = render[s + 2];
                rgb[o++] = render[s + 1];
                rgb[o++] = render[s];
            }
            CryptographicOperations.ZeroMemory(render);
            byte[] jpeg = JpegEncoder.Encode(rgb, pw, ph, 3, 90);
            CryptographicOperations.ZeroMemory(rgb);

            // Fuera todo lo que había en la página: objetos de contenido y anotaciones (también los campos).
            bool hadFields = false;
            for (int i = FPDFPage_GetAnnotCount(page) - 1; i >= 0; i--)
            {
                IntPtr annot = FPDFPage_GetAnnot(page, i);
                if (annot != IntPtr.Zero)
                {
                    hadFields |= FPDFAnnot_GetSubtype(annot) == FPDF_ANNOT_WIDGET;
                    FPDFPage_CloseAnnot(annot);
                }
                if (FPDFPage_RemoveAnnot(page, i) == 0) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo limpiar la página {index + 1}.");
            }
            for (int i = FPDFPage_CountObjects(page) - 1; i >= 0; i--)
            {
                IntPtr obj = FPDFPage_GetObject(page, i);
                if (obj == IntPtr.Zero || FPDFPage_RemoveObject(page, obj) == 0)
                {
                    throw new EngineException(WorkerErrorCode.PageError, $"No se pudo limpiar la página {index + 1}.");
                }
                FPDFPageObj_Destroy(obj);
            }

            IntPtr image = FPDFPageObj_NewImageObj(temp);
            if (image == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo crear la imagen de la página.");
            s_jpeg = jpeg;
            try
            {
                var access = new FPDF_FILEACCESS { FileLength = (uint)jpeg.Length, GetBlock = &ReadJpegBlock, Param = null };
                IntPtr p = page;
                if (FPDFImageObj_LoadJpegFileInline(&p, 1, image, &access) == 0)
                {
                    FPDFPageObj_Destroy(image);
                    throw new EngineException(WorkerErrorCode.PageError, $"No se pudo poner la imagen en la página {index + 1}.");
                }
            }
            finally
            {
                s_jpeg = null;
            }
            _ = FPDFImageObj_SetMatrix(image, bw, 0, 0, bh, box.Left, box.Bottom);
            FPDFPage_InsertObject(page, image);
            if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo escribir la página {index + 1}.");
            return hadFields;
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    /// <summary>
    /// qpdf reescribe el documento solo con los objetos que se usan (el contenido viejo queda fuera) y quita
    /// lo que podría repetir el texto ocultado: estructura de accesibilidad, miniaturas y, si hacía falta, el formulario.
    /// </summary>
    private static byte[] RewriteWithoutLeftovers(byte[] pdf, IEnumerable<int> redactedPages, bool removeForm, bool stripStructure)
    {
        IntPtr q = QpdfNative.qpdf_init();
        try
        {
            QpdfNative.qpdf_silence_errors(q);
            Check(q, QpdfNative.qpdf_read_memory(q, Z("documento"), pdf, (ulong)pdf.Length, null), "leer el documento");
            uint root = QpdfNative.qpdf_get_root(q);
            var rootKeys = stripStructure ? new List<string> { "/StructTreeRoot", "/MarkInfo" } : new List<string>();
            if (removeForm) rootKeys.Add("/AcroForm");
            foreach (string key in rootKeys)
            {
                if (QpdfNative.qpdf_oh_has_key(q, root, Z(key)) != 0) QpdfNative.qpdf_oh_remove_key(q, root, Z(key));
            }
            int pageCount = QpdfNative.qpdf_get_num_pages(q);
            foreach (int index in redactedPages)
            {
                if (index < 0 || index >= pageCount) continue;
                uint page = QpdfNative.qpdf_get_page_n(q, (UIntPtr)index);
                foreach (string key in new[] { "/Thumb", "/PieceInfo", "/StructParents" })
                {
                    if (QpdfNative.qpdf_oh_has_key(q, page, Z(key)) != 0) QpdfNative.qpdf_oh_remove_key(q, page, Z(key));
                }
            }
            Check(q, QpdfNative.qpdf_init_write_memory(q), "preparar la escritura");
            Check(q, QpdfNative.qpdf_write(q), "escribir el documento");
            ulong length = (ulong)QpdfNative.qpdf_get_buffer_length(q);
            if (length == 0 || length > Limits.MaxDocumentBytes) throw new EngineException(WorkerErrorCode.OutOfMemory, "Resultado de tamaño inválido.");
            var result = new byte[length];
            Marshal.Copy(QpdfNative.qpdf_get_buffer(q), result, 0, (int)length);
            QpdfNative.qpdf_oh_release_all(q);
            return result;
        }
        finally
        {
            QpdfNative.qpdf_cleanup(ref q);
        }
    }
}
