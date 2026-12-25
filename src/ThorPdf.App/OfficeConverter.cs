using System.IO;
using System.Runtime.InteropServices;

namespace ThorPdf.App;

public enum OfficeApp
{
    Word,
    Excel,
    PowerPoint,
}

/// <summary>Con qué se puede pasar a PDF un documento de Office en este equipo.</summary>
public enum OfficeEngine
{
    None,
    Microsoft,
    LibreOffice,
}

public sealed class OfficeNotInstalledException(string app) : Exception(L.F($"No se encontró Microsoft {app} en este equipo."));

/// <summary>
/// Conversiones con el Microsoft Office instalado (automatización COM). THOR no interpreta el documento de Office:
/// lo abre la propia aplicación de Office, en una instancia nueva e invisible, con las macros forzadas a desactivadas
/// (AutomationSecurity = ForceDisable), en solo lectura, sin agregarlo a recientes y sin actualizar vínculos.
/// </summary>
public static class OfficeConverter
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(4);
    private const int MsoAutomationSecurityForceDisable = 3;

    /// <summary>Un documento sin contraseña no la mira; con uno protegido, Office falla enseguida en vez de preguntarla en una ventana que nadie ve.</summary>
    private const string NoPassword = "-";

    public static readonly string[] WordExtensions = [".doc", ".docx", ".docm", ".rtf", ".odt", ".txt"];
    public static readonly string[] ExcelExtensions = [".xls", ".xlsx", ".xlsm", ".ods", ".csv"];
    public static readonly string[] PowerPointExtensions = [".ppt", ".pptx", ".pptm", ".odp"];

    public static OfficeApp? AppFor(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (WordExtensions.Contains(ext)) return OfficeApp.Word;
        if (ExcelExtensions.Contains(ext)) return OfficeApp.Excel;
        if (PowerPointExtensions.Contains(ext)) return OfficeApp.PowerPoint;
        return null;
    }

    /// <summary>Microsoft Office si está, porque conoce mejor sus propios archivos; si no, LibreOffice.</summary>
    internal static OfficeEngine Choose(bool microsoft, bool libreOffice) => microsoft ? OfficeEngine.Microsoft : libreOffice ? OfficeEngine.LibreOffice : OfficeEngine.None;

    public static bool IsInstalled(OfficeApp app) => Type.GetTypeFromProgID(ProgId(app)) is not null;

    /// <summary>Word abre PDF desde la versión 2013 (la 15). Si no se puede saber cuál es, se intenta con él.</summary>
    public static bool WordOpensPdf => IsInstalled(OfficeApp.Word) && OpensPdf(CurrentVersion("Word.Application"));

    internal static bool OpensPdf(string? progId) =>
        progId is null || !int.TryParse(progId.AsSpan(progId.LastIndexOf('.') + 1), System.Globalization.CultureInfo.InvariantCulture, out int version) || version >= 15;

    private static string? CurrentVersion(string progId)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(progId + @"\CurVer");
            return key?.GetValue(null) as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private static string ProgId(OfficeApp app) => app switch
    {
        OfficeApp.Excel => "Excel.Application",
        OfficeApp.PowerPoint => "PowerPoint.Application",
        _ => "Word.Application",
    };

    /// <summary>Convierte un documento de Office a PDF. El resultado se escribe primero en un temporal junto al destino.</summary>
    public static Task ToPdfAsync(string source, string target, CancellationToken ct = default)
    {
        var app = AppFor(source) ?? throw new NotSupportedException(L.T("Tipo de archivo no admitido."));
        return RunAsync(app, office => ExportPdf(app, office, Path.GetFullPath(source), Path.GetFullPath(target), ct), ct);
    }

    /// <summary>Convierte un PDF a Word (.docx) con la conversión de PDF de Word («Reflow»).</summary>
    public static Task PdfToWordAsync(string source, string target, CancellationToken ct = default) =>
        RunAsync(OfficeApp.Word, office => SavePdfAsDocx(office, Path.GetFullPath(source), Path.GetFullPath(target), ct), ct);

    // ------------------------------------------------------------ LibreOffice (alternativa gratuita)

    /// <summary>
    /// Ruta de soffice.exe si LibreOffice está instalado (registro o carpeta estándar). THOR nunca lo descarga: si
    /// el usuario quiere usarlo, lo instala él desde libreoffice.org.
    /// </summary>
    public static string? FindLibreOffice()
    {
        foreach (string key in new[] { @"SOFTWARE\LibreOffice\UNO\InstallPath", @"SOFTWARE\WOW6432Node\LibreOffice\UNO\InstallPath" })
        {
            try
            {
                using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(key);
                if (k?.GetValue(null) is string dir && File.Exists(Path.Combine(dir, "soffice.exe"))) return Path.Combine(dir, "soffice.exe");
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
            }
        }
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            string candidate = Path.Combine(Environment.GetFolderPath(folder), "LibreOffice", "program", "soffice.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>
    /// Convierte con LibreOffice en modo sin ventana, con un perfil temporal nuevo (seguridad de macros en su valor
    /// por defecto: no se ejecutan macros sin firma) que se borra al terminar. El resultado se mueve al destino al final.
    /// </summary>
    public static async Task LibreOfficeToPdfAsync(string soffice, string source, string target, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        string work = Path.Combine(Path.GetTempPath(), $"thorpdf-lo-{Guid.NewGuid():N}");
        string profile = Path.Combine(work, "perfil"), output = Path.Combine(work, "salida");
        Directory.CreateDirectory(profile);
        Directory.CreateDirectory(output);
        try
        {
            var info = new System.Diagnostics.ProcessStartInfo(soffice) { UseShellExecute = false, CreateNoWindow = true };
            foreach (string arg in new[]
                     {
                         "--headless", "--norestore", "--nolockcheck", "--nodefault", "--nologo", "--nofirststartwizard",
                         "-env:UserInstallation=" + new Uri(profile + Path.DirectorySeparatorChar).AbsoluteUri,
                         "--convert-to", "pdf", "--outdir", output, Path.GetFullPath(source),
                     })
            {
                info.ArgumentList.Add(arg);
            }
            using var process = System.Diagnostics.Process.Start(info) ?? throw new IOException(L.T("No se pudo iniciar LibreOffice."));
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(Timeout);
            try
            {
                await process.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                // Con todos sus procesos: soffice.exe solo es quien lanza al que de verdad convierte.
                try { process.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
                using var gone = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try { await process.WaitForExitAsync(gone.Token); } catch (OperationCanceledException) { }
                ct.ThrowIfCancellationRequested();
                throw new TimeoutException(L.F($"LibreOffice no terminó la conversión en {Timeout.TotalMinutes:0} minutos."));
            }
            string expected = Path.Combine(output, Path.GetFileNameWithoutExtension(source) + ".pdf");
            // soffice.exe puede terminar un instante antes de que el archivo quede escrito.
            for (int i = 0; i < 20 && !File.Exists(expected); i++) await Task.Delay(250, ct);
            if (!File.Exists(expected))
            {
                throw new IOException(L.T("LibreOffice no generó el PDF (¿el documento está protegido con contraseña o dañado?)."));
            }
            string temp = TempNextTo(target);
            try
            {
                File.Copy(expected, temp, overwrite: true);
                ct.ThrowIfCancellationRequested();
                File.Move(temp, target, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }
        finally
        {
            await DeleteFolderAsync(work);
        }
    }

    /// <summary>Un proceso recién terminado suelta sus archivos un instante después: se insiste un poco, porque ahí queda una copia del contenido.</summary>
    private static async Task DeleteFolderAsync(string folder)
    {
        for (int i = 0; i < 10; i++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(200);
            }
        }
    }

    private static async Task RunAsync(OfficeApp app, Action<dynamic> work, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var type = Type.GetTypeFromProgID(ProgId(app)) ?? throw new OfficeNotInstalledException(app.ToString());
        var done = new TaskCompletionSource();
        var before = Running(app);
        int? ours = null;
        // Office se automatiza desde un hilo STA propio, para no bloquear la ventana de THOR.
        var thread = new Thread(() =>
        {
            dynamic? office = null;
            Exception? failed = null;
            bool shared = false;
            try
            {
                office = Activator.CreateInstance(type)!;
                ours = Started(before, Running(app));
                // PowerPoint es uno solo por persona: si ya estaba abierto, este es el suyo y no hay que cerrarlo.
                shared = app == OfficeApp.PowerPoint && before.Count > 0;
                try { office.AutomationSecurity = MsoAutomationSecurityForceDisable; } catch (COMException) { }
                try
                {
                    if (app == OfficeApp.Word) office.DisplayAlerts = 0; // wdAlertsNone
                    else office.DisplayAlerts = false;
                }
                catch (COMException)
                {
                }
                ct.ThrowIfCancellationRequested();
                work(office);
            }
            catch (Exception ex)
            {
                failed = ex;
            }
            finally
            {
                if (office is not null)
                {
                    try
                    {
                        if (app == OfficeApp.Word) office.Quit(false); else if (!shared) office.Quit();
                    }
                    catch (Exception ex) when (ex is COMException or InvalidComObjectException)
                    {
                    }
                    try { Marshal.FinalReleaseComObject(office); } catch (ArgumentException) { }
                }
                // Al final: quien espera sabe entonces que el programa ya se cerró y que no quedan temporales.
                if (failed is null) done.TrySetResult(); else done.TrySetException(failed);
            }
        })
        {
            IsBackground = true,
            Name = "Office",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        try
        {
            await done.Task.WaitAsync(limit.Token);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested)
        {
            // Una llamada a Office no se puede interrumpir: se cierra el programa que THOR abrió, si no hay duda de cuál es.
            bool closed = ours is { } id && CloseHidden(id, app);
            try { await done.Task.WaitAsync(TimeSpan.FromSeconds(closed ? 10 : 2), CancellationToken.None); } catch (Exception) { }
            ct.ThrowIfCancellationRequested();
            throw new TimeoutException(L.F($"Microsoft {app} no terminó la conversión en {Timeout.TotalMinutes:0} minutos. " +
                $"Puede que esté esperando una respuesta (por ejemplo, una contraseña); revise si quedó una ventana abierta."));
        }
    }

    private static string ProcessName(OfficeApp app) => app switch { OfficeApp.Excel => "EXCEL", OfficeApp.PowerPoint => "POWERPNT", _ => "WINWORD" };

    private static HashSet<int> Running(OfficeApp app)
    {
        var ids = new HashSet<int>();
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(ProcessName(app)))
        {
            using (p) ids.Add(p.Id);
        }
        return ids;
    }

    /// <summary>El único proceso que no estaba antes. Si hay más de uno, la persona pudo abrir el suyo en ese instante: no se elige ninguno.</summary>
    internal static int? Started(IReadOnlySet<int> before, IReadOnlySet<int> after)
    {
        var added = after.Where(id => !before.Contains(id)).Take(2).ToList();
        return added.Count == 1 ? added[0] : null;
    }

    /// <summary>Termina ese programa solo si sigue sin ventana a la vista: con una, la persona podría estar usándolo y perdería su trabajo.</summary>
    private static bool CloseHidden(int id, OfficeApp app)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(id);
            if (!process.ProcessName.Equals(ProcessName(app), StringComparison.OrdinalIgnoreCase) || process.MainWindowHandle != IntPtr.Zero) return false;
            process.Kill();
            return process.WaitForExit(5000);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static string TempNextTo(string target) =>
        Path.Combine(Path.GetDirectoryName(target)!, $".{Path.GetFileNameWithoutExtension(target)}.{Guid.NewGuid():N}{Path.GetExtension(target)}");

    private static void ExportPdf(OfficeApp app, dynamic office, string source, string target, CancellationToken ct)
    {
        string temp = TempNextTo(target);
        try
        {
            switch (app)
            {
                case OfficeApp.Word:
                {
                    office.Visible = false;
                    dynamic doc = office.Documents.Open(FileName: source, ConfirmConversions: false, ReadOnly: true, AddToRecentFiles: false,
                        PasswordDocument: NoPassword, Revert: false, Visible: false, OpenAndRepair: false, NoEncodingDialog: true);
                    try
                    {
                        doc.ExportAsFixedFormat(OutputFileName: temp, ExportFormat: 17, OpenAfterExport: false, OptimizeFor: 0,
                            IncludeDocProps: false, KeepIRM: false, CreateBookmarks: 1, DocStructureTags: true);
                    }
                    finally
                    {
                        doc.Close(SaveChanges: false);
                        Marshal.FinalReleaseComObject(doc);
                    }
                    break;
                }
                case OfficeApp.Excel:
                {
                    dynamic book = office.Workbooks.Open(Filename: source, UpdateLinks: 0, ReadOnly: true, Password: NoPassword, AddToMru: false, Notify: false);
                    try
                    {
                        FitSheetsToPageWidth(book);
                        book.ExportAsFixedFormat(Type: 0, Filename: temp, Quality: 0, IncludeDocProperties: false, IgnorePrintAreas: false, OpenAfterPublish: false);
                    }
                    finally
                    {
                        book.Close(SaveChanges: false);
                        Marshal.FinalReleaseComObject(book);
                    }
                    break;
                }
                default:
                {
                    // PowerPoint: ReadOnly = msoTrue (-1), Untitled = msoFalse, WithWindow = msoFalse.
                    dynamic deck = office.Presentations.Open(source, -1, 0, 0);
                    try
                    {
                        deck.SaveAs(temp, 32); // ppSaveAsPDF
                    }
                    finally
                    {
                        deck.Close();
                        Marshal.FinalReleaseComObject(deck);
                    }
                    break;
                }
            }
            if (!File.Exists(temp) || new FileInfo(temp).Length == 0) throw new IOException(L.T("Office no generó el PDF."));
            ct.ThrowIfCancellationRequested();
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>
    /// Excel corta por defecto las hojas anchas en varias páginas verticales. Si la hoja no tiene un ajuste propio, se
    /// ajusta su ancho a una página (y en horizontal si es más ancha que alta). Solo en memoria: el archivo no se guarda.
    /// </summary>
    private static void FitSheetsToPageWidth(dynamic book)
    {
        try
        {
            foreach (dynamic sheet in book.Worksheets)
            {
                try
                {
                    dynamic setup = sheet.PageSetup;
                    bool hasOwnFit = setup.Zoom is bool zoom && !zoom; // el autor ya eligió «ajustar a N páginas»
                    if (hasOwnFit) continue;
                    dynamic used = sheet.UsedRange;
                    double width = used.Width, height = used.Height;
                    if (width > height) setup.Orientation = 2; // xlLandscape
                    setup.Zoom = false;
                    setup.FitToPagesWide = 1;
                    setup.FitToPagesTall = false;
                }
                catch (COMException)
                {
                    // Hojas de gráfico o protegidas: se dejan como están.
                }
                catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
                {
                }
            }
        }
        catch (COMException)
        {
        }
    }

    private static void SavePdfAsDocx(dynamic office, string source, string target, CancellationToken ct)
    {
        string temp = TempNextTo(target);
        try
        {
            office.Visible = false;
            dynamic doc = office.Documents.Open(FileName: source, ConfirmConversions: false, ReadOnly: true, AddToRecentFiles: false,
                PasswordDocument: NoPassword, Revert: false, Visible: false, OpenAndRepair: false, NoEncodingDialog: true);
            try
            {
                doc.SaveAs2(FileName: temp, FileFormat: 16); // wdFormatDocumentDefault (.docx)
            }
            finally
            {
                doc.Close(SaveChanges: false);
                Marshal.FinalReleaseComObject(doc);
            }
            if (!File.Exists(temp) || new FileInfo(temp).Length == 0) throw new IOException(L.T("Word no generó el documento."));
            ct.ThrowIfCancellationRequested();
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
