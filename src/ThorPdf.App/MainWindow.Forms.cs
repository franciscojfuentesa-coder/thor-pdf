using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>
/// Editar → Identificar formularios: THOR propone campos a partir de los cuadros, casillas y círculos dibujados en la
/// página; el usuario los revisa (nombre, tipo, obligatorio, incluir o no, dibujar los que falten) y, al confirmar,
/// se crean como un formulario estándar. El documento queda con un cambio pendiente (•) hasta Guardar.
/// </summary>
public partial class MainWindow
{
    private DocumentViewModel? _reviewDoc;
    private readonly SortedSet<int> _reviewedPages = [];
    private readonly System.Collections.ObjectModel.ObservableCollection<FieldProposalItem> _proposals = [];
    private bool _signedFormWarned;
    private bool _searching;
    private int _reviewSession;

    private bool InFormReview => _reviewDoc is not null;

    private async void IdentifyForms_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true, Client: { } client } doc || _organizing) return;
        if (InFormReview) { StatusText.Text = L.T("Ya está revisando campos: créelos o cancele primero."); return; }
        if (InTextEdit) { StatusText.Text = L.T("Termine primero la edición de texto (Terminar edición)."); return; }
        if (InImageEdit) EndImageEdit();
        if (doc.FormKind == FormKind.Xfa)
        {
            ShowError(L.T("Este documento tiene un formulario dinámico (XFA): THOR no puede agregarle campos."));
            return;
        }
        if (doc.IsEncrypted)
        {
            ShowError(L.T("El documento está protegido. Quite primero la protección (Proteger → Quitar contraseña) para crear campos."));
            return;
        }
        if (!doc.CanAnnotate)
        {
            ShowError(L.T("El autor de este PDF no permite modificar sus formularios ni comentarios."));
            return;
        }
        if (doc.Rotation % 4 != 0)
        {
            ShowError(L.T("Para identificar campos, vuelva la vista a su posición normal (Inicio → Girar → vista de todas las páginas)."));
            return;
        }
        if (doc.IsSigned && !_signedFormWarned)
        {
            if (MessageBox.Show(this, L.T("Este documento tiene firma digital. Si crea campos y guarda, la firma dejará de ser válida.\n\n¿Continuar?"),
                    L.T("Identificar formularios"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }
            _signedFormWarned = true;
        }

        int pageIndex = Math.Clamp(doc.CurrentPage, 1, doc.PageCount) - 1;
        StatusText.Text = L.F($"Buscando recuadros, casillas y círculos en la página {pageIndex + 1}…");
        FormFieldProposal[] found;
        try
        {
            found = await client.DetectFormFieldsAsync(pageIndex, CancellationToken.None);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            ErrorDialog.Show(this, L.T("No se pudieron identificar los campos."), ex);
            return;
        }
        if (Current != doc || !doc.IsLoaded) return;

        _reviewDoc = doc;
        _reviewSession++;
        _reviewedPages.Clear();
        _proposals.Clear();
        AddPageResults(pageIndex, found);
        ProposalList.ItemsSource = _proposals;
        FormReviewBar.Visibility = Visibility.Visible;
        FormReviewPanel.Visibility = Visibility.Visible;
        SearchAllPagesButton.Visibility = doc.PageCount > 1 ? Visibility.Visible : Visibility.Collapsed;
        SearchAllPagesButton.IsEnabled = true;
        GoToPage(pageIndex + 1);
        UpdateReviewTexts();
        if (_proposals.Count > 0) ProposalList.SelectedIndex = 0;
        StatusText.Text = _proposals.Count > 0
            ? L.T("Revise los campos: nada cambia en el documento hasta pulsar «Crear campos». Esc para cancelar.")
            : L.T("No se identificaron campos en esta página. Pruebe «Buscar en todas las páginas» o «Dibujar campo».");
    }

    /// <summary>Agrega los campos de una página; si un nombre ya está en otra página, le suma la página.</summary>
    private void AddPageResults(int pageIndex, FormFieldProposal[] found)
    {
        _reviewedPages.Add(pageIndex);
        var names = new HashSet<string>(_proposals.Where(p => p.Kind != FormFieldKind.Radio).Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
        var groups = new HashSet<string>(_proposals.Where(p => p.Kind == FormFieldKind.Radio).Select(p => p.Group), StringComparer.OrdinalIgnoreCase);
        foreach (var p in found)
        {
            var item = new FieldProposalItem(p, pageIndex);
            if (item.Kind == FormFieldKind.Radio ? groups.Contains(item.Group) : names.Contains(item.Name)) item.DistinguishByPage();
            AddProposal(item);
        }
    }

    /// <summary>Busca en las páginas que faltan, una por una (se puede cancelar).</summary>
    private async void SearchAllPages_Click(object sender, RoutedEventArgs e)
    {
        if (_reviewDoc is not { Client: { } client } doc || _searching) return;
        _searching = true;
        SearchAllPagesButton.IsEnabled = false;
        int session = _reviewSession;
        int before = _proposals.Count;
        try
        {
            for (int i = 0; i < doc.PageCount; i++)
            {
                if (_reviewedPages.Contains(i)) continue;
                if (session != _reviewSession || _reviewDoc != doc) return; // se canceló o se cerró
                FormReviewText.Text = L.F($"Buscando en la página {i + 1} de {doc.PageCount}… (Cancelar para detener)");
                var found = await client.DetectFormFieldsAsync(i, CancellationToken.None);
                if (session != _reviewSession || _reviewDoc != doc) return;
                AddPageResults(i, found);
                FormReviewCount.Text = L.F($"{_proposals.Count(p => p.Included)} de {_proposals.Count}");
            }
            int added = _proposals.Count - before;
            StatusText.Text = added > 0
                ? L.F($"Se agregaron {added} campo(s) de otras páginas. Doble clic en la lista para ir a cada uno.")
                : L.T("No se encontraron más campos en las otras páginas.");
            if (ProposalList.SelectedItem is null && _proposals.Count > 0) ProposalList.SelectedIndex = 0;
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            ErrorDialog.Show(this, L.T("No se pudo terminar la búsqueda en todas las páginas."), ex);
        }
        finally
        {
            _searching = false;
            if (session == _reviewSession && InFormReview)
            {
                SearchAllPagesButton.IsEnabled = _reviewedPages.Count < doc.PageCount;
                UpdateReviewTexts();
            }
        }
    }

    private PageViewModel? PageOf(FieldProposalItem item) =>
        _reviewDoc is { } doc && item.PageIndex >= 0 && item.PageIndex < doc.Pages.Count ? doc.Pages[item.PageIndex] : null;

    private void AddProposal(FieldProposalItem item)
    {
        _proposals.Add(item);
        if (PageOf(item) is { } page)
        {
            page.FieldProposals.Add(item);
            item.Layout(page.DisplayWidth, page.DisplayHeight);
        }
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(FieldProposalItem.Included)) UpdateReviewTexts();
        };
    }

    private void UpdateReviewTexts()
    {
        if (_searching) return;
        int included = _proposals.Count(p => p.Included);
        int pages = _proposals.Select(p => p.PageIndex).Distinct().Count();
        string where = _reviewedPages.Count == 1 ? L.F($"la página {_reviewedPages.Min + 1}") : L.F($"{_reviewedPages.Count} páginas");
        FormReviewText.Text = _proposals.Count == 0
            ? L.F($"No se identificaron campos en {where}. Puede dibujarlos con «Dibujar campo».")
            : L.F($"THOR identificó {_proposals.Count} campo(s){(pages > 1 ? L.F($" en {pages} páginas") : L.F($" en la página {_proposals[0].PageIndex + 1}"))}. " +
              $"Revíselos: puede cambiar el nombre y el tipo, quitar los que sobren o dibujar uno que falte.");
        FormReviewCount.Text = L.F($"{included} de {_proposals.Count}");
        CreateFieldsButton.Content = included == 1 ? L.T("Crear 1 campo") : L.F($"Crear {included} campos");
        CreateFieldsButton.IsEnabled = included > 0;
        FieldEditor.Visibility = ProposalList.SelectedItem is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ProposalList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (var p in _proposals) p.IsSelected = ReferenceEquals(p, ProposalList.SelectedItem);
        FieldEditor.DataContext = ProposalList.SelectedItem;
        FieldEditor.Visibility = ProposalList.SelectedItem is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Doble clic en la lista: lleva la vista al campo en la página.</summary>
    private void ProposalList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not FieldProposalItem item) return;
        if (e.OriginalSource is System.Windows.Controls.Primitives.ToggleButton) return; // doble clic en la casilla «incluir»
        GoToPage(item.PageIndex + 1, Math.Max(0, item.Y - 0.08));
        item.IsSelected = true;
        StatusText.Text = L.F($"Campo «{item.Name}» (página {item.PageIndex + 1}).");
    }

    private void FieldProposal_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not FieldProposalItem item) return;
        e.Handled = true; // no empieza una selección de texto
        ProposalList.SelectedItem = item;
        ProposalList.ScrollIntoView(item);
        if (e.ClickCount == 2)
        {
            FieldNameBox.Focus();
            FieldNameBox.SelectAll();
        }
    }

    private void RemoveProposal_Click(object sender, RoutedEventArgs e)
    {
        if (ProposalList.SelectedItem is not FieldProposalItem item) return;
        int index = _proposals.IndexOf(item);
        _proposals.Remove(item);
        PageOf(item)?.FieldProposals.Remove(item);
        if (_proposals.Count > 0) ProposalList.SelectedIndex = Math.Min(index, _proposals.Count - 1);
        UpdateReviewTexts();
    }

    private void DrawField_Click(object sender, RoutedEventArgs e)
    {
        if (!InFormReview) return;
        SetTool(_tool == AnnotTool.FormField ? AnnotTool.None : AnnotTool.FormField);
    }

    /// <summary>Recuadro dibujado por el usuario durante la revisión (coordenadas relativas 0..1 de la página).</summary>
    private void AddDrawnField(PageViewModel page, double u1, double v1, double u2, double v2)
    {
        if (_reviewDoc is null || page.Owner != _reviewDoc) return;
        float x = (float)Math.Clamp(Math.Min(u1, u2), 0, 1), y = (float)Math.Clamp(Math.Min(v1, v2), 0, 1);
        float w = (float)Math.Min(Math.Abs(u2 - u1), 1 - x), h = (float)Math.Min(Math.Abs(v2 - v1), 1 - y);
        double wPt = w * page.WidthPt, hPt = h * page.HeightPt;
        if (wPt < 4 || hPt < 4)
        {
            StatusText.Text = L.T("El recuadro es muy pequeño: arrástrelo un poco más grande.");
            return;
        }
        // Un cuadrado pequeño es una casilla; lo demás, un campo de texto.
        var kind = wPt <= 30 && hPt <= 30 && wPt / hPt is > 0.7 and < 1.4 ? FormFieldKind.CheckBox : FormFieldKind.Text;
        int number = _proposals.Count + 1;
        var item = new FieldProposalItem(new FormFieldProposal(kind, x, y, w, h, kind == FormFieldKind.CheckBox ? L.F($"Casilla {number}") : L.F($"Campo {number}")), page.Index);
        AddProposal(item);
        ProposalList.SelectedItem = item;
        ProposalList.ScrollIntoView(item);
        UpdateReviewTexts();
        FieldNameBox.Focus();
        FieldNameBox.SelectAll();
        StatusText.Text = L.T("Campo agregado: escriba su nombre. Puede dibujar otro o pulsar «Crear campos».");
    }

    private void CancelFormReview_Click(object sender, RoutedEventArgs e)
    {
        ExitFormReview();
        StatusText.Text = L.T("Identificar formularios cancelado: el documento no cambió.");
    }

    private void ExitFormReview()
    {
        if (_tool == AnnotTool.FormField) SetTool(AnnotTool.None);
        foreach (var p in _proposals) PageOf(p)?.FieldProposals.Remove(p);
        _proposals.Clear();
        _reviewedPages.Clear();
        _reviewSession++;
        _reviewDoc = null;
        FieldEditor.DataContext = null;
        FormReviewBar.Visibility = Visibility.Collapsed;
        FormReviewPanel.Visibility = Visibility.Collapsed;
    }

    private async void CreateFields_Click(object sender, RoutedEventArgs e)
    {
        if (_reviewDoc is not { Client: { } client } doc || _searching) return;
        var fields = _proposals.Where(p => p.Included).Select(p => p.ToProposal()).ToArray();
        if (fields.Length == 0) return;
        int pageNumber = fields.Min(f => f.Page) + 1;
        CreateFieldsButton.IsEnabled = false;
        StatusText.Text = L.F($"Creando {fields.Length} campo(s)…");
        try
        {
            byte[] pdf = await client.AddFormFieldsAsync(new AddFormFieldsRequest(fields), CancellationToken.None);
            ExitFormReview();
            await doc.ReplaceContentAsync(pdf);
            ReloadEditMarks(doc);
            if (Current == doc)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (doc.Mode == ViewMode.Continuous) FitWidth(doc); else FitWhole(doc);
                    GoToPage(pageNumber);
                }, System.Windows.Threading.DispatcherPriority.Loaded);
                UpdateToolbar();
            }
            StatusText.Text = L.F($"Se crearon {fields.Length} campo(s). Ya puede rellenarlos en la página o en el panel «Formulario»; " +
                              $"quedan pendientes (•) hasta Guardar (Ctrl+S).");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            CreateFieldsButton.IsEnabled = true;
            ErrorDialog.Show(this, L.T("No se pudieron crear los campos."), ex);
        }
    }
}
