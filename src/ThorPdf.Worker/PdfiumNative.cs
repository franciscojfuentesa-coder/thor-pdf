using System.Runtime.InteropServices;

namespace ThorPdf.Worker;

/// <summary>
/// Declaraciones mínimas de la API pública de PDFium (fpdfview.h, fpdf_text.h).
/// No se inicializa FPDF_FORMFILLINFO: sin entorno de formularios no se ejecuta
/// JavaScript ni acciones del documento, y además se usa la compilación sin V8.
/// </summary>
internal static class PdfiumNative
{
    private const string Lib = "pdfium.dll";

    public const int FPDF_ERR_SUCCESS = 0;
    public const int FPDF_ERR_UNKNOWN = 1;
    public const int FPDF_ERR_FILE = 2;
    public const int FPDF_ERR_FORMAT = 3;
    public const int FPDF_ERR_PASSWORD = 4;
    public const int FPDF_ERR_SECURITY = 5;
    public const int FPDF_ERR_PAGE = 6;

    /// <summary>Dibuja la apariencia de las anotaciones.</summary>
    public const int FPDF_ANNOT = 0x01;

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDF_InitLibrary();

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDF_DestroyLibrary();

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDF_GetLastError();

    /// <summary>La contraseña va ya en UTF-8 terminada en cero, para poder borrarla después (ver LoadWithPassword).</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDF_LoadMemDocument64(IntPtr dataBuf, nuint size, byte[]? password);

    /// <summary>Abre leyendo por bloques con <see cref="FPDF_FILEACCESS"/>, que debe seguir vivo mientras el documento esté abierto.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe IntPtr FPDF_LoadCustomDocument(FPDF_FILEACCESS* fileAccess, byte[]? password);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDF_CloseDocument(IntPtr document);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_GetPageCount(IntPtr document);

    /// <summary>Cero si la tabla de referencias estaba dañada y PDFium la reconstruyó.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_DocumentHasValidCrossReferenceTable(IntPtr document);

    // ---------- Organización de páginas y guardado (fpdf_ppo.h, fpdf_save.h, fpdf_edit.h) ----------

    public const uint FPDF_NO_INCREMENTAL = 1 << 1;
    public const uint FPDF_INCREMENTAL = 1;

    // ---------- Anotaciones (fpdf_annot.h) ----------

    public const int FPDF_ANNOT_TEXT = 1;
    public const int FPDFANNOT_COLORTYPE_Color = 0;
    public const int FPDF_ANNOT_FLAG_HIDDEN = 1 << 1;
    public const int FPDF_ANNOT_FLAG_PRINT = 1 << 2;
    public const int FPDF_ANNOT_FLAG_NOZOOM = 1 << 3;
    public const int FPDF_ANNOT_FLAG_NOROTATE = 1 << 4;

    [StructLayout(LayoutKind.Sequential)]
    public struct FS_QUADPOINTSF
    {
        public float X1, Y1, X2, Y2, X3, Y3, X4, Y4;
    }

    public const int FPDF_ANNOT_HIGHLIGHT = 9;
    public const int FPDF_ANNOT_WIDGET = 20;

