using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Conversion;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>Formatos de la conversión integrada (sin Microsoft Office).</summary>
public enum BuiltInFormat
{
    Excel,
    Word,
    PowerPoint,
    Text,
}

/// <summary>
/// Conversión integrada de PDF a Word, Excel, PowerPoint y texto. Todo ocurre en este equipo y sin Office: el motor aislado entrega lo que se ve en cada página y aquí solo se arma el
/// archivo, que se escribe entero o no se escribe. Los archivos no llevan macros, fórmulas ni metadatos.
/// </summary>
public partial class MainWindow
{
    /// <summary>Las pruebas reciben aquí el aviso final, que de otro modo esperaría una respuesta.</summary>
    internal Action<string>? Converted { get; set; }

    /// <summary>
    /// Si el autor permite llevarse el contenido; si no, lo explica. Lo mira cada conversión y no solo el botón: también se llega desde «Guardar como».
    /// </summary>
    private bool MayConvert(DocumentViewModel doc)
    {
        if (doc.CanCopy) return true;
        string why = L.T("El autor de este PDF no permite copiar su contenido, así que no se puede convertir a otro formato.\n\nSi tiene la contraseña de permisos, guarde una copia sin protección (Proteger → Quitar contraseña) y convierta esa copia.");
        StatusText.Text = L.T("No se convirtió: el autor de este PDF no permite copiar su contenido.");
        if (Converted is { } told) told(why);
        else MessageBox.Show(this, why, doc.Title, MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    private async void ExportExcel_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { IsLoaded: true } doc && !_organizing && MayConvert(doc) && SheetModeDialog.Ask(this) is not null) await AskAndConvertAsync(BuiltInFormat.Excel);
    }

    private async void ExportPowerPoint_Click(object sender, RoutedEventArgs e) => await AskAndConvertAsync(BuiltInFormat.PowerPoint);

    private async Task AskAndConvertAsync(BuiltInFormat format)
    {
        if (Current is not { IsLoaded: true } doc || _organizing || !MayConvert(doc) || !await ReadyToSaveAsync(doc) || doc.Client is not { } client) return;
        var (title, filter, ext) = format switch
        {
            BuiltInFormat.Excel => (L.T("Exportar a Excel"), L.T("Libro de Excel (*.xlsx)|*.xlsx"), ".xlsx"),
            BuiltInFormat.PowerPoint => (L.T("Exportar a PowerPoint"), L.T("Presentación de PowerPoint (*.pptx)|*.pptx"), ".pptx"),
            BuiltInFormat.Text => (L.T("Exportar texto"), L.T("Texto (*.txt)|*.txt"), ".txt"),
            _ => (L.T("Exportar a Word"), L.T("Documento de Word (*.docx)|*.docx"), ".docx"),
        };
        var save = new SaveFileDialog
        {
            Title = title,
            Filter = filter,
            FileName = SafeFileName(Path.GetFileNameWithoutExtension(doc.Title)) + ext,
            InitialDirectory = Path.GetDirectoryName(doc.FilePath),
        };
        if (save.ShowDialog(this) != true) return;
        await ConvertBuiltInAsync(doc, client, format, save.FileName);
    }

    /// <returns>True si el archivo quedó guardado.</returns>
    internal async Task<bool> ConvertBuiltInAsync(DocumentViewModel doc, RenderClient client, BuiltInFormat format, string target)
    {
        if (!MayConvert(doc)) return false;
        string what = format switch { BuiltInFormat.Excel => "Excel", BuiltInFormat.PowerPoint => "PowerPoint", BuiltInFormat.Text => L.T("texto"), _ => "Word" };
        string title = format == BuiltInFormat.Text ? L.T("Exportar texto") : L.F($"Exportar a {what}");
        var (words, sheets) = (Preferences.WordMode, Preferences.SheetMode);
        _organizing = true;
        try
        {
            var pages = new ClientPages(client, doc.PageCount);
            var (bytes, notes) = await WorkAsync(title, L.T("leyendo el documento…"), async (show, ct) =>
            {
                // El porcentaje es el de la etapa que se ve: sumar etapas que tardan distinto daría un número inventado.
                var told = new Progress<ConversionProgress>(p =>
                {
                    if (p.Stage == ConversionStage.Reading) show.Say(L.F($"leyendo la página {p.Page} de {p.Total}"), p.Page - 1, p.Total, last: false);
                    else if (p.Stage == ConversionStage.Pictures) show.Say(L.F($"preparando la página {p.Page} de {p.Total}"), p.Page - 1, p.Total);
                    else show.Say(L.T("armando el archivo…"));
                });
                switch (format)
                {
                    case BuiltInFormat.Excel:
                        var book = await SheetConversion.ConvertAsync(pages, sheets, NumberRegion.Of(CultureInfo.CurrentCulture), null, told, ct);
                        return (book.Xlsx, ConversionNotes.ForSheets(book.Report, sheets));
                    case BuiltInFormat.PowerPoint:
                        var slides = await SlideConversion.ConvertAsync(pages, null, told, ct);
                        return (slides.Pptx, ConversionNotes.ForSlides(slides.Report));
                    case BuiltInFormat.Text:
                        var text = await TextConversion.ConvertAsync(pages, n => L.T("===== Página ") + n.ToString(CultureInfo.InvariantCulture) + " =====", null, told, ct);
                        return ([.. System.Text.Encoding.UTF8.GetPreamble(), .. System.Text.Encoding.UTF8.GetBytes(text.Text.Replace("\n", Environment.NewLine, StringComparison.Ordinal))],
                            ConversionNotes.ForText(text.Report));
                    default:
                        var word = await WordConversion.ConvertAsync(pages, words, null, told, ct);
                        return (word.Docx, ConversionNotes.ForWord(word.Report, words));
                }
            }, inMemory: true);
            StatusText.Text = L.F($"Guardando {Path.GetFileName(target)}…");
            await WriteFileAtomicAsync(target, bytes);
            ShowDone(L.F($"Guardado: {target}"));
            if (doc.PageCount > 20) AfterLargeWork?.Invoke(); // el motor dibujó muchas páginas grandes
            if (Converted is { } told) told(notes.ToString());
            else if (ConversionReportDialog.Show(this, title, target, notes)) ShowInFolder(target);
            return true;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = L.T("Conversión cancelada: no se guardó nada.");
            return false;
        }
        catch (Exception ex) when (ex is NoTextException or NoTablesException)
        {
            string why = ex is NoTablesException
                ? L.T("No se encontró ninguna tabla en el documento.\n\nPara llevar todo su texto a Excel, elija «Una hoja por página».")
                : L.F($"El documento no tiene texto reconocible (parece escaneado). Use primero Herramientas → Reconocer texto (OCR) y luego vuelva a exportar a {what}.") +
                  (format is BuiltInFormat.Word or BuiltInFormat.Excel ? L.T("\n\nPara guardar solo la imagen de cada página, elija la modalidad «Conservar diseño».") : "");
            StatusText.Text = ex is NoTablesException ? L.T("No se convirtió: el documento no tiene tablas.") : L.T("No se convirtió: el documento no tiene texto.");
            if (Converted is { } told) told(why);
            else MessageBox.Show(this, why, title, MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or OutOfMemoryException)
        {
            StatusText.Text = L.T("No se pudo convertir.");
            ErrorDialog.Show(this, L.F($"No se pudo convertir a {what}."), ex);
            return false;
        }
        finally
        {
            _organizing = false;
        }
    }

    private static void ShowInFolder(string path) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();
}
