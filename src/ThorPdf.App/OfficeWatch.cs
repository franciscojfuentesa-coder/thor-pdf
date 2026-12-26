using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ThorPdf.App;

/// <summary>Qué está haciendo el programa de oficina.</summary>
public enum OfficeState
{
    Working,

    /// <summary>Tiene una pregunta en pantalla: nada avanza hasta que la persona la conteste.</summary>
    NeedsAnswer,

    /// <summary>Hace rato que no usa el procesador ni pregunta nada.</summary>
    Idle,
}

/// <summary>
/// Vigila el programa de oficina que abrió THOR. Word pregunta siempre antes de convertir un PDF, aunque se le pida no preguntar, y Windows deja esa ventana detrás de la de
/// THOR: parecía que nada pasaba. Aquí se la busca, se la trae adelante y se distingue trabajar, esperar una respuesta y estar detenido.
/// </summary>
/// <param name="process">Solo el que abrió THOR: los demás son de la persona y no se tocan. <see cref="Unknown"/> si no se sabe cuál es.</param>
/// <param name="before">Las preguntas que ya estaban en pantalla al empezar. Solo importan si no se sabe cuál es el programa.</param>
/// <param name="name">El nombre del programa, si no es el de <paramref name="app"/> (en las pruebas).</param>
internal sealed class OfficeWatch(int process, OfficeApp app, IReadOnlySet<IntPtr>? before = null, string? name = null)
{
    internal const int Unknown = -1;

    /// <summary>Si se sabe cuál abrió THOR. Si no, no se mide ni se cierra nada.</summary>
    public bool Known => process != Unknown;

    /// <summary>Sin usar el procesador durante este tiempo, y sin preguntar nada, se avisa.</summary>
    internal static readonly TimeSpan QuietFor = TimeSpan.FromSeconds(45);

    private readonly HashSet<IntPtr> _raised = [];
    private TimeSpan _used = TimeSpan.MinValue;
    private long _usedAt = Stopwatch.GetTimestamp();

    /// <summary>El conversor de PDF de Word es un programa aparte, y es el que trabaja la mayor parte del tiempo.</summary>
    internal const string ReflowProcess = "PDFREFLOW";

    /// <summary>El conversor que apareció después de empezar, si es uno solo.</summary>
    public int? Reflow { get; set; }

    /// <summary>Cuánto lleva sin dar señales de trabajo.</summary>
    public TimeSpan Quiet => Stopwatch.GetElapsedTime(_usedAt);

    /// <summary>Si la ventana es una pregunta del programa, y no un documento de la persona.</summary>
    internal static bool IsQuestion(string className) => className is "#32770" or "NUIDialog" or "bosa_sdm_msword" or "bosa_sdm_XL9" or "bosa_sdm_Mso96";

    /// <summary>Una ventana donde la persona podría tener un documento suyo. Las que no se conocen cuentan como tales: ante la duda, no se cierra nada.</summary>
    internal static bool IsDocument(string className) => !IsQuestion(className) && className is not ("MsoSplash" or "tooltips_class32" or "MsoCommandBarPopup" or "IME" or "MSCTFIME UI");

    public OfficeState Look(bool bringForward = true)
    {
        if (!Known)
        {
            var asking = Questions(name ?? OfficeConverter.ProcessName(app)).FirstOrDefault(q => before?.Contains(q) != true);
            if (asking == IntPtr.Zero) return OfficeState.Working;
            if (bringForward) KeepForward(asking);
            return OfficeState.NeedsAnswer;
        }
        var used = Cpu(process) + (Reflow is { } reflow ? Cpu(reflow) : TimeSpan.Zero);
        if (used > _used + TimeSpan.FromMilliseconds(30) || _used == TimeSpan.MinValue) (_used, _usedAt) = (used, Stopwatch.GetTimestamp());

        if (Windows().FirstOrDefault(w => IsQuestion(w.Class)).Handle is var question && question != IntPtr.Zero)
        {
            _usedAt = Stopwatch.GetTimestamp(); // esperar a la persona no es estar detenido
            if (bringForward) KeepForward(question);
            return OfficeState.NeedsAnswer;
        }
        return Quiet > QuietFor ? OfficeState.Idle : OfficeState.Working;
    }