    // ---------- Formularios (fpdf_formfill.h) ----------

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFDOC_InitFormFillEnvironment(IntPtr document, IntPtr formInfo);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFDOC_ExitFormFillEnvironment(IntPtr form);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_GetFormType(IntPtr document);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FORM_OnAfterLoadPage(IntPtr page, IntPtr form);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FORM_OnBeforeClosePage(IntPtr page, IntPtr form);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDF_FFLDraw(IntPtr form, IntPtr bitmap, IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDF_SetFormFieldHighlightAlpha(IntPtr form, byte alpha);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_GetFormFieldType(IntPtr form, IntPtr annot);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_GetFormFieldFlags(IntPtr form, IntPtr annot);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFAnnot_GetFormFieldName(IntPtr form, IntPtr annot, IntPtr buffer, uint length);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFAnnot_GetFormFieldAlternateName(IntPtr form, IntPtr annot, IntPtr buffer, uint length);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFAnnot_GetFormFieldValue(IntPtr form, IntPtr annot, IntPtr buffer, uint length);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFAnnot_GetFormFieldExportValue(IntPtr form, IntPtr annot, IntPtr buffer, uint length);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_IsChecked(IntPtr form, IntPtr annot);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_GetOptionCount(IntPtr form, IntPtr annot);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFAnnot_GetOptionLabel(IntPtr form, IntPtr annot, int index, IntPtr buffer, uint length);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_IsOptionSelected(IntPtr form, IntPtr annot, int index);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FORM_SetFocusedAnnot(IntPtr form, IntPtr annot);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FORM_SelectAllText(IntPtr form, IntPtr page);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FORM_ReplaceSelection(IntPtr form, IntPtr page, [MarshalAs(UnmanagedType.LPWStr)] string text);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FORM_ForceToKillFocus(IntPtr form);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FORM_OnLButtonDown(IntPtr form, IntPtr page, int modifier, double x, double y);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FORM_OnLButtonUp(IntPtr form, IntPtr page, int modifier, double x, double y);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FORM_SetIndexSelected(IntPtr form, IntPtr page, int index, int selected);
    public const int FPDF_ANNOT_SQUARE = 5;
    public const int FPDF_ANNOT_CIRCLE = 6;
    public const int FPDF_ANNOT_STAMP = 13;
    public const int FPDF_ANNOT_INK = 15;

    [StructLayout(LayoutKind.Sequential)]
    public struct FS_POINTF
    {
        public float X, Y;
    }

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_AddInkStroke(IntPtr annot, FS_POINTF[] points, UIntPtr count);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_SetAP(IntPtr annot, int appearanceMode, [MarshalAs(UnmanagedType.LPWStr)] string? value);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFFont_GetGlyphWidth(IntPtr font, uint glyph, float fontSize, out float width);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFFont_GetGlyphPath(IntPtr font, uint glyph, float fontSize);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFGlyphPath_CountGlyphSegments(IntPtr glyphPath);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFGlyphPath_GetGlyphPathSegment(IntPtr glyphPath, int index);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPathSegment_GetPoint(IntPtr segment, out float x, out float y);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPathSegment_GetType(IntPtr segment);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPathSegment_GetClose(IntPtr segment);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFPageObj_NewImageObj(IntPtr document);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFPage_New(IntPtr document, int pageIndex, double width, double height);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe int FPDFImageObj_SetBitmap(IntPtr* pages, int count, IntPtr imageObject, IntPtr bitmap);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFImageObj_SetMatrix(IntPtr imageObject, double a, double b, double c, double d, double e, double f);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFPage_InsertObject(IntPtr page, IntPtr pageObject);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPage_InsertObjectAtIndex(IntPtr page, IntPtr pageObject, UIntPtr index);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPageObj_SetMatrix(IntPtr pageObject, in FS_MATRIX matrix);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPage_RemoveObject(IntPtr page, IntPtr pageObject);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPage_Flatten(IntPtr page, int flag);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_GetPageBoundingBox(IntPtr page, out FS_RECTF rect);

    public const int FLAT_NORMALDISPLAY = 0;

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFTextObj_SetTextRenderMode(IntPtr textObject, int renderMode);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFTextObj_GetTextRenderMode(IntPtr textObject);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFText_GetTextObject(IntPtr textPage, int index);

    /// <summary>1 si la fuente no dice qué letra es (el texto se ve, pero lo que se copia no sirve).</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_HasUnicodeMapError(IntPtr textPage, int index);

    public const int FPDF_TEXTRENDERMODE_INVISIBLE = 3;

    public const int FPDF_ANNOT_FREETEXT = 3;
    public const int FPDF_ANNOT_APPEARANCEMODE_NORMAL = 0;
    public const int FPDF_SEGMENT_LINETO = 0;
    public const int FPDF_SEGMENT_BEZIERTO = 1;
    public const int FPDF_SEGMENT_MOVETO = 2;

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_SetBorder(IntPtr annot, float horizontalRadius, float verticalRadius, float borderWidth);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_AppendObject(IntPtr annot, IntPtr pageObject);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_GetRect(IntPtr annot, out FS_RECTF rect);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFText_LoadStandardFont(IntPtr document, [MarshalAs(UnmanagedType.LPStr)] string font);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFFont_Close(IntPtr font);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFPageObj_CreateTextObj(IntPtr document, IntPtr font, float fontSize);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_SetText(IntPtr textObject, [MarshalAs(UnmanagedType.LPWStr)] string text);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPageObj_SetFillColor(IntPtr pageObject, uint r, uint g, uint b, uint a);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPageObj_SetStrokeColor(IntPtr pageObject, uint r, uint g, uint b, uint a);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPageObj_SetStrokeWidth(IntPtr pageObject, float width);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFPageObj_Transform(IntPtr pageObject, double a, double b, double c, double d, double e, double f);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPageObj_GetBounds(IntPtr pageObject, out float left, out float bottom, out float right, out float top);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFPageObj_CreateNewRect(float x, float y, float w, float h);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFPageObj_CreateNewPath(float x, float y);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPath_LineTo(IntPtr path, float x, float y);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPageObj_SetLineCap(IntPtr pageObject, int lineCap);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPageObj_SetLineJoin(IntPtr pageObject, int lineJoin);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPath_SetDrawMode(IntPtr path, int fillMode, int stroke);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFPageObj_Destroy(IntPtr pageObject);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFPage_GetAnnot(IntPtr page, int index);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_GetSubtype(IntPtr annot);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_GetColor(IntPtr annot, int type, out uint r, out uint g, out uint b, out uint a);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern UIntPtr FPDFAnnot_CountAttachmentPoints(IntPtr annot);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_GetAttachmentPoints(IntPtr annot, UIntPtr index, out FS_QUADPOINTSF quadPoints);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_GetFlags(IntPtr annot);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFAnnot_GetStringValue(IntPtr annot, [MarshalAs(UnmanagedType.LPStr)] string key, IntPtr buffer, uint length);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFAnnot_GetAP(IntPtr annot, int appearanceMode, IntPtr buffer, uint length);

    /// <summary>El comentario al que apunta esa clave (IRT, Parent…); hay que cerrarlo. Cero si no hay.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFAnnot_GetLinkedAnnot(IntPtr annot, [MarshalAs(UnmanagedType.LPStr)] string key);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPage_GetAnnotIndex(IntPtr page, IntPtr annot);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_GetNumberValue(IntPtr annot, [MarshalAs(UnmanagedType.LPStr)] string key, out float value);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_HasKey(IntPtr annot, [MarshalAs(UnmanagedType.LPStr)] string key);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFPage_CreateAnnot(IntPtr page, int subtype);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFPage_CloseAnnot(IntPtr annot);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPage_GetAnnotCount(IntPtr page);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPage_RemoveAnnot(IntPtr page, int index);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_SetColor(IntPtr annot, int type, uint r, uint g, uint b, uint a);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_AppendAttachmentPoints(IntPtr annot, ref FS_QUADPOINTSF quadPoints);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_SetRect(IntPtr annot, ref FS_RECTF rect);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_SetFlags(IntPtr annot, int flags);

    /// <summary>La clave es ASCII; el valor, UTF-16LE terminado en cero.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAnnot_SetStringValue(IntPtr annot, [MarshalAs(UnmanagedType.LPStr)] string key, [MarshalAs(UnmanagedType.LPWStr)] string value);

    // ---------- Objetos de página e imágenes (fpdf_edit.h), para comprimir ----------

    public const int FPDF_PAGEOBJ_IMAGE = 3;
    public const int FPDF_PAGEOBJ_TEXT = 1;
    public const int FPDF_PAGEOBJ_PATH = 2;
    public const int FPDF_PAGEOBJ_FORM = 5;

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFFormObj_CountObjects(IntPtr formObject);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFFormObj_GetObject(IntPtr formObject, uint index);

    // ---- Edición de texto (fpdf_edit.h) ----

    [StructLayout(LayoutKind.Sequential)]
    public struct FS_MATRIX
    {
        public float A, B, C, D, E, F;
    }

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPageObj_GetMatrix(IntPtr pageObject, out FS_MATRIX matrix);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPageObj_GetFillColor(IntPtr pageObject, out uint r, out uint g, out uint b, out uint a);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFTextObj_GetFontSize(IntPtr textObject, out float size);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFTextObj_GetFont(IntPtr textObject);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe uint FPDFTextObj_GetText(IntPtr textObject, IntPtr textPage, char* buffer, uint length);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe UIntPtr FPDFFont_GetBaseFontName(IntPtr font, byte* buffer, UIntPtr length);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFFont_GetWeight(IntPtr font);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFFont_GetItalicAngle(IntPtr font, out int angle);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFFont_GetIsEmbedded(IntPtr font);

    public const int FPDF_FONT_TRUETYPE = 2;

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFText_LoadFont(IntPtr document, byte[] data, uint size, int fontType, int cid);
    public const int FPDFBitmap_Gray = 1;
    public const int FPDFBitmap_BGR = 2;
    public const int FPDFBitmap_BGRA = 4;

    [StructLayout(LayoutKind.Sequential)]
    public struct FPDF_IMAGEOBJ_METADATA
    {
        public uint Width;
        public uint Height;
        public float HorizontalDpi;
        public float VerticalDpi;
        public uint BitsPerPixel;
        public int ColorSpace;
        public int MarkedContentId;
    }

    /// <summary>«unsigned long» es de 32 bits en Windows; el relleno antes del puntero lo pone el marshaling secuencial.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct FPDF_FILEACCESS
    {
        public uint FileLength;
        public delegate* unmanaged<void*, uint, byte*, uint, int> GetBlock;
        public void* Param;
    }

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPage_CountObjects(IntPtr page);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFPage_GetObject(IntPtr page, int index);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPageObj_GetType(IntPtr pageObject);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPageObj_HasTransparency(IntPtr pageObject);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPath_GetDrawMode(IntPtr path, out int fillMode, out int stroke);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFImageObj_GetImageMetadata(IntPtr imageObject, IntPtr page, out FPDF_IMAGEOBJ_METADATA metadata);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFImageObj_GetImageDataRaw(IntPtr imageObject, IntPtr buffer, uint length);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFImageObj_GetImageFilterCount(IntPtr imageObject);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFImageObj_GetImageFilter(IntPtr imageObject, int index, IntPtr buffer, uint length);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFImageObj_GetBitmap(IntPtr imageObject);

    /// <summary>La imagen como se dibuja (con su transparencia), del tamaño que indique su matriz.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFImageObj_GetRenderedBitmap(IntPtr document, IntPtr page, IntPtr imageObject);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFImageObj_GetImagePixelSize(IntPtr imageObject, out uint width, out uint height);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe int FPDFImageObj_LoadJpegFileInline(IntPtr* pages, int count, IntPtr imageObject, FPDF_FILEACCESS* fileAccess);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPage_GenerateContent(IntPtr page);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFPage_Delete(IntPtr document, int pageIndex);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFBitmap_GetFormat(IntPtr bitmap);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFBitmap_GetWidth(IntPtr bitmap);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFBitmap_GetHeight(IntPtr bitmap);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDF_CreateNewDocument();

    /// <summary>«unsigned long» es de 32 bits en Windows.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe int FPDF_ImportPagesByIndex(IntPtr destDoc, IntPtr srcDoc, int* pageIndices, uint length, int index);

    /// <summary>Lleva esas páginas, en ese orden, al lugar indicado.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe int FPDF_MovePages(IntPtr document, int* pageIndices, uint length, int destination);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFPage_SetMediaBox(IntPtr page, float left, float bottom, float right, float top);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFPage_SetCropBox(IntPtr page, float left, float bottom, float right, float top);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPage_GetTrimBox(IntPtr page, out float left, out float bottom, out float right, out float top);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFPage_SetTrimBox(IntPtr page, float left, float bottom, float right, float top);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPage_GetBleedBox(IntPtr page, out float left, out float bottom, out float right, out float top);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFPage_SetBleedBox(IntPtr page, float left, float bottom, float right, float top);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPage_GetArtBox(IntPtr page, out float left, out float bottom, out float right, out float top);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFPage_SetArtBox(IntPtr page, float left, float bottom, float right, float top);

    /// <summary>Envuelve el contenido de la página en una transformación y un recorte (cualquiera de los dos puede faltar).</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe int FPDFPage_TransFormWithClip(IntPtr page, FS_MATRIX* matrix, FS_RECTF* clipRect);

    /// <summary>Mueve y escala el recuadro de las anotaciones; no los puntos de resaltados, líneas ni trazos.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFPage_TransformAnnots(IntPtr page, double a, double b, double c, double d, double e, double f);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPage_GetRotation(IntPtr page);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFPage_SetRotation(IntPtr page, int rotate);

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct FPDF_FILEWRITE
    {
        public int Version;
        public delegate* unmanaged<FPDF_FILEWRITE*, void*, uint, int> WriteBlock;
    }

    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe int FPDF_SaveAsCopy(IntPtr document, FPDF_FILEWRITE* fileWrite, uint flags);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_GetPageSizeByIndex(IntPtr document, int pageIndex, out double width, out double height);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDF_LoadPage(IntPtr document, int pageIndex);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDF_ClosePage(IntPtr page);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFBitmap_Create(int width, int height, int alpha);

    /// <summary>
    /// Formato BGRx de 32 bits (fpdfview.h: Unknown=0, Gray=1, BGR=2, BGRx=3, BGRA=4).
    /// Con 2 (BGR, 3 bytes por píxel) cada fila ocupaba el 75 % del ancho: alfas 7 a 12.
    /// </summary>
    public const int FPDFBitmap_BGRx = 3;

    /// <summary>Crea un mapa de bits sobre un búfer externo: PDFium dibuja directamente en él y no lo libera.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFBitmap_CreateEx(int width, int height, int format, IntPtr firstScan, int stride);

    // En versiones recientes devuelve FPDF_BOOL; en antiguas, void. El valor no se usa.
    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFBitmap_GetBuffer(IntPtr bitmap);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFBitmap_GetStride(IntPtr bitmap);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFBitmap_Destroy(IntPtr bitmap);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFText_LoadPage(IntPtr page);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFText_ClosePage(IntPtr textPage);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_CountChars(IntPtr textPage);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe int FPDFText_GetText(IntPtr textPage, int startIndex, int count, char* result);

    // ---- Búsqueda (fpdf_text.h) ----

    public const uint FPDF_MATCHCASE = 0x00000001;
    public const uint FPDF_MATCHWHOLEWORD = 0x00000002;

    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe IntPtr FPDFText_FindStart(IntPtr textPage, char* findWhat, uint flags, int startIndex);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_FindNext(IntPtr handle);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_GetSchResultIndex(IntPtr handle);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_GetSchCount(IntPtr handle);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern void FPDFText_FindClose(IntPtr handle);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_CountRects(IntPtr textPage, int startIndex, int count);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_GetRect(IntPtr textPage, int rectIndex, out double left, out double top, out double right, out double bottom);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_PageToDevice(IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate,
        double pageX, double pageY, out int deviceX, out int deviceY);

    // ---- Índice (fpdf_doc.h) ----

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFBookmark_GetFirstChild(IntPtr document, IntPtr bookmark);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFBookmark_GetNextSibling(IntPtr document, IntPtr bookmark);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFBookmark_GetTitle(IntPtr bookmark, IntPtr buffer, uint bufferLength);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFBookmark_GetDest(IntPtr document, IntPtr bookmark);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFBookmark_GetAction(IntPtr bookmark);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFAction_GetDest(IntPtr document, IntPtr action);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFDest_GetDestPageIndex(IntPtr document, IntPtr dest);

    // ---- Metadatos ----

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDF_GetMetaText(IntPtr document, [MarshalAs(UnmanagedType.LPStr)] string tag, IntPtr buffer, uint bufferLength);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_GetFileVersion(IntPtr document, out int fileVersion);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_GetSecurityHandlerRevision(IntPtr document);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDF_GetDocPermissions(IntPtr document);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFDoc_GetAttachmentCount(IntPtr document);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFDoc_GetJavaScriptActionCount(IntPtr document);

    // ---- Selección de texto ----

    /// <summary>Unicode del carácter en la posición indicada (0 si no tiene).</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFText_GetUnicode(IntPtr textPage, int index);

    /// <summary>Caja «holgada» del carácter (altura de línea completa), en coordenadas de página.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_GetLooseCharBox(IntPtr textPage, int index, out FS_RECTF rect);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern double FPDFText_GetFontSize(IntPtr textPage, int index);

    /// <summary>Escala y giro con que se dibuja el carácter.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_GetMatrix(IntPtr textPage, int index, out FS_MATRIX matrix);

    /// <summary>Texto dentro de un rectángulo (coordenadas de página). Devuelve los caracteres escritos o necesarios.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe int FPDFText_GetBoundedText(IntPtr textPage, double left, double top, double right, double bottom, char* buffer, int length);

    /// <summary>Firmas digitales del documento (fpdf_signature.h).</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_GetSignatureCount(IntPtr document);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDF_GetSignatureObject(IntPtr document, int index);

    /// <summary>Con búfer nulo, cuántos números tiene el rango firmado (0: el campo todavía no está firmado).</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern unsafe uint FPDFSignatureObj_GetByteRange(IntPtr signature, int* buffer, uint length);

    /// <summary>Lo que permite una certificación: 1 nada, 2 rellenar y firmar, 3 también comentar; 0 si no certifica.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFSignatureObj_GetDocMDPPermission(IntPtr signature);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_GetCharBox(IntPtr textPage, int index, out double left, out double right, out double bottom, out double top);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDF_DeviceToPage(IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate,
        int deviceX, int deviceY, out double pageX, out double pageY);

