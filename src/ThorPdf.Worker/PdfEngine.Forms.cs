using System.Runtime.InteropServices;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Formularios (AcroForm): lista de campos y cambio de valores con el motor de formularios de PDFium, que
/// regenera la apariencia de cada campo. El motor se compila sin JavaScript ni XFA: los scripts de los
/// formularios no se ejecutan y los formularios XFA dinámicos no se pueden rellenar.
/// </summary>
internal sealed partial class PdfEngine
{
    private IntPtr _form;
    private IntPtr _formInfo;

    private void InitForms()
    {
        // FPDF_FORMFILLINFO versión 1 sin funciones de retorno: PDFium comprueba cada una antes de llamarla.
        _formInfo = Marshal.AllocHGlobal(1024);
        unsafe
        {
            new Span<byte>((void*)_formInfo, 1024).Clear();
        }
        Marshal.WriteInt32(_formInfo, 1);
        _form = FPDFDOC_InitFormFillEnvironment(_document, _formInfo);
        if (_form != IntPtr.Zero) FPDF_SetFormFieldHighlightAlpha(_form, 0);
    }

    private void ExitForms()
    {
        if (_form != IntPtr.Zero)
        {
            FPDFDOC_ExitFormFillEnvironment(_form);
            _form = IntPtr.Zero;
        }
        if (_formInfo != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_formInfo);
            _formInfo = IntPtr.Zero;
        }
    }

    private static bool FormsAllowed(IntPtr document)
    {
        if (FPDF_GetSecurityHandlerRevision(document) == -1) return true;
        const uint Annotate = 1 << 5, FillForms = 1 << 8;
        return (FPDF_GetDocPermissions(document) & (Annotate | FillForms)) != 0;
    }

    public FormFieldList ListFormFields()
    {
        RequireDocument();
        var items = new List<FormFieldInfo>();
        bool truncated = false;
        if (_form == IntPtr.Zero) return new FormFieldList([], false);
        for (int p = 0; p < _pageCount && !truncated; p++)
        {
            IntPtr page = FPDF_LoadPage(_document, p);
            if (page == IntPtr.Zero) continue;
            FORM_OnAfterLoadPage(page, _form);
            try
            {
                int count = FPDFPage_GetAnnotCount(page);
                for (int i = 0; i < count; i++)
                {
                    IntPtr annot = FPDFPage_GetAnnot(page, i);
                    if (annot == IntPtr.Zero) continue;
                    try
                    {
                        if (FPDFAnnot_GetSubtype(annot) != FPDF_ANNOT_WIDGET) continue;
                        int type = FPDFAnnot_GetFormFieldType(_form, annot);
                        if (type is < 1 or > 7) continue;
                        if (items.Count >= Limits.MaxFormFields)
                        {
                            truncated = true;
                            break;
                        }
                        items.Add(ReadField(page, annot, p, i, (FormFieldType)type));
                    }
                    finally
                    {
                        FPDFPage_CloseAnnot(annot);
                    }
                }
            }
            finally
            {
                FORM_OnBeforeClosePage(page, _form);
                FPDF_ClosePage(page);
            }
        }
        return new FormFieldList([.. items], truncated);
    }

    private FormFieldInfo ReadField(IntPtr page, IntPtr annot, int pageIndex, int index, FormFieldType type)
    {
        IntPtr form = _form;
        string name = ReadUtf16((b, l) => FPDFAnnot_GetFormFieldName(form, annot, b, l));
        string label = ReadUtf16((b, l) => FPDFAnnot_GetFormFieldAlternateName(form, annot, b, l));
        string value = ReadUtf16((b, l) => FPDFAnnot_GetFormFieldValue(form, annot, b, l));
        string export = type is FormFieldType.CheckBox or FormFieldType.RadioButton
            ? ReadUtf16((b, l) => FPDFAnnot_GetFormFieldExportValue(form, annot, b, l)) : "";
        var options = new List<string>();
        int selected = -1;
        if (type is FormFieldType.ComboBox or FormFieldType.ListBox)
        {
            int n = Math.Min(FPDFAnnot_GetOptionCount(form, annot), Limits.MaxFieldOptions);
            for (int o = 0; o < n; o++)
            {
                int k = o;
                options.Add(ReadUtf16((b, l) => FPDFAnnot_GetOptionLabel(form, annot, k, b, l)));
                if (selected < 0 && FPDFAnnot_IsOptionSelected(form, annot, o) != 0) selected = o;
            }
        }
        var bounds = FPDFAnnot_GetRect(annot, out var rc) != 0
            ? Normalize(page, rc.Left, Math.Max(rc.Top, rc.Bottom), rc.Right, Math.Min(rc.Top, rc.Bottom), 0)
            : new HitRect(0, 0, 0, 0, 0);
        return new FormFieldInfo(pageIndex, index, type, FPDFAnnot_GetFormFieldFlags(form, annot), name, label, value,
            FPDFAnnot_IsChecked(form, annot) != 0, export, [.. options], selected, bounds);
    }

    /// <summary>Cambia el valor de un campo como lo haría el usuario en pantalla (el motor regenera su apariencia).</summary>
    public void SetFormField(SetFormFieldRequest request)
    {
        RequireDocument();
        RequirePage(request.PageIndex);
        if (_form == IntPtr.Zero) throw new EngineException(WorkerErrorCode.InvalidRequest, "Este documento no tiene formulario.");
        if (!FormsAllowed(_document)) throw new EngineException(WorkerErrorCode.AssemblyNotAllowed, "El autor de este PDF no permite rellenar el formulario.");

        IntPtr page = FPDF_LoadPage(_document, request.PageIndex);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {request.PageIndex + 1}.");
        _changedPages.Add(request.PageIndex);
        FORM_OnAfterLoadPage(page, _form);
        IntPtr annot = IntPtr.Zero;
        try
        {
            annot = FPDFPage_GetAnnot(page, request.Index);
            if (annot == IntPtr.Zero || FPDFAnnot_GetSubtype(annot) != FPDF_ANNOT_WIDGET)
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, "El campo ya no existe; actualice la lista.");
            }
            var type = (FormFieldType)FPDFAnnot_GetFormFieldType(_form, annot);
            if ((FPDFAnnot_GetFormFieldFlags(_form, annot) & 1) != 0)
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, "Ese campo es de solo lectura.");
            }

            switch (request.Action)
            {
                case FormFieldAction.SetText when type is FormFieldType.Text or FormFieldType.ComboBox:
                    if (FORM_SetFocusedAnnot(_form, annot) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo activar el campo.");
                    FORM_SelectAllText(_form, page);
                    FORM_ReplaceSelection(_form, page, request.Text);
                    FORM_ForceToKillFocus(_form);
                    {
                        // Comprobación: el campo puede limitar el largo o rechazar el texto.
                        IntPtr form = _form;
                        string now = ReadUtf16((b, l) => FPDFAnnot_GetFormFieldValue(form, annot, b, l));
                        static string Norm(string s) => s.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
                        if (Norm(now) != Norm(request.Text))
                        {
                            throw new EngineException(WorkerErrorCode.InvalidRequest,
                                now.Length > 0 && Norm(request.Text).StartsWith(Norm(now), StringComparison.Ordinal)
                                    ? $"El campo admite como máximo {now.Length} caracteres; quedó «{now}»."
                                    : "El campo no aceptó el texto.");
                        }
                    }
                    break;
                case FormFieldAction.SetChecked when type is FormFieldType.CheckBox or FormFieldType.RadioButton:
                    if ((FPDFAnnot_IsChecked(_form, annot) != 0) != request.Checked)
                    {
                        // Un clic en el centro del control, igual que con el ratón.
                        if (FPDFAnnot_GetRect(annot, out var rc) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo ubicar el campo.");
                        double x = (rc.Left + rc.Right) / 2, y = (rc.Top + rc.Bottom) / 2;
                        FORM_OnLButtonDown(_form, page, 0, x, y);
                        FORM_OnLButtonUp(_form, page, 0, x, y);
                    }
                    break;
                case FormFieldAction.SelectOption when type is FormFieldType.ComboBox or FormFieldType.ListBox:
                    if (request.OptionIndex < 0 || request.OptionIndex >= FPDFAnnot_GetOptionCount(_form, annot))
                    {
                        throw new EngineException(WorkerErrorCode.InvalidRequest, "Opción fuera de rango.");
                    }
                    if (FORM_SetFocusedAnnot(_form, annot) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo activar el campo.");
                    if (FORM_SetIndexSelected(_form, page, request.OptionIndex, 1) == 0)
                    {
                        throw new EngineException(WorkerErrorCode.PageError, "No se pudo elegir la opción.");
                    }
                    break;
                default:
                    throw new EngineException(WorkerErrorCode.InvalidRequest, "Esa acción no corresponde al tipo de campo.");
            }
        }
        finally
        {
            FORM_ForceToKillFocus(_form);
            if (annot != IntPtr.Zero) FPDFPage_CloseAnnot(annot);
            FORM_OnBeforeClosePage(page, _form);
            FPDF_ClosePage(page);
        }
    }
}
