#if THOR_PRUEBAS
using System.Diagnostics;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Views;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;

namespace ThorPdf.Movil;

/// <summary>
/// Pruebas en un teléfono de verdad o emulado, con la aplicación entera: ventana, gestos y motor aislado. No van en el APK que se entrega: solo
/// se compilan con ThorPruebas=true. Resultado por el registro de «am instrument»: [PASA], [FALLA], [MEDICION] y capturas en la carpeta propia.
/// </summary>
[Instrumentation(Name = "thorpdf.pruebas.Pruebas")]
public sealed partial class Pruebas : Instrumentation
{
    private readonly List<string> _failed = [];
    private int _passed;
    private Context _app = null!;
    private MainActivity _window = null!;

    public Pruebas(IntPtr handle, JniHandleOwnership ownership) : base(handle, ownership)
    {
    }

    public override void OnCreate(Bundle? arguments)
    {
        base.OnCreate(arguments);
        Start();
    }

    public override void OnStart()
    {
        base.OnStart();
        _app = TargetContext!;
        Try("El motor está aislado", Isolated);
        Try("El motor dibuja una página", Draws);
        Try("Un archivo dañado se rechaza", Damaged);
        Try("La ventana abre", OpensWindow);
        Try("Abre 2.000 páginas y la primera queda nítida", OpensLarge);
        Try("Desplazarse con el dedo", Scrolls);
        Try("Ir a una página", GoesTo);
        Try("Tocar dos veces acerca y vuelve", DoubleTap);
        Try("Separar los dedos acerca", Pinch);
        Try("Girar conserva la línea que se lee", Turns);
        Try("El motor no se cayó en todo lo anterior", Steady);
        Try("Si el motor cae, la lectura sigue", Survives);
        Try("Modo oscuro de lectura y tema oscuro", DarkModes);
        Try("Leer mucho no acumula memoria", Memory);
        Reading();
        Try("La contraseña se pide y se comprueba", Password);
        Try("Un archivo dañado avisa y no cierra THOR", DamagedInWindow);
        Say($"[RESULTADO] {_passed} aprobadas, {_failed.Count} fallidas{(_failed.Count > 0 ? ": " + string.Join("; ", _failed) : "")}");
        Finish(_failed.Count == 0 ? Result.Ok : Result.Canceled, new Bundle());
    }