    // ---- Enlaces (fpdf_doc.h) ----

    [StructLayout(LayoutKind.Sequential)]
    public struct FS_RECTF
    {
        public float Left, Top, Right, Bottom;
    }

    public const uint PDFACTION_GOTO = 1;
    public const uint PDFACTION_REMOTEGOTO = 2;
    public const uint PDFACTION_URI = 3;
    public const uint PDFACTION_LAUNCH = 4;
    public const uint PDFACTION_EMBEDDEDGOTO = 5;

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFLink_Enumerate(IntPtr page, ref int startPos, out IntPtr link);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFLink_GetAnnotRect(IntPtr link, out FS_RECTF rect);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFLink_GetDest(IntPtr document, IntPtr link);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFLink_GetAction(IntPtr link);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFAction_GetType(IntPtr action);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFAction_GetURIPath(IntPtr document, IntPtr action, IntPtr buffer, uint bufferLength);

    // ---- Adjuntos (fpdf_attachment.h) ----

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFDoc_GetAttachment(IntPtr document, int index);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern uint FPDFAttachment_GetName(IntPtr attachment, IntPtr buffer, uint bufferLength);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFAttachment_GetFile(IntPtr attachment, IntPtr buffer, uint bufferLength, out uint outLength);

    // ---- Leer lo que se ve, para convertir (fpdf_edit.h, fpdf_transformpage.h, fpdf_text.h) ----

