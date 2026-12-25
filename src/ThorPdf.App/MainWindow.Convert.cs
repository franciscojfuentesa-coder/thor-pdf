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
}

/// <summary>
/// Conversión integrada de PDF a Excel, Word y PowerPoint. Todo ocurre en este equipo y sin Office: el motor aislado
/// entrega las palabras con su posición y THOR arma el archivo (tablas por columnas, párrafos, o una diapositiva por
/// página con la imagen exacta y el texto en las notas). Los archivos no llevan macros ni metadatos.
/// </summary>
public partial class MainWindow
{
    private const int SlideDpi = 150;

    /// <summary>Las páginas sin texto van a Word como imagen; hasta aquí, para que un libro escaneado no agote la memoria ni dé un archivo inmanejable.</summary>
    private const long MaxWordPictures = 200L * 1024 * 1024;

    /// <summary>Las pruebas reciben aquí el aviso final, que de otro modo esperaría una respuesta.</summary>
    internal Action<string>? Converted { get; set; }

    private async void ExportExcel_Click(object sender, RoutedEventArgs e) => await AskAndConvertAsync(BuiltInFormat.Excel);

    private async void ExportPowerPoint_Click(object sender, RoutedEventArgs e) => await AskAndConvertAsync(BuiltInFormat.PowerPoint);

