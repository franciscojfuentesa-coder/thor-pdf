using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Deshacer de Editar texto e Imágenes sin copiar el documento: la página que se edita queda abierta y de cada paso se
/// anota solo lo que cambió (qué objetos se agregaron, cuáles se quitaron y dónde estaban, y la posición anterior de
/// los que se movieron). Deshacer aplica lo contrario en esa página. Así cada paso ocupa casi nada, aunque el PDF pese
/// cientos de MB, y se pueden deshacer varios.
/// </summary>
internal sealed partial class PdfEngine
{
    private const int MaxEditSteps = 30;

    /// <summary>Páginas abiertas para editar (sus objetos son los que anota el historial).</summary>
    private readonly Dictionary<int, IntPtr> _editPages = [];
    private readonly LinkedList<EditStep> _editSteps = new();
    private EditStep? _step;

    private sealed class EditStep(int page)
    {
        public int Page { get; } = page;
        public List<(IntPtr Object, FS_MATRIX Matrix)> Matrices { get; } = [];
        public List<IntPtr> Inserted { get; } = [];
        public List<(IntPtr Object, uint Alpha)> Opacities { get; } = [];

        /// <summary>Objetos quitados (siguen vivos, son nuestros) y en qué posición estaban, en el orden en que se quitaron.</summary>
        public List<(IntPtr Object, int Index)> Removed { get; } = [];

        public bool IsEmpty => Matrices.Count == 0 && Opacities.Count == 0 && Inserted.Count == 0 && Removed.Count == 0;
    }

    /// <summary>Cuántos pasos se pueden deshacer.</summary>
    public int UndoDepth => _editSteps.Count;

    public bool CanUndoTextEdit => _editSteps.Count > 0;

    private IntPtr EditPage(int index)
    {
        if (_editPages.TryGetValue(index, out IntPtr page)) return page;
        page = FPDF_LoadPage(_document, index);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {index + 1}.");
        _editPages[index] = page;
        return page;
    }

    /// <summary>Para leer: la página abierta para editar si la hay (mismos objetos); si no, una que se cierra después.</summary>
    private (IntPtr Page, bool Owned) ReadPage(int index)
    {
        if (_editPages.TryGetValue(index, out IntPtr page)) return (page, false);
        page = FPDF_LoadPage(_document, index);
        if (page == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, $"No se pudo cargar la página {index + 1}.");
        return (page, true);
    }

    private void BeginStep(int pageIndex)
    {
        _step = new EditStep(pageIndex);
        _changedPages.Add(pageIndex);
    }

    private void TransformRecorded(IntPtr obj, double a, double b, double c, double d, double e, double f)
    {
        if (_step is { } step && !step.Matrices.Exists(m => m.Object == obj) && !step.Inserted.Contains(obj) &&
            FPDFPageObj_GetMatrix(obj, out var m) != 0)
        {
            step.Matrices.Add((obj, m));
        }
        FPDFPageObj_Transform(obj, a, b, c, d, e, f);
    }

    /// <summary>Pone un objeto en la página: al final (encima de todo) o en la posición indicada del orden de dibujo.</summary>
    private void InsertRecorded(IntPtr page, IntPtr obj, int index = -1)
    {
        if (index < 0 || index > FPDFPage_CountObjects(page) || FPDFPage_InsertObjectAtIndex(page, obj, (UIntPtr)index) == 0)
        {
            FPDFPage_InsertObject(page, obj);
        }
        _step?.Inserted.Add(obj);
    }