    public const int FPDF_PAGEOBJ_SHADING = 4;

    /// <summary>Con falso el objeto no se dibuja. Solo vale para esta copia cargada de la página.</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPageObj_SetIsActive(IntPtr pageObject, int active);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPageObj_GetStrokeColor(IntPtr pageObject, out uint r, out uint g, out uint b, out uint a);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPageObj_GetStrokeWidth(IntPtr pageObject, out float width);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFPath_CountSegments(IntPtr path);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFPath_GetPathSegment(IntPtr path, int index);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFPageObj_GetClipPath(IntPtr pageObject);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFClipPath_CountPaths(IntPtr clipPath);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFClipPath_CountPathSegments(IntPtr clipPath, int pathIndex);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern IntPtr FPDFClipPath_GetPathSegment(IntPtr clipPath, int pathIndex, int segmentIndex);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_GetFillColor(IntPtr textPage, int index, out uint r, out uint g, out uint b, out uint a);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_GetStrokeColor(IntPtr textPage, int index, out uint r, out uint g, out uint b, out uint a);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_GetCharOrigin(IntPtr textPage, int index, out double x, out double y);

    /// <summary>1 si el carácter lo agregó PDFium (un espacio o un salto de línea que el PDF no trae).</summary>
    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFText_IsGenerated(IntPtr textPage, int index);

    [DllImport(Lib, ExactSpelling = true)]
    public static extern int FPDFFont_GetFlags(IntPtr font);
}
