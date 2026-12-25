using System.IO;
using System.Windows;
using System.Windows.Media;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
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

    /// <summary>Qué hacer si no se llegó al tamaño pedido (las pruebas lo reemplazan).</summary>
    internal Func<TargetMissedDialog, TargetMissed>? AskTargetMissed { get; set; }

    internal async Task CompressAsync()
    {
        if (OrganizableDocument() is not { } doc || !await ReadyToSaveAsync(doc) || doc.Client is not { } client) return;
        if (!await AcceptPlainResultAsync(doc, this, AllPages(doc))) return;
        CompressChoice? choice = null;
        do
        {
            choice = AskCompress is { } ask ? ask(doc) : CompressDialog.Ask(this, doc.Title, doc.FileSize, r => client.EstimateCompressionAsync(r, CancellationToken.None), choice);
        }
        while (choice is not null && await CompressOnceAsync(doc, client, choice));
    }

    /// <returns>True si la persona prefirió volver a elegir los valores.</returns>
    private async Task<bool> CompressOnceAsync(DocumentViewModel doc, RenderClient client, CompressChoice choice)
    {
        _organizing = true;
        try
        {
            var result = await WorkAsync(L.T("Comprimir PDF"), L.T("preparando…"), (show, ct) => client.CompressAsync(choice.Wanted, ct, p =>
            {
                switch (p.Phase)
                {
                    case CompressPhase.Reading:
                        show.Say(L.F($"leyendo la página {p.Done} de {p.Total}"), p.Done, p.Total, last: false);
                        break;
                    case CompressPhase.Images:
                        show.Say(L.F($"imagen {p.Done} de {p.Total}"), p.Done, p.Total, last: false);
                        break;
                    default:
                        show.Say(L.F($"comparando el aspecto de la página {p.Done} de {p.Total}"), p.Done, p.Total, last: false);
                        break;
                }
            }), inMemory: true);

            long before = doc.FileSize, after = result.Pdf.Length;
            string sizes = $"{FormatSize(before)} → {FormatSize(after)}";
            string notes = result.PagesReverted > 0 ? L.F($"\n{result.PagesReverted} páginas conservan alguna imagen como estaba porque se notaba el cambio.") : "";
            bool useful = after < before * 0.97;
            if (choice.MaxBytes > 0 && after > choice.MaxBytes)
            {
                var missed = new TargetMissedDialog(choice.MaxBytes, before, after, useful) { Owner = this };
                var answer = AskTargetMissed is { } decide ? decide(missed) : missed.Ask();
                if (answer != TargetMissed.Save)
                {
                    StatusText.Text = L.T("No se alcanzó el tamaño pedido. No se guardó nada.");
                    return answer == TargetMissed.Adjust;
                }
            }
            else if (!useful)
            {
                StatusText.Text = L.F($"No se logró reducir el tamaño ({sizes}).");
                string text = L.F($"Este documento no se puede reducir de forma útil ({sizes}). Suele pasar cuando casi todo es texto o sus imágenes ya están comprimidas.{notes}\n\nNo se guardó nada.");
                if (NothingToSave is { } nothing) nothing(text);
                else MessageBox.Show(this, text, L.T("Comprimir PDF"), MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }

            int percent = (int)Math.Round(100.0 * (before - after) / before);
            if (!await ReviewAsync(doc, client, result, L.F($"Tamaño: {sizes} (−{percent} %).\n{result.ImagesRecompressed} imágenes recomprimidas.{notes}")))
            {
                StatusText.Text = L.T("Compresión descartada. No se guardó nada.");
                return false;
            }
            if (AskTarget(doc, L.T(" - comprimido"), L.T("Guardar el PDF comprimido como")) is not { } target) return false;
            await WriteAtomicAsync(target, result.Pdf, client, doc);
            ShowDone(L.F($"PDF comprimido guardado: {target} ({sizes})."));
            OfferToOpen(target);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = L.T("Compresión cancelada. No se guardó nada.");
        }
        catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.AssemblyNotAllowed)
        {
            ShowAssemblyRestricted(this, doc.Title);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            StatusText.Text = L.T("No se pudo comprimir.");
            ErrorDialog.Show(this, L.T("No se pudo comprimir el documento."), ex);
        }
        finally
        {
            _organizing = false;
        }
        return false;
    }

    /// <summary>Muestra la página donde más se nota el cambio, antes y después. El resultado se carga en el mismo motor, aparte del documento.</summary>
    private async Task<bool> ReviewAsync(DocumentViewModel doc, RenderClient client, CompressResult result, string summary)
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
            var window = new CompareWindow(summary, doc.PageCount, Math.Max(0, result.Page), i => new Size(doc.Pages[i].WidthPt * 96 / 72, doc.Pages[i].HeightPt * 96 / 72),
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