    private void Try(string name, Action test)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            test();
            _passed++;
            Say($"[PASA] {name} ({clock.ElapsedMilliseconds} ms)");
        }
        catch (Exception ex)
        {
            _failed.Add(name);
            Say($"[FALLA] {name}: {ex.ToString().ReplaceLineEndings(" | ")}");
            Shot("falla-" + _failed.Count);
        }
    }

    private void Say(string line)
    {
        var bundle = new Bundle();
        bundle.PutString("stream", line + "\n");
        SendStatus(Result.Ok, bundle);
    }

    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException(what);
    }

    private void Until(Func<bool> done, string what, int seconds = 60)
    {
        var clock = Stopwatch.StartNew();
        while (!OnWindow(done))
        {
            if (clock.Elapsed.TotalSeconds > seconds) throw new TimeoutException(what);
            Thread.Sleep(15);
        }
    }

    private T OnWindow<T>(Func<T> read)
    {
        T value = default!;
        Exception? failure = null;
        RunOnMainSync(new Java.Lang.Runnable(() =>
        {
            try
            {
                value = read();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        }));
        return failure is null ? value : throw new InvalidOperationException("En la ventana", failure);
    }

    private void OnWindow(Action act) => OnWindow(() =>
    {
        act();
        return true;
    });

    /// <summary>Una tarea que vuelve a la ventana no se puede esperar bloqueándola: se la inicia ahí y se la espera desde aquí.</summary>
    private T Wait<T>(Func<Task<T>> start) => OnWindow(start).WaitAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();

    private ParcelFileDescriptor Give(byte[] data)
    {
        string path = System.IO.Path.Combine(_app.CacheDir!.AbsolutePath, "prueba.pdf");
        File.WriteAllBytes(path, data);
        var file = ParcelFileDescriptor.Open(new Java.IO.File(path), ParcelFileMode.ReadOnly)!;
        File.Delete(path);
        return file;
    }

    private byte[] Asset(string name)
    {
        using var stream = _app.Assets!.Open(name);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private void Shot(string name)
    {
        try
        {
            WaitForIdleSync();
            Thread.Sleep(500);
            using var image = UiAutomation!.TakeScreenshot();
            if (image is null) return;
            using var small = Bitmap.CreateScaledBitmap(image, image.Width / 2, image.Height / 2, true)!;
            using var to = new FileStream(System.IO.Path.Combine(_app.GetExternalFilesDir(null)!.AbsolutePath, name + ".jpg"), FileMode.Create);
            small.Compress(Bitmap.CompressFormat.Jpeg!, 80, to);
        }
        catch (Exception ex)
        {
            Say($"[AVISO] Sin captura {name}: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- Motor

    private void Isolated()
    {
        using var engine = Wait(() => EngineLink.StartAsync(_app));
        var result = Wait(engine.SelfTestAsync);
        foreach (string line in result.Checks) Say("[AISLAMIENTO] " + line);
        Check(result.Checks.Length >= 5 && result.Checks.All(c => c.StartsWith("PASA", StringComparison.Ordinal)), "Algo que debía estar bloqueado no lo está.");
    }

    private void Draws()
    {
        using var pdf = Wait(() => OpenedPdf.OpenAsync(_app, Give(TestDocument.Build(3)), "prueba", null));
        Check(pdf.Info.PageCount == 3, "Páginas");
        using var image = Wait(() => pdf.RenderAsync(1, 595, 842, ReadingMode.Original))!;
        Check(image.Width == 595 && image.Height == 842, "Tamaño");
        int dark = 0;
        for (int y = 0; y < 842; y += 2)
        {
            for (int x = 0; x < 595; x += 2) if (Color.GetGreenComponent(image.GetPixel(x, y)) < 128) dark++;
        }
        // Arriba hay una franja azul; el papel se mira abajo.
        int paper = image.GetPixel(2, 838);
        Check(paper == Color.White.ToArgb() && dark > 300, $"La página debía ser blanca con texto (papel {paper:X8}, {dark} puntos oscuros).");
    }

    private void Damaged()
    {
        try
        {
            Wait(() => OpenedPdf.OpenAsync(_app, Give([.. Enumerable.Repeat((byte)'x', 5000)]), "dañado", null)).Dispose();
        }
        catch (EngineRefusedException ex) when (ex.Code == WorkerErrorCode.FileCorrupt)
        {
            return;
        }
        throw new InvalidOperationException("Se esperaba «archivo dañado».");
    }

    // ---------------------------------------------------------------- Ventana

    private void OpensWindow()
    {
        var intent = new Intent().SetClassName(_app, "thorpdf.MainActivity").AddFlags(ActivityFlags.NewTask);
        _window = (MainActivity)StartActivitySync(intent)!;
        WaitForIdleSync();
        Shot("inicio-claro");
    }

    private PageStrip Strip => _window.Pages.Strip!;

    private void Open(byte[] data, string title)
    {
        var file = Give(data);
        OnWindow(() => { _ = _window.OpenAsync(file, title); });
    }

    private void Sharp(int seconds = 60) => Until(() => _window.Pages.IsSharp, "La página no quedó nítida.", seconds);

    private void OpensLarge()
    {
        byte[] data = TestDocument.Build(2000);
        var clock = Stopwatch.StartNew();
        Open(data, "Informe de prueba.pdf");
        Until(() => _window.Pdf is not null, "No abrió: " + OnWindow(() => _window.Status));
        long opened = clock.ElapsedMilliseconds;
        Sharp();
        Say($"[MEDICION] Abrir 2.000 páginas ({data.Length >> 10} KB): {opened} ms; primera página y siguiente, nítidas: {clock.ElapsedMilliseconds} ms.");
        Check(Strip.Count == 2000, "Páginas");
        Shot("lectura-claro");
    }

    private void Touch(MotionEventActions action, long down, params (float X, float Y)[] fingers)
    {
        var properties = fingers.Select((_, i) => new MotionEvent.PointerProperties { Id = i, ToolType = MotionEventToolType.Finger }).ToArray();
        var places = fingers.Select(f => new MotionEvent.PointerCoords { X = f.X, Y = f.Y, Pressure = 1, Size = 1 }).ToArray();
        using var e = MotionEvent.Obtain(down, SystemClock.UptimeMillis(), action, fingers.Length, properties, places, 0, 0, 1, 1, 0, 0, InputSourceType.Touchscreen, 0)!;
        SendPointerSync(e);
    }

    private (float X, float Y) At(double x, double y) => OnWindow(() => ((float)(_window.Pages.Width * x), (float)(_window.Pages.Height * y)));

    private void Drag((float X, float Y) from, (float X, float Y) to, int steps)
    {
        long down = SystemClock.UptimeMillis();
        Touch(MotionEventActions.Down, down, from);
        for (int i = 1; i <= steps; i++)
        {
            Thread.Sleep(16);
            Touch(MotionEventActions.Move, down, (from.X + (to.X - from.X) * i / steps, from.Y + (to.Y - from.Y) * i / steps));
        }
        Touch(MotionEventActions.Up, down, to);
    }

    private void Scrolls()
    {
        double before = OnWindow(() => Strip.Y);
        Drag(At(0.5, 0.75), At(0.5, 0.25), 30);
        double after = OnWindow(() => Strip.Y);
        Check(after > before + 100, $"No se desplazó: {before} → {after}");
        for (int i = 0; i < 4; i++) Drag(At(0.5, 0.8), At(0.5, 0.2), 5); // lanzadas
        Sharp();
        Check(OnWindow(() => Strip.CurrentPage) > 0, "Las lanzadas no avanzaron de página.");
        double still = OnWindow(() => Strip.Y);
        Thread.Sleep(300);
        Check(OnWindow(() => Strip.Y) == still, "En reposo no debe moverse.");
    }

    private void GoesTo()
    {
        var clock = Stopwatch.StartNew();
        OnWindow(() => _window.Pages.GoToPage(1499));
        Sharp();
        Say($"[MEDICION] Ir a la página 1.500: {clock.ElapsedMilliseconds} ms.");
        Check(OnWindow(() => Strip.CurrentPage) == 1499, "Página");
    }

    private void DoubleTap()
    {
        var at = At(0.5, 0.5);
        for (int turn = 0; turn < 2; turn++)
        {
            // Android solo acepta como doble el segundo toque que llega a tiempo. Si el emulador se detuvo entre los dos, no lo fue: se repite.
            long between = long.MaxValue;
            double before = OnWindow(() => Strip.Zoom);
            for (int attempt = 0; attempt < 4 && between >= ViewConfiguration.DoubleTapTimeout; attempt++)
            {
                if (attempt > 0) Thread.Sleep(1000);
                if (OnWindow(() => Strip.Zoom) != before) break; // sí lo tomó como doble
                long first = SystemClock.UptimeMillis();
                for (int i = 0; i < 2; i++)
                {
                    long down = SystemClock.UptimeMillis();
                    Touch(MotionEventActions.Down, down, at);
                    if (i == 1) between = SystemClock.UptimeMillis() - first;
                    Thread.Sleep(30);
                    Touch(MotionEventActions.Up, down, at);
                    Thread.Sleep(60);
                }
            }
            double wanted = turn == 0 ? 2.5 : 1;
            Until(() => Math.Abs(Strip.Zoom - wanted) < 0.01, $"El acercamiento debía llegar a {wanted}; entre toques pasaron {between} ms", 5);
            Sharp();
            if (turn == 0) Shot("acercado");
            Thread.Sleep(500); // que el toque siguiente sea otro
        }
    }

    private void Pinch()
    {
        var center = At(0.5, 0.5);
        float reach = At(0.35, 0).X;
        long down = SystemClock.UptimeMillis();
        (float, float)[] Fingers(float d) => [(center.X - d, center.Y), (center.X + d, center.Y)];
        float from = reach / 3;
        Touch(MotionEventActions.Down, down, Fingers(from)[0]);
        Touch(MotionEventActions.PointerDown | (MotionEventActions)(1 << 8), down, Fingers(from));
        for (int i = 1; i <= 20; i++)
        {
            Thread.Sleep(16);
            Touch(MotionEventActions.Move, down, Fingers(from + (reach - from) * i / 20));
        }
        Touch(MotionEventActions.PointerUp | (MotionEventActions)(1 << 8), down, Fingers(reach));
        Touch(MotionEventActions.Up, down, Fingers(reach)[0]);
        Sharp();
        double zoom = OnWindow(() => Strip.Zoom);
        Check(zoom is > 1.5 and < 4, $"Acercamiento: {zoom}");
        OnWindow(() => Strip.ZoomTo(1, 0, 0));
    }

    private void Turns()
    {
        OnWindow(() => _window.Pages.GoToPage(700));
        Sharp();
        int page = OnWindow(() => Strip.Current.Page), width = OnWindow(() => _window.Pages.Width);
        try
        {
            OnWindow(() => _window.RequestedOrientation = Android.Content.PM.ScreenOrientation.Landscape);
            Until(() => _window.Pages.Width > width, "No giró", 20);
            Sharp();
            Shot("horizontal");
            Check(OnWindow(() => Strip.Current.Page) == page, $"Página {page} → {OnWindow(() => Strip.Current.Page)}");
        }
        finally
        {
            OnWindow(() => _window.RequestedOrientation = Android.Content.PM.ScreenOrientation.Portrait); // de lado fallarían también las pruebas que siguen
        }
        Until(() => _window.Pages.Width == width, "No volvió", 20);
        Sharp();
        Check(OnWindow(() => Strip.Current.Page) == page, "Al volver, la misma página");
    }

    private void Steady() => Check(OnWindow(() => _window.Pdf!.Restarts) == 0, OnWindow(() => $"{_window.Pdf!.Restarts} reinicios; el último, {_window.Pdf.LastStop}"));

    private void Survives()
    {
        int before = OnWindow(() => _window.Pdf!.Restarts);
        OnWindow(() => _window.Pdf!.Engine!.Quit());
        Thread.Sleep(500);
        var clock = Stopwatch.StartNew();
        OnWindow(() => _window.Pages.GoToPage(900));
        Sharp();
        Say($"[MEDICION] Recuperarse de una caída del motor y dibujar: {clock.ElapsedMilliseconds} ms.");
        int after = OnWindow(() => _window.Pdf!.Restarts), page = OnWindow(() => Strip.CurrentPage);
        Check(after == before + 1 && page == 900, $"Debía seguir en la página 901 con un motor nuevo: página {page + 1}, reinicios {before} → {after}.");
    }

    private void DarkModes()
    {
        OnWindow(() => _window.Pages.SetMode(ReadingMode.Dark));
        string answer = Shell("cmd uimode night yes").Trim();
        Until(() => Palette.Dark, $"El tema no cambió: «{answer}», {Shell("cmd uimode night").Trim()}, {OnWindow(() => _window.Resources!.Configuration!.UiMode)}", 15);
        Sharp();
        Shot("lectura-oscuro");
        OnWindow(() => _window.Pages.SetMode(ReadingMode.Original));
        Sharp();
    }

    private void Memory()
    {
        Sharp();
        var before = Used();
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < 100; i++)
        {
            OnWindow(() => _window.Pages.GoToPage(i * 19));
            Sharp();
        }
        var after = Used();
        Say($"[MEDICION] 100 saltos de página: {clock.ElapsedMilliseconds / 100.0:0.0} ms cada uno. Memoria (PSS): ventana {before.App} → {after.App} MB; motor {before.Engine} → {after.Engine} MB; páginas guardadas {OnWindow(() => _window.Pages.CachedBytes) >> 20} MB.");
        Check(after.App < before.App + 150 && after.Engine < before.Engine + 100, "Creció demasiado.");
    }

    private (long App, long Engine) Used()
    {
        long Of(string name)
        {
            var match = System.Text.RegularExpressions.Regex.Match(Shell("dumpsys meminfo " + name), @"TOTAL PSS:\s+(\d+)");
            return match.Success ? long.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) >> 10 : -1;
        }
        string engine = Shell("ps -A -o PID,NAME").Split('\n').LastOrDefault(l => l.Contains("EngineService", StringComparison.Ordinal))?.Trim().Split(' ')[0] ?? "0";
        return (Of(Android.OS.Process.MyPid().ToString(System.Globalization.CultureInfo.InvariantCulture)), Of(engine));
    }

    private string Shell(string command)
    {
        using var output = new ParcelFileDescriptor.AutoCloseInputStream(UiAutomation!.ExecuteShellCommand(command));
        using var text = new MemoryStream();
        byte[] part = new byte[4096];
        for (int read; (read = output.Read(part)) > 0;) text.Write(part, 0, read);
        return System.Text.Encoding.UTF8.GetString(text.ToArray());
    }

    private void Password()
    {
        Open(Asset("con-clave.pdf"), "Con clave.pdf");
        AlertDialog Dialog()
        {
            Until(() => _window.Asking is { IsShowing: true }, "No pidió la contraseña");
            return (AlertDialog)_window.Asking!;
        }
        void Answer(string text)
        {
            var dialog = Dialog();
            OnWindow(() =>
            {
                ((Android.Widget.EditText)dialog.CurrentFocus!).Text = text;
                dialog.GetButton((int)DialogButtonType.Positive)!.PerformClick();
            });
            Until(() => _window.Asking != dialog, "El cuadro no se cerró");
        }
        Dialog();
        Shot("contrasena-oscuro");
        Answer("otra");
        Answer("clave-ficticia");
        Until(() => _window.Pdf?.Title == "Con clave.pdf", "No abrió con la contraseña correcta");
        Sharp();
    }

    private void DamagedInWindow()
    {
        CloseAll();
        Open([.. Enumerable.Repeat((byte)'x', 5000)], "Dañado.pdf");
        Until(() => _window.Status.Length > 0 && _window.Status != L.T("Abriendo…"), "No avisó");
        Shot("inicio-oscuro");
        Shell("cmd uimode night no");
    }
}
#endif
