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
    private PageViewModel? _reviewPage;
    private readonly System.Collections.ObjectModel.ObservableCollection<FieldProposalItem> _proposals = [];
    private bool _signedFormWarned;

    private bool InFormReview => _reviewDoc is not null;

    private async void IdentifyForms_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { IsLoaded: true, Client: { } client } doc || _organizing) return;
        if (InFormReview) { StatusText.Text = "Ya está revisando campos: créelos o cancele primero."; return; }
        if (doc.FormKind == FormKind.Xfa)
        {
            ShowError("Este documento tiene un formulario dinámico (XFA): THOR no puede agregarle campos.");
            return;
        }
        if (doc.IsEncrypted)
        {
            ShowError("El documento está protegido. Quite primero la protección (Proteger → Quitar contraseña) para crear campos.");
            return;
        }
        if (!doc.CanAnnotate)
        {
            ShowError("El autor de este PDF no permite modificar sus formularios ni comentarios.");
            return;
        }
        if (doc.Rotation % 4 != 0)
        {
            ShowError("Para identificar campos, vuelva la vista a su posición normal (Inicio → Girar → vista de todas las páginas).");
            return;
        }
        if (doc.IsSigned && !_signedFormWarned)
        {
            if (MessageBox.Show(this, "Este documento tiene firma digital. Si crea campos y guarda, la firma dejará de ser válida.\n\n¿Continuar?",
                    "Identificar formularios", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }
            _signedFormWarned = true;
        }

        int pageIndex = Math.Clamp(doc.CurrentPage, 1, doc.PageCount) - 1;
        var page = doc.Pages[pageIndex];
        StatusText.Text = $"Buscando recuadros, casillas y círculos en la página {pageIndex + 1}…";
        FormFieldProposal[] found;
        try
        {
            found = await client.DetectFormFieldsAsync(pageIndex, CancellationToken.None);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            ErrorDialog.Show(this, "No se pudieron identificar los campos.", ex);
            return;
        }
        if (Current != doc || !doc.IsLoaded) return;

        _reviewDoc = doc;
        _reviewPage = page;
        _proposals.Clear();
        page.FieldProposals.Clear();
        foreach (var p in found) AddProposal(new FieldProposalItem(p, pageIndex));
        ProposalList.ItemsSource = _proposals;
        FormReviewBar.Visibility = Visibility.Visible;
        FormReviewPanel.Visibility = Visibility.Visible;
        GoToPage(pageIndex + 1);
        UpdateReviewTexts();
        if (_proposals.Count > 0) ProposalList.SelectedIndex = 0;
        StatusText.Text = _proposals.Count > 0
            ? "Revise los campos: nada cambia en el documento hasta pulsar «Crear campos». Esc para cancelar."
            : "No se identificaron campos. Use «Dibujar campo» para agregarlos a mano, o Cancelar.";
    }

    private void AddProposal(FieldProposalItem item)
    {
        _proposals.Add(item);
        _reviewPage?.FieldProposals.Add(item);
        if (_reviewPage is { } page) item.Layout(page.DisplayWidth, page.DisplayHeight);
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(FieldProposalItem.Included)) UpdateReviewTexts();
        };
    }

    private void UpdateReviewTexts()
    {
        int included = _proposals.Count(p => p.Included);
        int pageNumber = (_reviewPage?.Index ?? 0) + 1;
        FormReviewText.Text = _proposals.Count == 0
            ? $"No se identificaron campos en la página {pageNumber}. Puede dibujarlos con «Dibujar campo»."
            : $"THOR identificó {_proposals.Count} campo(s) en la página {pageNumber}. Revíselos: puede cambiar el nombre y el tipo, " +
              "quitar los que sobren o dibujar uno que falte.";
        FormReviewCount.Text = $"{included} de {_proposals.Count}";
        CreateFieldsButton.Content = included == 1 ? "Crear 1 campo" : $"Crear {included} campos";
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
        StatusText.Text = $"Campo «{item.Name}» (página {item.PageIndex + 1}).";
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
        _reviewPage?.FieldProposals.Remove(item);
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
        if (_reviewPage is null || page != _reviewPage)
        {
            StatusText.Text = $"Dibuje el campo en la página {(_reviewPage?.Index ?? 0) + 1}, la que se está revisando.";
            return;
        }
        float x = (float)Math.Clamp(Math.Min(u1, u2), 0, 1), y = (float)Math.Clamp(Math.Min(v1, v2), 0, 1);
        float w = (float)Math.Min(Math.Abs(u2 - u1), 1 - x), h = (float)Math.Min(Math.Abs(v2 - v1), 1 - y);
        double wPt = w * page.WidthPt, hPt = h * page.HeightPt;
        if (wPt < 4 || hPt < 4)
        {
            StatusText.Text = "El recuadro es muy pequeño: arrástrelo un poco más grande.";
            return;
        }
        // Un cuadrado pequeño es una casilla; lo demás, un campo de texto.
        var kind = wPt <= 30 && hPt <= 30 && wPt / hPt is > 0.7 and < 1.4 ? FormFieldKind.CheckBox : FormFieldKind.Text;
        int number = _proposals.Count + 1;
        var item = new FieldProposalItem(new FormFieldProposal(kind, x, y, w, h, kind == FormFieldKind.CheckBox ? $"Casilla {number}" : $"Campo {number}"), page.Index);
        AddProposal(item);
        ProposalList.SelectedItem = item;
        ProposalList.ScrollIntoView(item);
        UpdateReviewTexts();
        FieldNameBox.Focus();
        FieldNameBox.SelectAll();
        StatusText.Text = "Campo agregado: escriba su nombre. Puede dibujar otro o pulsar «Crear campos».";
    }

    private void CancelFormReview_Click(object sender, RoutedEventArgs e)
    {
        ExitFormReview();
        StatusText.Text = "Identificar formularios cancelado: el documento no cambió.";
    }

    private void ExitFormReview()
    {
        if (_tool == AnnotTool.FormField) SetTool(AnnotTool.None);
        _reviewPage?.FieldProposals.Clear();
        _proposals.Clear();
        _reviewDoc = null;
        _reviewPage = null;
        FieldEditor.DataContext = null;
        FormReviewBar.Visibility = Visibility.Collapsed;
        FormReviewPanel.Visibility = Visibility.Collapsed;
    }

    private async void CreateFields_Click(object sender, RoutedEventArgs e)
    {
        if (_reviewDoc is not { Client: { } client } doc || _reviewPage is not { } page) return;
        var fields = _proposals.Where(p => p.Included).Select(p => p.ToProposal()).ToArray();
        if (fields.Length == 0) return;
        CreateFieldsButton.IsEnabled = false;
        StatusText.Text = $"Creando {fields.Length} campo(s)…";
        try
        {
            byte[] pdf = await client.AddFormFieldsAsync(new AddFormFieldsRequest(page.Index, fields), CancellationToken.None);
            int pageNumber = page.Index + 1;
            ExitFormReview();
            await doc.ReplaceContentAsync(pdf);
            if (Current == doc)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    if (doc.Mode == ViewMode.Continuous) FitWidth(doc); else FitWhole(doc);
                    GoToPage(pageNumber);
                }, System.Windows.Threading.DispatcherPriority.Loaded);
                UpdateToolbar();
            }
            StatusText.Text = $"Se crearon {fields.Length} campo(s). Ya puede rellenarlos en la página o en el panel «Formulario»; " +
                              "quedan pendientes (•) hasta Guardar (Ctrl+S).";
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or TimeoutException)
        {
            CreateFieldsButton.IsEnabled = true;
            ErrorDialog.Show(this, "No se pudieron crear los campos.", ex);
        }
    }
}