    /// <summary>
    /// La primera vez, con el teclado. Después, solo si la ventana de THOR volvió a quedar encima: Office a veces la reubica al terminar de dibujarla, o se hizo clic en THOR.
    /// Entonces se la sube sin quitar el teclado, para que siempre se pueda pulsar «Cancelar».
    /// </summary>
    private void KeepForward(IntPtr question)
    {
        if (_raised.Add(question)) BringForward(question);
        else if (IsCovered(question)) Raise(question);
    }

    /// <summary>Si alguna ventana de THOR está por encima. Las de Windows van de adelante hacia atrás.</summary>
    internal static bool IsCovered(IntPtr question)
    {
        bool covered = false;
        EnumWindows((window, param) =>
        {
            if (window == question) return false;
            _ = GetWindowThreadProcessId(window, out uint owner);
            if (owner != Environment.ProcessId || !IsWindowVisible(window) || IsIconic(window) || (GetWindowLong(window, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0) return true;
            covered = GetWindowRect(window, out var r) && r.Right > r.Left && r.Bottom > r.Top;
            return !covered;
        }, IntPtr.Zero);
        return covered;
    }

    /// <summary>Las preguntas que hay en pantalla de todos los programas con ese nombre.</summary>
    internal static HashSet<IntPtr> Questions(string name)
    {
        var found = new HashSet<IntPtr>();
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p) found.UnionWith(Windows(p.Id).Where(w => IsQuestion(w.Class)).Select(w => w.Handle));
        }
        return found;
    }

    /// <summary>Cierra la pregunta como si se hubiera pulsado Cancelar: así Word suelta el documento y termina por su cuenta.</summary>
    public void DismissQuestions()
    {
        foreach (var window in Windows().Where(w => IsQuestion(w.Class))) PostMessage(window.Handle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Lo termina, salvo que muestre un documento: la persona pudo abrir el suyo en ese mismo programa.</summary>
    public bool Close()
    {
        bool closed = !Windows().Any(w => IsDocument(w.Class)) && Kill(process, OfficeConverter.ProcessName(app));
        if (closed && Reflow is { } reflow) Kill(reflow, ReflowProcess);
        return closed;
    }

    private static bool Kill(int id, string name)
    {
        try
        {
            using var p = Process.GetProcessById(id);
            if (!p.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase)) return false; // Windows reutiliza los números
            p.Kill();
            return p.WaitForExit(5000);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static TimeSpan Cpu(int id)
    {
        try
        {
            using var p = Process.GetProcessById(id);
            return p.TotalProcessorTime;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return TimeSpan.Zero;
        }
    }

    private List<(IntPtr Handle, string Class)> Windows() => Windows(process);

    private static List<(IntPtr Handle, string Class)> Windows(int process)
    {
        var found = new List<(IntPtr, string)>();
        EnumWindows((window, param) =>
        {
            _ = GetWindowThreadProcessId(window, out uint owner);
            if (owner == process && IsWindowVisible(window) && GetWindowRect(window, out var r) && r.Right > r.Left && r.Bottom > r.Top)
            {
                var name = new StringBuilder(128);
                _ = GetClassName(window, name, name.Capacity);
                found.Add((window, name.ToString()));
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>
    /// Encima de THOR siempre. El teclado, solo si se estaba usando THOR: quien se fue a otro programa no quiere que una ventana le salte mientras escribe; a THOR se le
    /// enciende el botón de la barra de tareas.
    /// </summary>
    private static void BringForward(IntPtr question)
    {
        _ = GetWindowThreadProcessId(GetForegroundWindow(), out uint active);
        bool here = active == Environment.ProcessId;
        Raise(question);
        if (here) SetForegroundWindow(question);
        else FlashWindow(question, true);
    }

    /// <summary>Fija encima y se suelta: Windows no deja pasar adelante de otra forma una ventana de otro programa.</summary>
    private static void Raise(IntPtr question)
    {
        SetWindowPos(question, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        SetWindowPos(question, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private const uint WM_CLOSE = 0x0010, SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010;
    private const int GWL_EXSTYLE = -20, WS_EX_TOPMOST = 0x8;
    private static readonly IntPtr HWND_TOPMOST = -1, HWND_NOTOPMOST = -2;

    private delegate bool WindowFound(IntPtr window, IntPtr state);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowFound found, IntPtr state);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int length);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool FlashWindow(IntPtr window, bool invert);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
