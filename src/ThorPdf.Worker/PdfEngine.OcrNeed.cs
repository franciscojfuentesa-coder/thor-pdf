using ThorPdf.Core;
using ThorPdf.Core.Conversion;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Qué páginas necesitan OCR. No basta con contar letras: un escaneo completo puede traer un encabezado o un número de página digital, y una página digital puede tener una foto grande.
/// Tampoco basta con ver una imagen: un escaneo ya reconocido no debe reconocerse otra vez, porque su texto quedaría dos veces.
/// </summary>
internal sealed partial class PdfEngine
{
    internal enum OcrNeed
    {
        /// <summary>Tiene algo dibujado y casi ningún texto que se pueda buscar.</summary>
        Needed,

        /// <summary>Su texto es digital: ya se puede buscar y copiar.</summary>
        HasText,

        /// <summary>Un escaneo al que ya se le puso texto invisible encima.</summary>
        AlreadyRead,

        /// <summary>No hay ninguna imagen ni dibujo donde buscar letras.</summary>
        Nothing,
    }

    /// <param name="Garbled">Su texto digital no corresponde a letras (una fuente sin tabla de caracteres): se ve bien, pero no se puede buscar ni copiar.</param>
    /// <param name="Layer">El texto invisible que se puede quitar para poner otro; null si no hay, o si está donde no se puede quitar.</param>
    internal sealed record OcrState(OcrNeed Need, bool Garbled, bool HasPictures, List<IntPtr>? Layer);

    /// <summary>Desde esta parte de la hoja, una imagen puede ser el escaneo de la hoja entera.</summary>
    private const float ScanCover = 0.5f;

    /// <summary>
    /// Cuánto de esa imagen ocupan las letras digitales de una página normal: un párrafo o dos ya pasan del 3 %. Un encabezado con un número de página no llega al 2 %.
    /// </summary>
    private const float TextCover = 0.03f;

    private const int FewLetters = 20;

