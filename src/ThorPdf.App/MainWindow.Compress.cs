using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>Comprimir: se elige cuánto, se mide de verdad, se compara y solo entonces se guarda una copia. Guardar nunca comprime por su cuenta.</summary>
public partial class MainWindow
{
    /// <summary>Elige cuánto comprimir (las pruebas lo reemplazan).</summary>
    internal Func<DocumentViewModel, CompressChoice?>? AskCompress { get; set; }

    /// <summary>Muestra la comparación y dice si se guarda (las pruebas lo reemplazan).</summary>
    internal Func<CompareWindow, bool>? ReviewCompressed { get; set; }

    /// <summary>Recibe el aviso de que no hay nada que guardar (solo en las pruebas).</summary>
    internal Action<string>? NothingToSave { get; set; }

    private async void Compress_Click(object sender, RoutedEventArgs e) => await CompressAsync();

    internal async Task CompressAsync()
    {
        if (OrganizableDocument() is not { } doc || !await ReadyToSaveAsync(doc) || doc.Client is not { } client) return;
        if (!await AcceptPlainResultAsync(doc, this, AllPages(doc))) return;
        var choice = AskCompress is { } ask ? ask(doc) : CompressDialog.Ask(this, doc.Title, doc.FileSize, r => client.EstimateCompressionAsync(r, CancellationToken.None));
        if (choice is null) return;

        _organizing = true;
        using var cancel = _cancelWork = new CancellationTokenSource();
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            var (result, fits) = await RunCompressionAsync(client, choice, cancel.Token);
            Mouse.OverrideCursor = null;
            _cancelWork = null; // desde aquí Esc es de las ventanas

            long before = doc.FileSize, after = result.Pdf.Length;
            string sizes = $"{FormatSize(before)} → {FormatSize(after)}";
            string notes = result.PagesReverted > 0 ? L.F($"\n{result.PagesReverted} páginas se dejaron como estaban porque su aspecto cambiaba.") : "";
            string? problem = fits
                ? null
                : L.F($"No se pudo llegar a {FormatSize(choice.MaxBytes)} sin bajar más la calidad ni convertir páginas en fotos. Lo más pequeño que se logró pesa {FormatSize(after)} ({after:N0} bytes).");
            if (after >= before * 0.97)
            {
                StatusText.Text = L.F($"No se logró reducir el tamaño ({sizes}).");
                string text = (problem is null ? "" : problem + "\n\n") +
                    L.F($"Este documento no se puede reducir de forma útil ({sizes}). Suele pasar cuando casi todo es texto o sus imágenes ya están comprimidas.{notes}\n\nNo se guardó nada.");
                if (NothingToSave is { } nothing) nothing(text);
                else MessageBox.Show(this, text, L.T("Comprimir PDF"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            int percent = (int)Math.Round(100.0 * (before - after) / before);
            if (!await ReviewAsync(doc, client, result, L.F($"Tamaño: {sizes} (−{percent} %).\n{result.ImagesRecompressed} imágenes recomprimidas.{notes}"), problem))
            {
                StatusText.Text = L.T("Compresión descartada. No se guardó nada.");
                return;
            }
            if (AskTarget(doc, L.T(" - comprimido"), L.T("Guardar el PDF comprimido como")) is not { } target) return;
            await WriteAtomicAsync(target, result.Pdf, client, doc);
            StatusText.Text = L.F($"PDF comprimido guardado: {target} ({sizes}).");
            OfferToOpen(target);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = L.T("Compresión cancelada. No se guardó nada.");
        }
        catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.AssemblyNotAllowed)
        {
            Mouse.OverrideCursor = null;
            ShowAssemblyRestricted(this, doc.Title);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Mouse.OverrideCursor = null;
            StatusText.Text = L.T("No se pudo comprimir.");
            ErrorDialog.Show(this, L.T("No se pudo comprimir el documento."), ex);
        }
        finally
        {
            Mouse.OverrideCursor = null;
            _cancelWork = null;
            _organizing = false;
        }
    }

    /// <summary>Con valores fijos, una vez; con un tamaño máximo, hasta tres intentos. Esc se atiende al terminar el intento en curso.</summary>
    private async Task<(CompressResult Result, bool Fits)> RunCompressionAsync(RenderClient client, CompressChoice choice, CancellationToken cancel)
    {
        int attempt = 0;
        if (choice.MaxBytes == 0) return (await RunAsync(choice.Request), true);
        var found = await CompressPlan.FitAsync(choice.MaxBytes, choice.Lowest, RunAsync, r => r.Pdf.Length);
        return (found.Best, found.Fits);

        async Task<CompressResult> RunAsync(CompressRequest request)
        {
            cancel.ThrowIfCancellationRequested();
            attempt++;
            StatusText.Text = choice.MaxBytes == 0
                ? L.T("Comprimiendo… Con documentos grandes puede tardar. (Esc para cancelar)")
                : L.F($"Comprimiendo: intento {attempt} de {CompressPlan.MaxAttempts} como máximo… (Esc para cancelar)");
            var result = await client.CompressAsync(request, CancellationToken.None);
            cancel.ThrowIfCancellationRequested();
            return result;
        }
    }

    /// <summary>Muestra la página donde más se nota el cambio, antes y después. El resultado se carga en el mismo motor, aparte del documento.</summary>
    private async Task<bool> ReviewAsync(DocumentViewModel doc, RenderClient client, CompressResult result, string summary, string? problem)
    {
        SourceInfo? loaded = null;
        try
        {
            loaded = await client.LoadSourceAsync(result.Pdf, null, CancellationToken.None);
        }
        catch (EngineErrorException)
        {
            // Sin memoria para tenerlo dos veces, por ejemplo: se puede guardar igual, y se dice que no hay comparación.
        }
        try
        {
            var window = new CompareWindow(summary, problem, doc.PageCount, Math.Max(0, result.Page), i => new Size(doc.Pages[i].WidthPt * 96 / 72, doc.Pages[i].HeightPt * 96 / 72),
                loaded is { } source ? DrawAsync : null) { Owner = this };
            return ReviewCompressed is { } review ? review(window) : window.ShowDialog() == true;

            async Task<ImageSource> DrawAsync(bool after, int index, double scale)
            {
                var page = doc.Pages[index];
                double w = page.WidthPt * 96 / 72 * scale, h = page.HeightPt * 96 / 72 * scale;
                double limit = Math.Min(1, Math.Min(Limits.MaxBitmapDimension / Math.Max(w, h), Math.Sqrt(Limits.MaxBitmapPixels / (w * h))));
                var request = new RenderPageRequest(index, Math.Max(1, (int)(w * limit)), Math.Max(1, (int)(h * limit)), 0);
                var bitmap = after
                    ? await client.RenderSourcePageAsync(new SourceRenderRequest(loaded!.SourceId, request), CancellationToken.None)
                    : await client.RenderAsync(request, CancellationToken.None);
                return BitmapFactory.Create(bitmap, 96, 96);
            }
        }
        finally
        {
            if (loaded is not null) await client.ReleaseSourcesAsync(CancellationToken.None);
        }
    }
}
