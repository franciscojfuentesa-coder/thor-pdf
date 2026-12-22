using System.IO;
using System.Windows;
using System.Windows.Controls;
using ThorPdf.App.Engine;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>Opciones del OCR y avance página a página, con cancelación.</summary>
public sealed class OcrWindow : Window
{
    private readonly ComboBox _language = new() { Width = 220 };
    private readonly RadioButton _onlyScanned = new() { Content = L.T("Solo las páginas sin texto (escaneadas o fotos)"), IsChecked = true, GroupName = "pages" };
    private readonly RadioButton _all = new() { Content = L.T("Todas las páginas"), GroupName = "pages" };
    private readonly ProgressBar _progress = new() { Height = 16, Width = 420, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _start = new() { Content = L.T("Reconocer texto"), IsDefault = true, MinWidth = 130, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _cancel = new() { Content = L.T("Cancelar"), IsCancel = true, MinWidth = 88 };
    private readonly Func<Task<byte[]?>> _getDocument;
    private readonly Func<byte[], Task> _save;
    private readonly int _pageCount;
    private CancellationTokenSource? _cts;

    public OcrWindow(string title, int pageCount, Func<Task<byte[]?>> getDocument, Func<byte[], Task> save)
    {
        _pageCount = pageCount;
        _getDocument = getDocument;
        _save = save;
        Title = L.T("Reconocer texto (OCR)");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        _language.Items.Add(L.T("Español e inglés"));
        _language.Items.Add(L.T("Español"));
        _language.Items.Add(L.T("Inglés"));
        _language.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetName(_language, L.T("Idioma del documento"));
        _start.Click += async (_, _) => await RunAsync();
        _cancel.Click += (_, _) =>
        {
            if (_cts is { } cts) { cts.Cancel(); _status.Text = L.T("Cancelando al terminar la página actual…"); }
            else Close();
        };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = L.F($"«{title}» · {pageCount} páginas"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children = { new TextBlock { Text = L.T("Idioma:"), Width = 70, VerticalAlignment = VerticalAlignment.Center }, _language },
                },
                new TextBlock { Text = L.T("Páginas:"), Margin = new Thickness(0, 12, 0, 4) },
                _onlyScanned,
                _all,
                new TextBlock
                {
                    Text = L.T("El aspecto de las páginas no cambia: se agrega el texto reconocido, invisible, sobre cada palabra, para poder " +
                           "buscar, seleccionar y copiar. Se agrega al documento abierto y se guarda al pulsar Guardar (un PDF con contraseña, como copia nueva). Tarda unos segundos por página y todo ocurre en el " +
                           "motor aislado, sin conexión. Revise el texto: el OCR puede equivocarse con escaneos de mala calidad."),
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Opacity = 0.75, FontSize = 12, Margin = new Thickness(0, 12, 0, 0),
                },
                _progress,
                _status,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0),
                    Children = { _start, _cancel },
                },
            },
        };
        Closing += (_, e) =>
        {
            if (_cts is not null) { e.Cancel = true; _cts.Cancel(); }
        };
    }

    private string Languages => _language.SelectedIndex switch { 1 => "spa", 2 => "eng", _ => "spa+eng" };

    private async Task RunAsync()
    {
        _start.IsEnabled = false;
        _language.IsEnabled = _onlyScanned.IsEnabled = _all.IsEnabled = false;
        _progress.Visibility = Visibility.Visible;
        _progress.Maximum = _pageCount;
        _progress.Value = 0;
        _cts = new CancellationTokenSource();
        bool finished = false;
        try
        {
            _status.Text = L.T("Preparando el documento…");
            byte[]? pdf = await _getDocument();
            if (pdf is null) return;
            await using var client = await RenderClient.StartAsync(probeDirectory: null, CancellationToken.None);
            await client.OpenAsync(pdf, null, CancellationToken.None);
            int recognized = 0, skipped = 0, words = 0;
            for (int i = 0; i < _pageCount; i++)
            {
                if (_cts.IsCancellationRequested) break;
                _status.Text = L.F($"Reconociendo la página {i + 1} de {_pageCount}…");
                var result = await client.OcrPageAsync(new OcrPageRequest(i, Languages, _onlyScanned.IsChecked == true), CancellationToken.None);
                if (result.Skipped) skipped++;
                else { recognized++; words += result.Words; }
                _progress.Value = i + 1;
            }
            if (_cts.IsCancellationRequested)
            {
                _status.Text = L.T("OCR cancelado; no se guardó nada.");
                return;
            }
            if (recognized == 0 || words == 0)
            {
                _status.Text = skipped == _pageCount
                    ? L.T("Todas las páginas ya tienen texto; no hizo falta reconocer nada. Use «Todas las páginas» para forzarlo.")
                    : L.T("No se reconoció texto en las páginas procesadas.");
                MessageBox.Show(this, _status.Text, Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _status.Text = L.F($"Texto reconocido: {words} palabras en {recognized} página(s)") + (skipped > 0 ? L.F($" ({skipped} ya tenían texto).") : ".");
            byte[] result2 = await client.SaveWithChangesAsync(CancellationToken.None);
            finished = true;
            _cts = null;
            await _save(result2);
            Close();
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            _status.Text = L.T("No se pudo completar el OCR.");
            ErrorDialog.Show(this, L.T("No se pudo completar el OCR."), ex);
        }
        finally
        {
            _cts = null;
            if (!finished)
            {
                _start.IsEnabled = true;
                _language.IsEnabled = _onlyScanned.IsEnabled = _all.IsEnabled = true;
            }
        }
    }
}
