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

/// <summary>El documento de Office pide contraseña para abrirse.</summary>
public sealed class OfficePasswordException(Exception? inner = null) : Exception(L.T("El archivo de Office tiene contraseña para abrirlo."), inner);

/// <summary>
/// Conversiones con el Microsoft Office instalado (automatización COM). THOR no interpreta el documento de Office:
/// lo abre la propia aplicación de Office, en una instancia nueva e invisible, con las macros forzadas a desactivadas
/// (AutomationSecurity = ForceDisable), en solo lectura, sin agregarlo a recientes y sin actualizar vínculos.
/// </summary>
public static class OfficeConverter
{
    /// <summary>LibreOffice no muestra nada ni pregunta: solo queda ponerle un límite.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(4);

    /// <summary>
    /// Microsoft Office: lo que puede trabajar, sin contar lo que espera a la persona. Un PDF largo pasa de cuatro minutos trabajando de verdad, y se cortaba; ahora se corta
    /// antes solo si no da señales de estar trabajando.
    /// </summary>
    private static readonly TimeSpan MaxWork = TimeSpan.FromMinutes(20), MaxQuiet = TimeSpan.FromMinutes(3);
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

    private static readonly string[] ZipExtensions = [".docx", ".docm", ".xlsx", ".xlsm", ".pptx", ".pptm"];