    private async Task AskAndConvertAsync(BuiltInFormat format)
    {
        if (Current is not { IsLoaded: true } doc || _organizing || !await ReadyToSaveAsync(doc) || doc.Client is not { } client) return;
        var (title, filter, ext) = format switch
        {
            BuiltInFormat.Excel => (L.T("Exportar a Excel"), L.T("Libro de Excel (*.xlsx)|*.xlsx"), ".xlsx"),
            BuiltInFormat.PowerPoint => (L.T("Exportar a PowerPoint"), L.T("Presentación de PowerPoint (*.pptx)|*.pptx"), ".pptx"),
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

    /// <summary>Convierte todas las páginas y escribe el archivo de forma atómica. Devuelve true si lo guardó.</summary>
    internal async Task<bool> ConvertBuiltInAsync(DocumentViewModel doc, RenderClient client, BuiltInFormat format, string target)
    {
        string what = format switch { BuiltInFormat.Excel => "Excel", BuiltInFormat.PowerPoint => "PowerPoint", _ => "Word" };
        _organizing = true;
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            int total = doc.PageCount, withoutText = 0, asPicture = 0;
            long pictureBytes = 0;
            var sheets = new List<SheetData>();
            var wordPages = new List<WordPage>();
            var slides = new List<SlideData>();
            for (int i = 0; i < total; i++)
            {
                StatusText.Text = L.F($"Convirtiendo a {what}: página {i + 1} de {total}…");
                var layout = await client.GetPageLayoutAsync(i, CancellationToken.None);
                if (layout.Words.Length == 0) withoutText++;
                switch (format)
                {
                    case BuiltInFormat.Excel:
                        int sheetNumber = i + 1;
                        sheets.Add(await Task.Run(() => new SheetData(L.F($"Página {sheetNumber}"), [.. TextLayout.Grid(layout).Select(r => (string?[])r)])));
                        break;
                    case BuiltInFormat.Word:
                        byte[]? picture = null;
                        if (layout.Words.Length == 0 && pictureBytes < MaxWordPictures)
                        {
                            var shown = await RenderForExportAsync(client, doc.Pages[i]);
                            picture = await Task.Run(() => IsOneColor(shown) ? null : EncodeImage(shown, ImageExportFormat.Jpeg, SlideDpi));
                            if (picture is not null)
                            {
                                asPicture++;
                                pictureBytes += picture.Length;
                            }
                        }
                        wordPages.Add(await Task.Run(() => new WordPage(TextLayout.Blocks(layout), layout.WidthPt, layout.HeightPt, picture)));
                        break;
                    default:
                    {
                        var page = doc.Pages[i];
                        var bitmap = await RenderForExportAsync(client, page);
                        float slideW = (float)page.WidthPt, slideH = (float)page.HeightPt;
                        // Codificar la imagen y ordenar el texto es trabajo de CPU: fuera del hilo de la ventana.
                        slides.Add(await Task.Run(() =>
                        {
                            string notes = string.Join("\n", TextLayout.Lines(layout).Select(l => string.Join("    ", l.Segments.Select(s => s.Text))));
                            return new SlideData(EncodeImage(bitmap, ImageExportFormat.Png, SlideDpi), slideW, slideH, notes);
                        }));
                        break;
                    }
                }
            }

            if (format != BuiltInFormat.PowerPoint && withoutText == total)
            {
                Mouse.OverrideCursor = null;
                StatusText.Text = L.T("No se convirtió: el documento no tiene texto.");
                MessageBox.Show(this,
                    L.F($"El documento no tiene texto reconocible (parece escaneado). Use primero Herramientas → Reconocer texto (OCR) " +
                    $"y luego vuelva a exportar a {what}.\n\nPara conservar la apariencia exacta, también puede exportar a PowerPoint o a imágenes."),
                    L.F($"Exportar a {what}"), MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }

            StatusText.Text = L.F($"Guardando {Path.GetFileName(target)}…");
            byte[] bytes = await Task.Run(() => format switch
            {
                BuiltInFormat.Excel => OoxmlWriter.Xlsx(sheets),
                BuiltInFormat.Word => OoxmlWriter.Docx(wordPages),
                _ => OoxmlWriter.Pptx(slides),
            });
            await WriteFileAtomicAsync(target, bytes);
            Mouse.OverrideCursor = null;
            StatusText.Text = L.F($"Guardado: {target}");

            string note = format switch
            {
                BuiltInFormat.Excel => L.T("Cada página quedó en una hoja. Las columnas se reconstruyen por la posición del texto: revise tablas con celdas " +
                                       "combinadas. Los números claros quedan como números; códigos, fechas y montos con símbolo, como texto."),
                BuiltInFormat.Word => L.T("Se conservan el texto, los párrafos, los tamaños de letra y las tablas. En las páginas con texto no se incluyen imágenes, " +
                                      "colores ni fuentes del original."),
                _ => L.T("Cada página es una diapositiva con la imagen exacta de la página y su texto en las notas del orador. " +
                     "El texto de la diapositiva no es editable."),
            };
            if (format == BuiltInFormat.Word && asPicture > 0)
            {
                note += L.F($"\n\n{asPicture} página(s) sin texto quedaron como imagen: para poder editarlas, aplique OCR antes de convertir.");
            }
            else if (format == BuiltInFormat.Excel && withoutText > 0)
            {
                note += L.F($"\n\n{withoutText} página(s) no tienen texto (¿escaneadas?): aplique OCR para incluirlas.");
            }
            if (Converted is { } told) told(note);
            else if (MessageBox.Show(this, L.F($"Archivo guardado:\n{target}\n\n{note}\n\n¿Abrir la carpeta?"), L.F($"Exportar a {what}"),
                    MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{target}\"") { UseShellExecute = false })?.Dispose();
            }
            return true;
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            Mouse.OverrideCursor = null;
            StatusText.Text = L.T("No se pudo convertir.");
            ErrorDialog.Show(this, L.F($"No se pudo convertir a {what}."), ex);
            return false;
        }
        finally
        {
            Mouse.OverrideCursor = null;
            _organizing = false;
        }
    }

    private static Task<PageBitmap> RenderForExportAsync(RenderClient client, PageViewModel page)
    {
        double scale = SlideDpi / 72.0;
        double w = page.WidthPt * scale, h = page.HeightPt * scale;
        if (w * h > Limits.MaxBitmapPixels) scale *= Math.Sqrt(Limits.MaxBitmapPixels / (w * h));
        int pw = Math.Max(1, (int)(page.WidthPt * scale)), ph = Math.Max(1, (int)(page.HeightPt * scale));
        return client.RenderAsync(new RenderPageRequest(page.Index, pw, ph, 0), CancellationToken.None);
    }

    /// <summary>Una página en blanco no necesita imagen.</summary>
    private static bool IsOneColor(PageBitmap bitmap)
    {
        var pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bitmap.Pixels.AsSpan(bitmap.Offset, bitmap.Width * bitmap.Height * 4));
        return !pixels.ContainsAnyExcept(pixels[0]);
    }
}
