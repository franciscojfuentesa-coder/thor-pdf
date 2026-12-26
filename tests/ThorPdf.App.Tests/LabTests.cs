using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Ipc;
using ThorPdf.Engine.Tests;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>LABORATORIO TEMPORAL: entrada real (SendInput) y ventanas activas de verdad. No va a la rama de la versión.</summary>
[Collection("Preferencias")]
public sealed class LabTests : ConversionWindow
{
    private static readonly StringBuilder s_log = new();
    private static void Log(string text)
    {
        string line = $"{DateTime.UtcNow:HH:mm:ss.fff} {text}";
        lock (s_log) s_log.AppendLine(line);
        string dir = Path.Combine(Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") ?? Path.GetTempPath(), "lab");
        Directory.CreateDirectory(dir);
        lock (s_log) File.WriteAllText(Path.Combine(dir, "lab.txt"), s_log.ToString());
    }

    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] private struct U { [FieldOffset(0)] public MOUSEINPUT m; [FieldOffset(0)] public KEYBDINPUT k; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public U u; }
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr w);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr w, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr w, StringBuilder s, int n);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr w, uint c);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr w);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr w, out RECT r);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr w, uint f);
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    private static void Mouse_(uint flags) => SendInput(1, [new INPUT { type = 0, u = new U { m = new MOUSEINPUT { dwFlags = flags } } }], Marshal.SizeOf<INPUT>());
    private static void ClickAt(Point p, int times = 1)
    {
        SetCursorPos((int)p.X, (int)p.Y); Thread.Sleep(120);
        for (int i = 0; i < times; i++) { Mouse_(2); Thread.Sleep(30); Mouse_(4); Thread.Sleep(60); }
    }
    private static void Key_(ushort vk, bool up) => SendInput(1, [new INPUT { type = 1, u = new U { k = new KEYBDINPUT { vk = vk, flags = up ? 2u : 0 } } }], Marshal.SizeOf<INPUT>());
    private static void Combo(ushort mod, ushort vk) { Key_(mod, false); Thread.Sleep(30); Key_(vk, false); Thread.Sleep(30); Key_(vk, true); Thread.Sleep(30); Key_(mod, true); }
    private static void Write(string text) { foreach (char c in text) { foreach (uint f in new uint[] { 4, 6 }) SendInput(1, [new INPUT { type = 1, u = new U { k = new KEYBDINPUT { scan = c, flags = f } } }], Marshal.SizeOf<INPUT>()); Thread.Sleep(15); } }

    private static string Who(IntPtr w)
    {
        if (w == IntPtr.Zero) return "ninguna";
        _ = GetWindowThreadProcessId(w, out uint pid);
        var c = new StringBuilder(128); _ = GetClassName(w, c, 128); var t = new StringBuilder(128); _ = GetWindowText(w, t, 128);
        string p; try { using var q = Process.GetProcessById((int)pid); p = q.ProcessName; } catch (ArgumentException) { p = "?"; }
        return $"{p}/{(c.Length > 24 ? c.ToString(0, 24) : c)}/«{t}»";
    }

    // -------------------------------------------------- Objetivo 1

    private const string Modal = "Add-Type -AssemblyName System.Windows.Forms; $d=New-Object System.Windows.Forms.Form; $d.Text='Dialogo ficticio'; $d.Width=360; $d.Height=220; $d.StartPosition='CenterScreen'; $d.ShowInTaskbar=$false; $o=New-Object System.Windows.Forms.Form; [void]$o.Handle; [void]$d.ShowDialog($o)";
    private const string Popup = "(New-Object -ComObject WScript.Shell).Popup('Pregunta ficticia', 90, 'Ficticio')";

    [Theory]
    [InlineData("popup")]
    [InlineData("modal")]
    public void Foreground(string kind)
    {
        using var other = Process.Start(new ProcessStartInfo("powershell", $"-NoProfile -Command \"{(kind == "popup" ? Popup : Modal)}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        Window thor = null!;
        IntPtr thorHandle = 0;
        Point middle = default;
        WpfThread.Run(() =>
        {
            thor = new Window { Title = "THOR ficticio", Width = 900, Height = 650, WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = new TextBox { Text = "x" } };
            thor.Show();
            WpfThread.Pump();
            thorHandle = new WindowInteropHelper(thor).Handle;
            middle = thor.PointToScreen(new Point(60, 200));
        });
        try
        {
            IntPtr question = 0;
            for (int i = 0; i < 200 && question == 0; i++)
            {
                Thread.Sleep(100);
                foreach (var w in AllWindows(other.Id)) question = w;
            }
            Log($"[{kind}] pregunta: {Who(question)}; dueña: {Who(GetWindow(question, 4))} habilitada={IsWindowEnabled(GetWindow(question, 4))}");
            Thread.Sleep(500);
            void Cover(string why) { ClickAt(middle); Thread.Sleep(400); Say("cubierta: " + why); }
            void Say(string what)
            {
                GetWindowRect(question, out var r);
                var at = GetAncestor(WindowFromPoint(new POINT { X = (r.L + r.R) / 2, Y = (r.T + r.B) / 2 }), 2);
                Log($"[{kind}] {what}: activa={Who(GetForegroundWindow())}; tapada={OfficeWatch.IsCovered(question)}; en su lugar se ve={Who(at)}");
            }
            bool Pos(int level) { bool ok = SetWindowPos(question, (IntPtr)level, 0, 0, 0, 0, 0x13); int e = Marshal.GetLastWin32Error(); if (!ok) Log($"[{kind}] SetWindowPos({level}) falló: {e}"); return ok; }

            Cover("inicio");
            Pos(-1); Say("TOPMOST"); Pos(-2); Say("TOPMOST y NOTOPMOST (así lo hacía la beta.7)"); Thread.Sleep(300); Say("300 ms después");
            Cover("2"); Pos(0); Say("HWND_TOP");
            Cover("3"); Log($"[{kind}] SetForegroundWindow fuera del hilo de la ventana={SetForegroundWindow(question)}"); Say("SetForegroundWindow"); Thread.Sleep(300); Say("300 ms después");
            Cover("4"); bool res = false; WpfThread.Run(() => res = SetForegroundWindow(question)); Log($"[{kind}] SetForegroundWindow={res}"); Thread.Sleep(300); Say("SetForegroundWindow desde la ventana");
            Cover("5"); Pos(-1); Say("solo TOPMOST"); ClickAt(middle); Thread.Sleep(400); Say("solo TOPMOST y después clic en THOR"); Pos(-2); Say("se suelta con THOR activo");
            // La clase de la beta.7, tal cual
            Cover("6");
            var watch = new OfficeWatch(other.Id, OfficeApp.Word);
            for (int i = 0; i < 4; i++) { var s = WpfThread_(() => watch.Look()); Say($"Look {i + 1} → {s}"); Thread.Sleep(300); if (i == 1) Cover("clic en THOR entre medio"); }
        }
        finally
        {
            WpfThread.Run(() => thor.Close());
            if (!other.HasExited) other.Kill();
        }
    }

    private static T WpfThread_<T>(Func<T> f) { T r = default!; WpfThread.Run(() => r = f()); return r; }

    private delegate bool Found(IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Found f, IntPtr l);
    private static List<IntPtr> AllWindows(int pid)
    {
        var all = new List<IntPtr>();
        EnumWindows((w, l) => { _ = GetWindowThreadProcessId(w, out uint p); if (p == pid && IsWindowVisible(w) && GetWindowRect(w, out var r) && r.R - r.L > 20 && r.B - r.T > 20) all.Add(w); return true; }, 0);
        return all;
    }

    // -------------------------------------------------- Objetivo 2

    /// <summary>Una página que el motor tarda en dibujar, como las de muchas imágenes o dibujos.</summary>
    private static byte[] Heavy(int shapes)
    {
        var ops = new StringBuilder("BT /F1 12 Tf 60 700 Td (Pagina ficticia) Tj ET\n");
        var r = new Random(7);
        for (int i = 0; i < shapes; i++) ops.Append(System.Globalization.CultureInfo.InvariantCulture, $"0.{r.Next(80, 99)} g {r.Next(50, 500)} {r.Next(50, 300)} m {r.Next(50, 550)} {r.Next(50, 300)} {r.Next(50, 550)} {r.Next(50, 300)} {r.Next(50, 550)} {r.Next(50, 300)} c f\n");
        return MiniPdf.Build([MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"), MiniPdf.Obj("<< /Type /Pages /Count 1 /Kids [3 0 R] >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 4 0 R /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> >> >>"), MiniPdf.Stream("", ops.ToString())]);
    }

    [Theory]
    [InlineData("liviana", "lento", 0)]
    [InlineData("pesada", "lento", 60000)]
    [InlineData("pesada", "rapido", 60000)]
    [InlineData("pesada", "doble", 60000)]
    [InlineData("liviana", "sostenido", 0)]
    [InlineData("pesada", "sostenido", 60000)]
    public void Undo_WholeSequence(string kind, string pace, int shapes)
    {
        string tag = $"[{kind} {pace}]";
        string path = Path.Combine(_dir, "Ficticio.pdf"), target = Path.Combine(_dir, "Con cuadro.pdf");
        MainWindow w = null!;
        DocumentViewModel doc = null!;
        ObservableCollection<DocumentViewModel> open = null!;
        T Ui<T>(Func<T> f) => Application.Current.Dispatcher.Invoke(f);
        const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        WpfThread.Run(() =>
        {
            Localization.Install();
            ThorTheme.Refresh(Application.Current);
            File.WriteAllBytes(path, shapes == 0 ? Document(2) : Heavy(shapes));
            w = new MainWindow { AskBeforeExit = _ => MessageBoxResult.Yes, WindowState = WindowState.Maximized };
            open = (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", Any)!.GetValue(w)!;
            w.Show();
            WpfThread.Wait(w.OpenFileAsync(path));
            doc = open[0];
            w.Activate();
        });
        // Quieto: sin dibujos pendientes.
        void Quiet() { for (int i = 0; i < 150; i++) { Thread.Sleep(100); if (Ui(() => doc.Pages.All(p => !p.IsRendering && !p.IsThumbRendering) && doc.Pages[0].Image is not null)) { Thread.Sleep(250); if (Ui(() => doc.Pages.All(p => !p.IsRendering && !p.IsThumbRendering))) return; } } Log($"{tag} no se quedó quieto"); }
        string State() => Ui(() => $"activa={w.IsActive}; foco={Keyboard.FocusedElement?.GetType().Name} {(Keyboard.FocusedElement as FrameworkElement)?.Name}; dibujando={doc.Pages[0].IsRendering}; deshacer={doc.CanUndo} rehacer={doc.CanRedo}; estado=«{((TextBlock)w.FindName("StatusText")).Text}»");
        string Boxes()
        {
            string s = "";
            WpfThread.Run(() => s = string.Join(" / ", WpfThread.Wait(doc.Client!.ListPageAnnotationsAsync(0, CancellationToken.None)).Items.Where(i => i.Subtype == 3).Select(b => $"«{b.Contents}» {b.Bounds.X:0.000} {b.Bounds.Y:0.000} {b.Bounds.Width:0.000} {b.Bounds.Height:0.000}")));
            return s;
        }
        // Lo que se ve de verdad: la imagen puesta en la página.
        string Shown() => Ui(() => { var im = (System.Windows.Media.Imaging.BitmapSource)doc.Pages[0].Image!; var px = new byte[im.PixelWidth * im.PixelHeight * 4]; new System.Windows.Media.Imaging.FormatConvertedBitmap(im, PixelFormats.Bgra32, null, 0).CopyPixels(px, im.PixelWidth * 4, 0); return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(px))[..8]; });
        FrameworkElement Page() => ((Dictionary<PageViewModel, FrameworkElement>)typeof(MainWindow).GetField("_pageElements", Any)!.GetValue(w)!)[doc.Pages[0]];
        Point At(double u, double v) => Ui(() => Page().PointToScreen(new Point(u * Page().ActualWidth, v * Page().ActualHeight)));
        FreeTextDialog? Dialog() { for (int i = 0; i < 80; i++) { Thread.Sleep(50); if (Ui(() => w.OwnedWindows.OfType<FreeTextDialog>().FirstOrDefault(d => d.IsLoaded)) is { } d) { Thread.Sleep(300); return d; } } return null; }
        void Press(FreeTextDialog d, string content) => ClickAt(Ui(() => { var b = All<Button>(d).Single(b => Equals(b.Content, content)); return b.PointToScreen(new Point(b.ActualWidth / 2, b.ActualHeight / 2)); }));
        try
        {
            Quiet();
            WpfThread.Run(() => { var clock = Stopwatch.StartNew(); WpfThread.Wait(doc.Client!.RenderAsync(new RenderPageRequest(0, 900, 1200, 0), CancellationToken.None)); Log($"{tag} dibujar la página: {clock.ElapsedMilliseconds} ms"); });
            // 2. Crear el cuadro con la herramienta
            Ui(() => { var m = typeof(MainWindow).GetMethod("SetTool", Any)!; m.Invoke(w, [Enum.Parse(m.GetParameters()[0].ParameterType, "FreeText")]); return 0; });
            ClickAt(At(0.2, 0.25));
            if (Dialog() is not { } add) { Log($"{tag} no se abrió el cuadro nuevo; {State()}"); return; }
            Write("Texto guardado"); Press(add, "Añadir texto"); Thread.Sleep(500); Quiet();
            Log($"{tag} creado: {Boxes()}; herramienta={Ui(() => typeof(MainWindow).GetField("_tool", Any)!.GetValue(w))}; {State()}");
            // 3. Guardar y volver a abrir
            WpfThread.Run(() =>
            {
                WpfThread.Wait((Task)typeof(MainWindow).GetMethod("SaveToAsync", Any)!.Invoke(w, [doc, target, 0, false])!);
                WpfThread.Wait(doc.DisposeAsync().AsTask()); open.Remove(doc);
                WpfThread.Wait(w.OpenFileAsync(target)); doc = open[0]; WpfThread.Pump();
            });
            Quiet();
            string first = Shown();
            Log($"{tag} reabierto: {Boxes()}; {State()}");
            Ui(() => doc.PageAnnotations(doc.Pages[0])); Thread.Sleep(600);
            // 4 a 6
            ClickAt(At(0.22, 0.262), 2);
            if (Dialog() is not { } edit) { Log($"{tag} no se abrió «Editar»; {State()}"); return; }
            Write(" y cambiado"); Thread.Sleep(200);
            Press(edit, "Guardar cambios");
            if (pace == "lento") { Thread.Sleep(800); Quiet(); } else Thread.Sleep(120);
            string edited = Shown();
            Log($"{tag} guardar cambios: {State()}");
            // 7 y 8
            ClickAt(At(0.75, 0.2));
            Thread.Sleep(pace == "lento" ? 600 : 80);
            void Keys(ushort vk) { if (pace == "sostenido") { Key_(0x11, false); for (int i = 0; i < 6; i++) { Key_(vk, false); Thread.Sleep(35); } Key_(vk, true); Key_(0x11, true); } else { Combo(0x11, vk); if (pace == "doble") { Thread.Sleep(150); Combo(0x11, vk); } } }
            Keys(0x5A);
            Log($"{tag} recién Ctrl+Z: {State()}");
            Thread.Sleep(300); Quiet();
            Log($"{tag} Ctrl+Z → {Boxes()}; se ve como al abrir={Shown() == first}; {State()}");
            Keys(0x59);
            Thread.Sleep(300); Quiet();
            Log($"{tag} Ctrl+Y → {Boxes()}; se ve como cambiado={(pace == "lento" ? Shown() == edited : Shown() != first)}; {State()}");
        }
        finally
        {
            WpfThread.Run(() =>
            {
                foreach (var d in w.OwnedWindows.OfType<FreeTextDialog>().ToList()) d.Close();
                foreach (var d in open.ToList()) WpfThread.Wait(d.DisposeAsync().AsTask());
                open.Clear();
                w.Close();
                WpfThread.Pump();
            });
        }
    }
}