    /// <summary>
    /// Si un documento de Office actual está cifrado con contraseña. Sin ella es un ZIP; con ella, Office lo guarda dentro de un contenedor antiguo, en una parte llamada
    /// «EncryptedPackage». Solo se mira si está ese nombre: así se avisa sin abrir Office, y PowerPoint, que no se puede probar con una contraseña, no la pregunta.
    /// </summary>
    internal static bool NeedsPassword(string path)
    {
        if (!ZipExtensions.Contains(Path.GetExtension(path).ToLowerInvariant())) return false;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            byte[] name = System.Text.Encoding.Unicode.GetBytes("EncryptedPackage"), buffer = new byte[256 * 1024];
            int kept = file.ReadAtLeast(buffer, 8, throwOnEndOfStream: false);
            if (!buffer.AsSpan(0, kept).StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1])) return false;
            while (true)
            {
                if (buffer.AsSpan(0, kept).IndexOf(name) >= 0) return true;
                int tail = Math.Min(kept, name.Length - 1); // el nombre puede quedar partido entre dos lecturas
                buffer.AsSpan(kept - tail, tail).CopyTo(buffer);
                int read = file.Read(buffer, tail, buffer.Length - tail);
                if (read == 0) return false;
                kept = tail + read;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false; // si no se puede leer, lo dirá el programa que lo convierta
        }
    }

    /// <summary>
    /// Si Office rechazó la contraseña. Word tiene un número propio para eso; Excel usa el mismo para todo, así que se mira su mensaje. El de «Vista protegida» y otros parecidos no
    /// hablan de contraseña.
    /// </summary>
    internal static bool IsWrongPassword(Exception ex) => ex is COMException com &&
        (com.HResult == unchecked((int)0x800A1520) || com.Message.Contains("contraseña", StringComparison.OrdinalIgnoreCase) || com.Message.Contains("password", StringComparison.OrdinalIgnoreCase));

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
    internal static Task ToPdfAsync(string source, string target, Action<OfficeState, OfficeWatch>? tell = null, CancellationToken ct = default)
    {
        var app = AppFor(source) ?? throw new NotSupportedException(L.T("Tipo de archivo no admitido."));
        return RunAsync(app, office =>
        {
            try { ExportPdf(app, office, Path.GetFullPath(source), Path.GetFullPath(target), ct); }
            catch (COMException ex) when (IsWrongPassword(ex)) { throw new OfficePasswordException(ex); }
        }, tell, ct);
    }

    /// <summary>Convierte un PDF a Word (.docx) con la conversión de PDF de Word («Reflow»).</summary>
    internal static Task PdfToWordAsync(string source, string target, Action<OfficeState, OfficeWatch>? tell = null, CancellationToken ct = default) =>
        RunAsync(OfficeApp.Word, office => SavePdfAsDocx(office, Path.GetFullPath(source), Path.GetFullPath(target), ct), tell, ct);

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

    private static async Task RunAsync(OfficeApp app, Action<dynamic> work, Action<OfficeState, OfficeWatch>? tell, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var type = Type.GetTypeFromProgID(ProgId(app)) ?? throw new OfficeNotInstalledException(app.ToString());
        var done = new TaskCompletionSource();
        var before = Running(ProcessName(app));
        var reflowBefore = Running(OfficeWatch.ReflowProcess);
        var asked = OfficeWatch.OnScreen(ProcessName(app)); // las ventanas que ya estaban son de la persona
        int ours = 0;
        // Office se automatiza desde un hilo STA propio, para no bloquear la ventana de THOR.
        var thread = new Thread(() =>
        {
            dynamic? office = null;
            Exception? failed = null;
            bool shared = false;
            try
            {
                office = Activator.CreateInstance(type)!;
                Volatile.Write(ref ours, Started(before, Running(ProcessName(app))) ?? OfficeWatch.Unknown);
                // Sin este permiso, Windows no deja que una ventana suya se ponga delante de la que se está usando.
                try { Marshal.ThrowExceptionForHR(CoAllowSetForegroundWindow((object)office, IntPtr.Zero)); } catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException) { }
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

        OfficeWatch? watch = null;
        var state = OfficeState.Working;
        var worked = TimeSpan.Zero;
        long seen = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!ct.IsCancellationRequested && worked < MaxWork && !(state == OfficeState.Idle && watch!.Quiet > MaxQuiet))
        {
            try
            {
                await done.Task.WaitAsync(TimeSpan.FromMilliseconds(300), ct);
                return;
            }
            catch (TimeoutException) when (!done.Task.IsCompleted)
            {
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested && !done.Task.IsCompleted)
            {
                break;
            }
            // Si no se sabe cuál abrió THOR (Windows puede tener uno preparado de antes), solo se traen adelante las preguntas nuevas: cerrar algo podría ser cerrar lo de la persona.
            if (watch is null && Volatile.Read(ref ours) is not 0 and var id) watch = new OfficeWatch(id, app, asked);
            if (watch is not null)
            {
                if (app == OfficeApp.Word) watch.Reflow ??= Started(reflowBefore, Running(OfficeWatch.ReflowProcess));
                var now = watch.Look();
                if (now != state) tell?.Invoke(now, watch);
                state = now;
            }
            if (state != OfficeState.NeedsAnswer) worked += System.Diagnostics.Stopwatch.GetElapsedTime(seen);
            seen = System.Diagnostics.Stopwatch.GetTimestamp();
        }

        // Una llamada a Office no se puede interrumpir. Primero se cierra su pregunta, si la hay, y termina solo; si no, se cierra el programa que THOR abrió.
        if (watch is { Known: true })
        {
            if (watch.Look(bringForward: false) == OfficeState.NeedsAnswer)
            {
                watch.DismissQuestions();
                await FinishedAsync(5);
            }
            if (!done.Task.IsCompleted && watch.Close()) await FinishedAsync(10);
        }
        else
        {
            // Sin saber cuál es, no se cierra ningún programa: a lo más se contesta «Cancelar» al aviso que se estaba mostrando.
            if (state == OfficeState.NeedsAnswer) watch?.DismissQuestions();
            await FinishedAsync(state == OfficeState.NeedsAnswer ? 5 : 2);
        }
        if (done.Task.IsCompletedSuccessfully && !ct.IsCancellationRequested) return; // terminó justo entonces
        ct.ThrowIfCancellationRequested();
        throw new TimeoutException(worked >= MaxWork
            ? L.F($"Microsoft {app} no terminó la conversión en {MaxWork.TotalMinutes:0} minutos.")
            : L.F($"Microsoft {app} dejó de responder: pasó {MaxQuiet.TotalMinutes:0} minutos sin avanzar."));

        async Task FinishedAsync(int seconds)
        {
            try { await done.Task.WaitAsync(TimeSpan.FromSeconds(seconds), CancellationToken.None); } catch (Exception) { }
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoAllowSetForegroundWindow([MarshalAs(UnmanagedType.IUnknown)] object target, IntPtr reserved);

    internal static string ProcessName(OfficeApp app) => app switch { OfficeApp.Excel => "EXCEL", OfficeApp.PowerPoint => "POWERPNT", _ => "WINWORD" };

    private static HashSet<int> Running(string name)
    {
        var ids = new HashSet<int>();
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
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