    /// <summary>
    /// Quita un objeto de la página; queda guardado (no se destruye) para poder devolverlo al deshacer. Devuelve la
    /// posición que tenía en el orden de dibujo.
    /// </summary>
    private int RemoveRecorded(IntPtr page, IntPtr obj)
    {
        int index = -1;
        int count = FPDFPage_CountObjects(page);
        for (int i = 0; i < count; i++)
        {
            if (FPDFPage_GetObject(page, i) == obj) { index = i; break; }
        }
        if (FPDFPage_RemoveObject(page, obj) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo quitar el objeto de la página.");
        if (_step is { } step) step.Removed.Add((obj, index));
        else FPDFPageObj_Destroy(obj);
        return index;
    }

    /// <summary>Escribe en la página lo que cambió el paso en curso.</summary>
    private void WriteStep(IntPtr page)
    {
        if (_step is { } step) RenewTransparency(step);
        if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo guardar el cambio en la página.");
    }

    private uint _strokeAlpha = 255;

    /// <summary>
    /// PDFium escribe una sola vez cada transparencia y la reutiliza, pero la borra al quitar el objeto que la usaba: el siguiente con la misma quedaba
    /// opaco. Con otra transparencia de contorno, que en estos objetos no se dibuja, la escribe de nuevo.
    /// </summary>
    private void RenewTransparency(EditStep step)
    {
        foreach (IntPtr obj in step.Matrices.Select(m => m.Object).Concat(step.Opacities.Select(o => o.Object)).Concat(step.Inserted).Concat(step.Removed.Select(r => r.Object)))
        {
            if (FPDFPageObj_HasTransparency(obj) == 0) continue;
            const int FillText = 0;
            bool noOutline = FPDFPageObj_GetType(obj) switch
            {
                FPDF_PAGEOBJ_IMAGE => true,
                FPDF_PAGEOBJ_TEXT => FPDFTextObj_GetTextRenderMode(obj) == FillText,
                FPDF_PAGEOBJ_PATH => FPDFPath_GetDrawMode(obj, out _, out int stroke) != 0 && stroke == 0,
                _ => false,
            };
            if (!noOutline) continue;
            _strokeAlpha = _strokeAlpha > 100 ? _strokeAlpha - 1 : 254;
            _ = FPDFPageObj_SetStrokeColor(obj, 0, 0, 0, _strokeAlpha);
        }
    }

    /// <summary>Cierra el paso: queda en el historial (si cambió algo). Devuelve cuántos se pueden deshacer.</summary>
    private int CommitStep()
    {
        if (_step is { IsEmpty: false } step)
        {
            _editSteps.AddLast(step);
            while (_editSteps.Count > MaxEditSteps)
            {
                DisposeStep(_editSteps.First!.Value);
                _editSteps.RemoveFirst();
            }
        }
        _step = null;
        return _editSteps.Count;
    }

    /// <summary>Si algo falló a mitad de un cambio, la página vuelve a como estaba.</summary>
    private void RollbackStep()
    {
        if (_step is not { } step) return;
        _step = null;
        try
        {
            Revert(step);
        }
        catch (EngineException)
        {
            // la página puede quedar a medias; el error original es el que se informa
        }
    }

    public DocumentInfo UndoTextEdit()
    {
        RequireDocument();
        if (_editSteps.Last is not { } last) throw new EngineException(WorkerErrorCode.InvalidRequest, "No hay cambios para deshacer.");
        _editSteps.RemoveLast();
        Revert(last.Value);
        return CurrentInfo();
    }

    private void Revert(EditStep step)
    {
        IntPtr page = EditPage(step.Page);
        foreach (var (obj, alpha) in step.Opacities) SetAlpha(obj, alpha);
        RenewTransparency(step);
        for (int i = step.Inserted.Count - 1; i >= 0; i--)
        {
            if (FPDFPage_RemoveObject(page, step.Inserted[i]) != 0) FPDFPageObj_Destroy(step.Inserted[i]);
        }
        step.Inserted.Clear();
        for (int i = step.Removed.Count - 1; i >= 0; i--)
        {
            var (obj, index) = step.Removed[i];
            int count = FPDFPage_CountObjects(page);
            if (index < 0 || index > count || FPDFPage_InsertObjectAtIndex(page, obj, (UIntPtr)index) == 0) FPDFPage_InsertObject(page, obj);
        }
        step.Removed.Clear(); // ahora son de la página
        foreach (var (obj, matrix) in step.Matrices)
        {
            _ = FPDFPageObj_SetMatrix(obj, matrix);
            FPDFPageObj_Transform(obj, 1, 0, 0, 1, 0, 0); // con las imágenes, PDFium no anota que cambiaron: volvía su recuadro, pero no ellas
        }
        step.Matrices.Clear();
        step.Opacities.Clear();
        if (FPDFPage_GenerateContent(page) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo deshacer el cambio en la página.");
    }

    private static void DisposeStep(EditStep step)
    {
        foreach (var (obj, _) in step.Removed) FPDFPageObj_Destroy(obj);
        step.Removed.Clear();
    }

    /// <summary>
    /// Olvida el historial y cierra las páginas abiertas para editar: al cerrar el documento o antes de un cambio que
    /// modifica las páginas por otro camino (OCR, ocultar, rotar…), con el que ya no correspondería.
    /// </summary>
    private void ResetEditJournal()
    {
        _step = null;
        foreach (var step in _editSteps) DisposeStep(step);
        _editSteps.Clear();
        foreach (var page in _editPages.Values) FPDF_ClosePage(page);
        _editPages.Clear();
    }
}
