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

    [Theory]
    [InlineData("pagina", false)]
    [InlineData("pagina", true)]
    [InlineData("gris", false)]
    [InlineData("ninguno", false)]
    public void Undo_WithRealInput(string empty, bool panel)
    {
        string tag = $"[deshacer {empty}{(panel ? " con panel" : "")}]";
        string path = Path.Combine(_dir, "Ficticio.pdf"), target = Path.Combine(_dir, "Con cuadro.pdf");
        MainWindow w = null!;
        DocumentViewModel doc = null!;
        ObservableCollection<DocumentViewModel> open = null!;
        T Ui<T>(Func<T> f) => Application.Current.Dispatcher.Invoke(f);
        MainWindow New()
        {
            var made = new MainWindow { AskBeforeExit = _ => MessageBoxResult.Yes, WindowState = WindowState.Maximized };
            open = (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(made)!;
            made.Show();
            return made;
        }
        WpfThread.Run(() =>
        {
            Localization.Install();
            ThorTheme.Refresh(Application.Current);
            File.WriteAllBytes(path, Document(2));
            w = New();
            WpfThread.Wait(w.OpenFileAsync(path));
            doc = open[0];
            WpfThread.Wait(doc.AddFreeTextAsync(doc.Pages[0], 0.2, 0.25, "Texto guardado", 14, 0x1F4FD8));
            File.WriteAllBytes(target, WpfThread.Wait(doc.SaveWithChangesAsync()));
            WpfThread.Wait(doc.DisposeAsync().AsTask());
            open.Clear();
            w.Close();
            w = New();
            WpfThread.Wait(w.OpenFileAsync(target));
            doc = open[0];
            WpfThread.Pump();
            w.Activate();
        });
        string State()
        {
            string s = "";
            WpfThread.Run(() =>
            {
                var box = WpfThread.Wait(doc.Client!.ListPageAnnotationsAsync(0, CancellationToken.None)).Items.Where(i => i.Subtype == 3).ToList();
                s = $"activa={w.IsActive}; foco={Keyboard.FocusedElement?.GetType().Name} {(Keyboard.FocusedElement as FrameworkElement)?.Name}; deshacer={doc.CanUndo} rehacer={doc.CanRedo}; estado=«{((TextBlock)w.FindName("StatusText")).Text}»; cuadros={box.Count}: {string.Join(" / ", box.Select(b => $"«{b.Contents}» {b.Bounds} {b.FontSize} {b.Rgb:X6}"))}";
            });
            return s;
        }
        void Shot(string name) => WpfThread.Run(() => LookTests.Save((FrameworkElement)w.Content, $"lab-{empty}-{panel}-{name}"));
        try
        {
            Thread.Sleep(1500);
            Point at = default, blank = default;
            WpfThread.Run(() =>
            {
                if (panel) { doc.IsSidePanelOpen = true; typeof(MainWindow).GetField("_commentsTab", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(w, true); typeof(MainWindow).GetMethod("ShowCommentsPanel", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, null); WpfThread.Pump(); }
                var page = doc.Pages[0];
                WpfThread.PumpUntil(() => doc.PageAnnotations(page) is not null);
                var element = ((Dictionary<PageViewModel, FrameworkElement>)typeof(MainWindow).GetField("_pageElements", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!)[page];
                var b = doc.PageAnnotations(page)!.Single(i => i.Subtype == 3).Bounds;
                at = element.PointToScreen(new Point((b.X + b.Width / 2) * element.ActualWidth, (b.Y + b.Height / 2) * element.ActualHeight));
                blank = empty == "gris" ? element.PointToScreen(new Point(-40, 200)) : element.PointToScreen(new Point(0.7 * element.ActualWidth, 0.34 * element.ActualHeight));
            });
            Log($"{tag} al abrir: {State()}");
            Shot("1-abierto");
            ClickAt(new Point(at.X, at.Y), 2);
            FreeTextDialog? dialog = null;
            for (int i = 0; i < 60 && dialog is null; i++) { Thread.Sleep(100); dialog = Ui(() => w.OwnedWindows.OfType<FreeTextDialog>().FirstOrDefault(d => d.IsLoaded)); }
            if (dialog is null) { Log($"{tag} NO se abrió el diálogo. {State()}"); Shot("sin-dialogo"); return; }
            Thread.Sleep(400);
            Log($"{tag} diálogo: activa={Who(GetForegroundWindow())}");
            Write(" y cambiado");
            Thread.Sleep(300);
            var ok = Ui(() => { var b = All<Button>(dialog).Single(b => Equals(b.Content, "Guardar cambios")); return b.PointToScreen(new Point(b.ActualWidth / 2, b.ActualHeight / 2)); });
            Log($"{tag} escrito: «{Ui(() => All<TextBox>(dialog).First().Text)}»");
            ClickAt(ok);
            Thread.Sleep(1200);
            Log($"{tag} guardado: {State()}");
            Shot("2-cambiado");
            if (empty != "ninguno") { ClickAt(blank); Thread.Sleep(600); Log($"{tag} clic vacío: {State()}"); }
            for (int round = 1; round <= 2; round++)
            {
                Combo(0x11, 0x5A); Thread.Sleep(1000); Log($"{tag} Ctrl+Z {round}: {State()}"); Shot($"3-z{round}");
                Combo(0x11, 0x59); Thread.Sleep(1000); Log($"{tag} Ctrl+Y {round}: {State()}"); Shot($"4-y{round}");
            }
        }
        finally
        {
            WpfThread.Run(() =>
            {
                foreach (var d in open.ToList()) WpfThread.Wait(d.DisposeAsync().AsTask());
                open.Clear();
                w.Close();
                WpfThread.Pump();
            });
        }
    }
}
