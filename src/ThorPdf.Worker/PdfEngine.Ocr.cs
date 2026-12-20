using System.Runtime.InteropServices;
using System.Text;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Reconocimiento de texto (OCR) con Tesseract, página a página. La página se dibuja a 300 ppp y Tesseract devuelve
/// palabras con su recuadro; cada palabra se agrega a la página como texto invisible en su lugar exacto, de modo que
/// el aspecto no cambia pero el texto se puede buscar, seleccionar y copiar. Todo dentro del motor aislado.
/// </summary>
internal sealed partial class PdfEngine
{
    private const int OcrDpi = 300;
    private IntPtr _tess;
    private string? _tessLanguages;

    public OcrPageResult OcrPage(OcrPageRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        if (!TesseractNative.IsAvailable) throw new EngineException(WorkerErrorCode.Unknown, "No se encontró el motor de OCR (carpeta «ocr») junto al programa.");
        EnsureTesseract(request.Languages);
        ResetEditJournal(); // el OCR escribe en la página por otro camino: el historial de Editar ya no correspondería

        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        try
        {
            if (request.SkipIfText && PageHasText(page)) return new OcrPageResult(0, Skipped: true);

            // Igual que en la redacción: se dibuja sin el giro propio de la página para trabajar en sus coordenadas.
            int pageRotation = ((FPDFPage_GetRotation(page) % 4) + 4) % 4;
            int rot = (4 - pageRotation) % 4;
            if (FPDF_GetPageBoundingBox(page, out var box) == 0) return new OcrPageResult(0, false);
            float bw = box.Right - box.Left, bh = box.Top - box.Bottom;
            double scale = OcrDpi / 72.0;
            if (bw * scale * bh * scale > 60_000_000) scale = Math.Sqrt(60_000_000 / (double)(bw * bh));
            int pw = Math.Max(1, (int)Math.Ceiling(bw * scale)), ph = Math.Max(1, (int)Math.Ceiling(bh * scale));
            bool odd = rot % 2 == 1;
            byte[] render = Render(_document, new RenderPageRequest(request.PageIndex, odd ? ph : pw, odd ? pw : ph, rot), _form);

            var gray = new byte[pw * ph];
            for (int i = 0, s = MessageCodec.PageBitmapHeaderSize; i < gray.Length; i++, s += 4)
            {
                gray[i] = (byte)((render[s] * 29 + render[s + 1] * 150 + render[s + 2] * 77) >> 8);
            }
            TesseractNative.TessBaseAPISetImage(_tess, gray, pw, ph, 1, pw);
            TesseractNative.TessBaseAPISetSourceResolution(_tess, (int)Math.Round(scale * 72));
            if (TesseractNative.TessBaseAPIRecognize(_tess, IntPtr.Zero) != 0)
            {
                throw new EngineException(WorkerErrorCode.PageError, $"El OCR falló en la página {request.PageIndex + 1}.");
            }
            int words = AddInvisibleWords(page, pw, ph, rot);
            TesseractNative.TessBaseAPIClear(_tess);
            if (words > 0 && FPDFPage_GenerateContent(page) == 0)
            {
                throw new EngineException(WorkerErrorCode.PageError, $"No se pudo escribir el texto en la página {request.PageIndex + 1}.");
            }
            if (words > 0) _annotUndo.Clear(); // el historial de comentarios ya no corresponde
            return new OcrPageResult(words, false);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    private static bool PageHasText(IntPtr page)
    {
        IntPtr text = FPDFText_LoadPage(page);
        if (text == IntPtr.Zero) return false;
        try
        {
            return FPDFText_CountChars(text) > 20;
        }
        finally
        {
            FPDFText_ClosePage(text);
        }
    }

    private void EnsureTesseract(string languages)
    {
        if (_tess != IntPtr.Zero && _tessLanguages == languages) return;
        CloseTesseract();
        _tess = TesseractNative.TessBaseAPICreate();
        if (_tess == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "No se pudo iniciar el OCR.");
        byte[] dataPath = [.. Encoding.UTF8.GetBytes(TesseractNative.DataFolder), 0];
        byte[] lang = [.. Encoding.ASCII.GetBytes(languages), 0];
        if (TesseractNative.TessBaseAPIInit3(_tess, dataPath, lang) != 0)
        {
            CloseTesseract();
            throw new EngineException(WorkerErrorCode.Unknown, $"No se pudieron cargar los idiomas del OCR ({languages}).");
        }
        TesseractNative.TessBaseAPISetPageSegMode(_tess, TesseractNative.PSM_AUTO);
        _tessLanguages = languages;
    }

    private void CloseTesseract()
    {
        if (_tess == IntPtr.Zero) return;
        TesseractNative.TessBaseAPIEnd(_tess);
        TesseractNative.TessBaseAPIDelete(_tess);
        _tess = IntPtr.Zero;
        _tessLanguages = null;
    }

    /// <summary>Agrega cada palabra reconocida como texto invisible (modo de dibujo 3) sobre su recuadro.</summary>
    private int AddInvisibleWords(IntPtr page, int pw, int ph, int rot)
    {
        IntPtr iterator = TesseractNative.TessBaseAPIGetIterator(_tess);
        if (iterator == IntPtr.Zero) return 0;
        IntPtr font = FPDFText_LoadStandardFont(_document, "Helvetica");
        if (font == IntPtr.Zero)
        {
            TesseractNative.TessResultIteratorDelete(iterator);
            throw new EngineException(WorkerErrorCode.PageError, "No se pudo cargar la fuente para el texto reconocido.");
        }
        int words = 0;
        try
        {
            IntPtr pageIterator = TesseractNative.TessResultIteratorGetPageIterator(iterator);
            do
            {
                IntPtr raw = TesseractNative.TessResultIteratorGetUTF8Text(iterator, TesseractNative.RIL_WORD);
                if (raw == IntPtr.Zero) continue;
                string word;
                try
                {
                    word = (Marshal.PtrToStringUTF8(raw) ?? "").Trim();
                }
                finally
                {
                    TesseractNative.TessDeleteText(raw);
                }
                if (word.Length == 0 || word.Length > 200) continue;
                if (TesseractNative.TessResultIteratorConfidence(iterator, TesseractNative.RIL_WORD) < 20) continue; // ruido
                if (TesseractNative.TessPageIteratorBoundingBox(pageIterator, TesseractNative.RIL_WORD, out int l, out int t, out int r, out int b) == 0) continue;
                if (r <= l || b <= t) continue;

                // Esquinas del recuadro (píxeles de la imagen sin girar) en coordenadas de la página.
                var bl = DeviceToPage(page, pw, ph, rot, l, b);
                var br = DeviceToPage(page, pw, ph, rot, r, b);
                var tl = DeviceToPage(page, pw, ph, rot, l, t);

                IntPtr obj = FPDFPageObj_CreateTextObj(_document, font, 1);
                if (obj == IntPtr.Zero) continue;
                if (FPDFText_SetText(obj, word) == 0 || FPDFPageObj_GetBounds(obj, out float ol, out _, out float or, out _) == 0 || or - ol <= 0.001f)
                {
                    FPDFPageObj_Destroy(obj);
                    continue;
                }
                _ = FPDFTextObj_SetTextRenderMode(obj, FPDF_TEXTRENDERMODE_INVISIBLE);
                // Texto de tamaño 1 → ancho del recuadro (eje x) y alto del recuadro (eje y); base a un 20 % del alto.
                double ux = (br.X - bl.X) / (or - ol), uy = (br.Y - bl.Y) / (or - ol);
                double vx = tl.X - bl.X, vy = tl.Y - bl.Y;
                double ox = bl.X + 0.2 * vx - ux * ol, oy = bl.Y + 0.2 * vy - uy * ol;
                FPDFPageObj_Transform(obj, ux, uy, vx, vy, ox, oy);
                FPDFPage_InsertObject(page, obj);
                words++;
            }
            while (TesseractNative.TessResultIteratorNext(iterator, TesseractNative.RIL_WORD) != 0);
        }
        finally
        {
            FPDFFont_Close(font);
            TesseractNative.TessResultIteratorDelete(iterator);
        }
        return words;
    }

    private static (double X, double Y) DeviceToPage(IntPtr page, int pw, int ph, int rot, int x, int y)
    {
        FPDF_DeviceToPage(page, 0, 0, pw, ph, rot, x, y, out double px, out double py);
        return (px, py);
    }
}
