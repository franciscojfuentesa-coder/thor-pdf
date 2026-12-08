using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ThorPdf.App.Engine;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App.ViewModels;

/// <summary>Un documento abierto en una pestaña, con su propio motor aislado.</summary>
public sealed class DocumentViewModel : ObservableObject, IAsyncDisposable
{
    public static readonly double[] ZoomSteps = [0.25, 0.33, 0.5, 0.67, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0, 4.0, 6.0, 8.0];
    public const double MinZoom = 0.1;
    public const double MaxZoom = 8.0;

    private readonly SemaphoreSlim _renderGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private RenderClient? _client;
    private double _zoom = 1.0;
    private int _currentPage = 1;
    private string _status = "Abriendo…";
    private string? _error;
    private bool _isLoaded;

    public DocumentViewModel(string filePath)
    {
        FilePath = filePath;
        Title = Path.GetFileName(filePath);
    }

    public string FilePath { get; }
    public string Title { get; }
    public ObservableCollection<PageViewModel> Pages { get; } = [];

    /// <summary>Factor de escala de píxeles físicos por DIP del monitor actual.</summary>
    public double DpiScale { get; set; } = 1.0;

    public int PageCount => Pages.Count;

    public bool IsLoaded { get => _isLoaded; private set => Set(ref _isLoaded, value); }

    public double Zoom
    {
        get => _zoom;
        private set
        {
            if (Set(ref _zoom, value)) OnPropertyChanged(nameof(ZoomText));
        }
    }

    public string ZoomText => $"{Math.Round(_zoom * 100)} %";

    public int CurrentPage { get => _currentPage; set => Set(ref _currentPage, Math.Clamp(value, 1, Math.Max(1, PageCount))); }

    public string Status { get => _status; set => Set(ref _status, value); }

    public string? Error
    {
        get => _error;
        set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); }
    }

    public bool HasError => _error is not null;

    public RenderClient? Client => _client;

    public void Load(RenderClient client, DocumentInfo info)
    {
        _client = client;
        Pages.Clear();
        for (int i = 0; i < info.PageCount; i++)
        {
            var p = new PageViewModel(i, info.PageCount, info.Pages[i].WidthPt, info.Pages[i].HeightPt);
            p.ApplyZoom(_zoom);
            Pages.Add(p);
        }
        OnPropertyChanged(nameof(PageCount));
        Status = $"{info.PageCount} páginas";
        IsLoaded = true;
    }

    public void SetZoom(double zoom)
    {
        zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        if (Math.Abs(zoom - _zoom) < 0.001) return;
        Zoom = zoom;
        foreach (var p in Pages)
        {
            p.ApplyZoom(zoom);
            if (p.IsRealized) RequestRender(p);
        }
    }

    public double NextZoomStep(bool larger)
    {
        // Enumerable.Reverse explícito: en C# 14 array.Reverse() se resuelve a la versión de Span, que no devuelve nada.
        IEnumerable<double> steps = larger ? ZoomSteps : Enumerable.Reverse(ZoomSteps);
        foreach (double step in steps)
        {
            if (larger ? step > _zoom + 0.001 : step < _zoom - 0.001) return step;
        }
        return _zoom;
    }

    /// <summary>Pide la imagen de una página si falta o si cambió el zoom. No bloquea la interfaz.</summary>
    public void RequestRender(PageViewModel page)
    {
        if (_client is null || page.IsRendering) return;
        if (page.Image is not null && Math.Abs(page.RenderedZoom - _zoom) < 0.001) return;
        _ = RenderLoopAsync(page);
    }

    private async Task RenderLoopAsync(PageViewModel page)
    {
        page.IsRendering = true;
        try
        {
            while (page.IsRealized && _client is not null && !_client.IsFaulted &&
                   (page.Image is null || Math.Abs(page.RenderedZoom - _zoom) >= 0.001))
            {
                await _renderGate.WaitAsync(_lifetime.Token);
                try
                {
                    // La comprobación se repite tras esperar el turno: la página pudo salir de pantalla.
                    if (!page.IsRealized || _client is not { IsFaulted: false } client) break;
                    double zoom = _zoom;
                    var (w, h) = PixelSize(page, zoom);
                    var bitmap = await client.RenderAsync(new RenderPageRequest(page.Index, w, h, 0), _lifetime.Token);
                    var source = BitmapSource.Create(bitmap.Width, bitmap.Height, 96 * DpiScale, 96 * DpiScale,
                        PixelFormats.Bgr32, null, bitmap.Pixels, bitmap.Width * 4);
                    source.Freeze();
                    page.Image = source;
                    page.RenderedZoom = zoom;
                    page.Error = null;
                }
                finally
                {
                    _renderGate.Release();
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // Documento cerrado mientras se dibujaba.
        }
        catch (EngineErrorException ex)
        {
            page.Error = ex.Message;
            page.RenderedZoom = _zoom;
        }
        catch (EngineFaultedException ex)
        {
            Error = ex.Message + " Cierre la pestaña y vuelva a abrir el documento.";
        }
        finally
        {
            page.IsRendering = false;
        }
    }

    /// <summary>Tamaño en píxeles físicos, reducido si excede los límites del motor.</summary>
    private (int Width, int Height) PixelSize(PageViewModel page, double zoom)
    {
        double w = page.WidthPt * 96.0 / 72.0 * zoom * DpiScale;
        double h = page.HeightPt * 96.0 / 72.0 * zoom * DpiScale;
        double scale = 1.0;
        scale = Math.Min(scale, Core.Limits.MaxBitmapDimension / Math.Max(w, h));
        scale = Math.Min(scale, Math.Sqrt(Core.Limits.MaxBitmapPixels / (w * h)));
        return (Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
    }

    public async ValueTask DisposeAsync()
    {
        await _lifetime.CancelAsync();
        if (_client is not null)
        {
            await _client.DisposeAsync();
            _client = null;
        }
        foreach (var p in Pages) p.Image = null;
        // _lifetime no se libera: tareas de render pendientes aún pueden consultar su token cancelado.
    }
}