    internal OcrState CheckOcr(int index)
    {
        RequireDocument();
        RequirePage(index);
        IntPtr page = FPDF_LoadPage(_document, index);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {index + 1}.");
        try
        {
            return CheckOcr(page, index) with { Layer = null }; // sus objetos se cierran con la página
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    private OcrState CheckOcr(IntPtr page, int index)
    {
        if (FPDF_GetPageSizeByIndex(_document, index, out double w, out double h) == 0 || w < 1 || h < 1) return new OcrState(OcrNeed.Needed, false, true, null);
        var view = new PageView(page, (float)w, (float)h);
        var paper = new Zone(0, 0, (float)w, (float)h);
        var reader = new ContentReader(view, paper);
        reader.Read(page);
        var pictures = reader.Shapes.Where(s => s.Kind == ContentShapeKind.Image).Select(s => new Zone(s.X0, s.Y0, s.X1, s.Y1).Cut(paper)).Where(z => !z.IsEmpty).ToList();
        bool drawn = reader.Shapes.Count > 0;

        int visible = 0, unseen = 0, bad = 0;
        float ink = 0;
        IntPtr text = FPDFText_LoadPage(page);
        if (text != IntPtr.Zero)
        {
            try
            {
                int n = Math.Min(FPDFText_CountChars(text), Limits.MaxPageTextChars);
                for (int i = 0; i < n; i++)
                {
                    uint cp = FPDFText_GetUnicode(text, i);
                    if (cp <= 0xFFFF && char.IsWhiteSpace((char)cp)) continue;
                    IntPtr obj = FPDFText_GetTextObject(text, i);
                    if (obj == IntPtr.Zero) continue; // un espacio o un salto que agrega PDFium
                    if (FPDFTextObj_GetTextRenderMode(obj) is 3 or 7)
                    {
                        unseen++;
                        continue;
                    }
                    if (FPDFText_GetCharBox(text, i, out double l, out double r, out double b, out double t) == 0) continue;
                    var box = view.Box(l, b, r, t).Cut(paper);
                    if (box.IsEmpty) continue;
                    visible++;
                    if (cp is 0 or 0xFFFD or (>= 0xE000 and <= 0xF8FF) || (cp < 0x20 && cp != 2) || FPDFText_HasUnicodeMapError(text, i) == 1) bad++;
                    if (pictures.Exists(p => p.Has((box.X0 + box.X1) / 2, (box.Y0 + box.Y1) / 2))) ink += box.Width * box.Height;
                }
            }
            finally
            {
                FPDFText_ClosePage(text);
            }
        }

        bool garbled = visible > 0 && bad > 0.3f * visible;
        int useful = garbled ? 0 : visible;
        var need = OcrNeed.HasText;
        if (unseen > 2) need = OcrNeed.AlreadyRead;
        else if (!drawn && !garbled) need = useful > 0 ? OcrNeed.HasText : OcrNeed.Nothing;
        else if (garbled || useful <= FewLetters) need = OcrNeed.Needed;
        else
        {
            float covered = Covered(pictures, paper);
            if (covered >= ScanCover && ink < TextCover * covered * paper.Width * paper.Height) need = OcrNeed.Needed;
        }
        return new OcrState(need, garbled, drawn, unseen > 2 ? InvisibleText(page, unseen) : []);
    }

    /// <summary>La parte de la hoja que cubren las imágenes, sin contar dos veces donde se enciman.</summary>
    private static float Covered(List<Zone> pictures, Zone paper)
    {
        const int Side = 40;
        int hit = 0;
        for (int i = 0; i < Side * Side; i++)
        {
            float x = (i % Side + 0.5f) / Side * paper.Width, y = (i / Side + 0.5f) / Side * paper.Height;
            if (pictures.Exists(p => p.Has(x, y))) hit++;
        }
        return hit / (float)(Side * Side);
    }

    /// <summary>El texto invisible de la página, o null si hay dentro de un formulario: de ahí PDFium no lo puede quitar bien.</summary>
    private static List<IntPtr>? InvisibleText(IntPtr page, int expected)
    {
        var found = new List<IntPtr>();
        int count = FPDFPage_CountObjects(page);
        for (int i = 0; i < count; i++)
        {
            IntPtr obj = FPDFPage_GetObject(page, i);
            int type = FPDFPageObj_GetType(obj);
            if (type == FPDF_PAGEOBJ_TEXT && FPDFTextObj_GetTextRenderMode(obj) is 3 or 7) found.Add(obj);
            else if (type == FPDF_PAGEOBJ_FORM && HasInvisible(obj, 0)) return null;
        }
        return found.Count > 0 || expected == 0 ? found : null;

        static bool HasInvisible(IntPtr form, int depth)
        {
            int count = depth > 12 ? 0 : FPDFFormObj_CountObjects(form);
            for (int i = 0; i < count; i++)
            {
                IntPtr obj = FPDFFormObj_GetObject(form, (uint)i);
                int type = FPDFPageObj_GetType(obj);
                if (type == FPDF_PAGEOBJ_TEXT ? FPDFTextObj_GetTextRenderMode(obj) is 3 or 7 : type == FPDF_PAGEOBJ_FORM && HasInvisible(obj, depth + 1)) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// La página en grises, como la leerá el OCR: sin comentarios ni campos, que no son del documento, y sin el texto digital, que ya se puede buscar y quedaría dos veces.
    /// </summary>
    private unsafe byte[] DrawForOcr(int index, int width, int height, int rotation, bool withText)
    {
        IntPtr page = FPDF_LoadPage(_document, index); // aparte de la que se va a escribir: apagar su texto la daría por cambiada
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {index + 1}.");
        try
        {
            if (!withText) SetTextActive(page, false);
            var gray = new byte[width * height];
            fixed (byte* p = gray)
            {
                IntPtr bitmap = FPDFBitmap_CreateEx(width, height, FPDFBitmap_Gray, (IntPtr)p, width);
                if (bitmap == IntPtr.Zero) throw new EngineException(WorkerErrorCode.OutOfMemory, "Memoria insuficiente para renderizar la página.");
                FPDFBitmap_FillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);
                FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, rotation, 0);
                FPDFBitmap_Destroy(bitmap);
            }
            return gray;
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }
}
