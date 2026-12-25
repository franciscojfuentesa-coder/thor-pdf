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
        ResetEditJournal(); // el OCR escribe en la página por otro camino: el historial de Editar ya no correspondería

        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        try
        {
            var state = CheckOcr(page, request.PageIndex);
            if (state.Need == OcrNeed.Nothing) return new OcrPageResult(0, OcrOutcome.Nothing);
            if (request.SkipIfText && state.Need == OcrNeed.HasText) return new OcrPageResult(0, OcrOutcome.HasText);
            if (request.SkipIfText && state.Need == OcrNeed.AlreadyRead) return new OcrPageResult(0, OcrOutcome.AlreadyRead);
            if (state.Layer is null) return new OcrPageResult(0, OcrOutcome.AlreadyRead); // otra capa encima lo dejaría dos veces
            if (!state.HasPictures && !state.Garbled) return new OcrPageResult(0, OcrOutcome.HasText); // todo es texto digital
            EnsureTesseract(request.Languages);

            // Igual que en la redacción: se dibuja sin el giro propio de la página para trabajar en sus coordenadas.
            int pageRotation = ((FPDFPage_GetRotation(page) % 4) + 4) % 4;
            int rot = (4 - pageRotation) % 4;
            if (FPDF_GetPageBoundingBox(page, out var box) == 0) return new OcrPageResult(0, OcrOutcome.Read);
            float bw = box.Right - box.Left, bh = box.Top - box.Bottom;
            double scale = OcrDpi / 72.0;
            if (bw * scale * bh * scale > 60_000_000) scale = Math.Sqrt(60_000_000 / (double)(bw * bh));
            int pw = Math.Max(1, (int)Math.Ceiling(bw * scale)), ph = Math.Max(1, (int)Math.Ceiling(bh * scale));
            byte[] gray = DrawForOcr(request.PageIndex, pw, ph, rot, withText: state.Garbled);
            TesseractNative.TessBaseAPISetImage(_tess, gray, pw, ph, 1, pw);
            TesseractNative.TessBaseAPISetSourceResolution(_tess, (int)Math.Round(scale * 72));
            if (TesseractNative.TessBaseAPIRecognize(_tess, IntPtr.Zero) != 0)
            {
                throw new EngineException(WorkerErrorCode.PageError, $"El OCR falló en la página {request.PageIndex + 1}.");
            }
            var (words, confidence) = AddInvisibleWords(page, pw, ph, rot);
            TesseractNative.TessBaseAPIClear(_tess);
            if (words == 0) return new OcrPageResult(0, OcrOutcome.Read);
            foreach (IntPtr old in state.Layer) // el de un OCR anterior, solo cuando ya hay con qué reemplazarlo
            {
                if (FPDFPage_RemoveObject(page, old) != 0) FPDFPageObj_Destroy(old);
            }
            if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo escribir el texto en la página {request.PageIndex + 1}.");
            _changedPages.Add(request.PageIndex);
            _annotUndo.Clear(); // el historial de comentarios ya no corresponde
            return new OcrPageResult(words, OcrOutcome.Read, confidence);
        }
        finally
        {
            FPDF_ClosePage(page);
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
    private (int Words, byte Confidence) AddInvisibleWords(IntPtr page, int pw, int ph, int rot)
    {
        IntPtr iterator = TesseractNative.TessBaseAPIGetIterator(_tess);
        if (iterator == IntPtr.Zero) return (0, 0);
        IntPtr font = FPDFText_LoadStandardFont(_document, "Helvetica");
        if (font == IntPtr.Zero)
        {
            TesseractNative.TessResultIteratorDelete(iterator);
            throw new EngineException(WorkerErrorCode.PageError, "No se pudo cargar la fuente para el texto reconocido.");
        }
        int words = 0;
        double sure = 0;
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
                float confidence = TesseractNative.TessResultIteratorConfidence(iterator, TesseractNative.RIL_WORD);
                if (confidence < 20) continue; // ruido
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
                sure += confidence;
            }
            while (TesseractNative.TessResultIteratorNext(iterator, TesseractNative.RIL_WORD) != 0);
        }
        finally
        {
            FPDFFont_Close(font);
            TesseractNative.TessResultIteratorDelete(iterator);
        }
        return (words, words == 0 ? (byte)0 : (byte)Math.Clamp(sure / words, 0, 100));
    }

    private static (double X, double Y) DeviceToPage(IntPtr page, int pw, int ph, int rot, int x, int y)
    {
        FPDF_DeviceToPage(page, 0, 0, pw, ph, rot, x, y, out double px, out double py);
        return (px, py);
    }
}
