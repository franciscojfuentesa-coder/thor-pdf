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

    /// <summary>Casi no trabaja y no se reconoció ninguna pregunta: puede haber una que no se supo ver.</summary>
    MayNeedAnswer,

    /// <summary>Hace rato que no usa el procesador ni pregunta nada.</summary>
    Idle,
}

/// <summary>
/// Vigila el programa de oficina que abrió THOR. Word pregunta siempre antes de convertir un PDF, aunque se le pida no preguntar, y Windows deja esa ventana detrás de la de
/// THOR: parecía que nada pasaba. Aquí se la busca, se la trae adelante y se distingue trabajar, esperar una respuesta y estar detenido.
/// No basta con conocer el tipo de cada ventana de Office, que cambia entre versiones: con uno desconocido no se avisaba ni se la traía. Office se abre sin ventana, así
/// que cualquiera que quede en pantalla y no sea un documento necesita a la persona.
/// </summary>
/// <param name="process">Solo el que abrió THOR: los demás son de la persona y no se tocan. <see cref="Unknown"/> si no se sabe cuál es.</param>
/// <param name="before">Las ventanas de ese programa que ya estaban en pantalla al empezar: son de la persona.</param>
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

    /// <summary>El programa de oficina, para decirlo por su nombre.</summary>
    public OfficeApp App => app;

    /// <summary>La pregunta que espera respuesta, si hay una.</summary>
    private IntPtr _question;

    /// <summary>Desde cuándo está en pantalla cada ventana de un tipo que no se conoce: una que aparece y se va sola no es una pregunta.</summary>
    private readonly Dictionary<IntPtr, long> _since = [];
    internal static readonly TimeSpan StaysFor = TimeSpan.FromSeconds(1);

    /// <summary>Si la ventana es una pregunta del programa, y no un documento de la persona.</summary>
    internal static bool IsQuestion(string className) => className is "#32770" or "NUIDialog" or "bosa_sdm_msword" or "bosa_sdm_XL9" or "bosa_sdm_Mso96";

    /// <summary>Una ventana donde la persona podría tener un documento suyo. Las que no se conocen cuentan como tales: ante la duda, no se cierra nada.</summary>
    internal static bool IsDocument(string className) => !IsQuestion(className) && className is not ("MsoSplash" or "tooltips_class32" or "MsoCommandBarPopup" or "IME" or "MSCTFIME UI"
        or "MSO_BORDEREFFECT_WINDOW_CLASS" or "SysShadow" or "Net UI Tool Window" or "Net UI Tool Window Layered");

    /// <summary>Las ventanas principales, donde se ven los documentos.</summary>
    private static bool IsMain(string className) => className is "OpusApp" or "XLMAIN" or "PPTFrameClass" or "PP12FrameClass" or "PPTFrame";

    /// <summary>Deja detenida a la ventana de la que depende: es un diálogo, aunque no se conozca su tipo. Un documento nunca es así.</summary>
    private static bool IsModal(IntPtr window) => GetWindow(window, GW_OWNER) is var owner && owner != IntPtr.Zero && !IsWindowEnabled(owner);

    public OfficeState Look(bool bringForward = true)
    {
        if (!Known)
        {
            _question = Asking(WindowsOf(name ?? OfficeConverter.ProcessName(app)));
            if (_question == IntPtr.Zero) return IsSlow(OnAll()) ? OfficeState.MayNeedAnswer : OfficeState.Working;
            _slowAt = Stopwatch.GetTimestamp();
            if (bringForward) KeepForward(_question);
            return OfficeState.NeedsAnswer;
        }
        var used = Cpu(process) + (Reflow is { } reflow ? Cpu(reflow) : TimeSpan.Zero);
        bool slow = IsSlow(used);
        if (used > _used + TimeSpan.FromMilliseconds(30) || _used == TimeSpan.MinValue) (_used, _usedAt) = (used, Stopwatch.GetTimestamp());

        // El conversor de Word también puede preguntar.
        _question = Asking([.. Windows(), .. Reflow is { } converter ? Windows(converter) : []]);
        // Si el que abrió THOR está quieto y no muestra nada, la pregunta puede haber quedado en otro del mismo programa.
        if (_question == IntPtr.Zero && (_elsewhere || Quiet > LooksElsewhere))
        {
            _question = Asking(WindowsOf(name ?? OfficeConverter.ProcessName(app)));
            _elsewhere |= _question != IntPtr.Zero;
        }
        if (_question != IntPtr.Zero)
        {
            _usedAt = _slowAt = Stopwatch.GetTimestamp(); // esperar a la persona no es estar detenido
            if (bringForward) KeepForward(_question);
            return OfficeState.NeedsAnswer;
        }
        return Quiet > QuietFor ? OfficeState.Idle : slow ? OfficeState.MayNeedAnswer : OfficeState.Working;
    }

    /// <summary>Casi sin trabajar durante este tiempo, puede que haya una ventana que no se reconoció: se ofrece mostrarla.</summary>
    internal static readonly TimeSpan MayAskAfter = TimeSpan.FromSeconds(8);
    private TimeSpan _slowUsed = TimeSpan.Zero;
    private long _slowAt = Stopwatch.GetTimestamp();

    /// <summary>Un programa que espera a la persona casi no usa el procesador, pero algo usa: se mira cuánto, y no si es cero.</summary>
    private bool IsSlow(TimeSpan used)
    {
        var elapsed = Stopwatch.GetElapsedTime(_slowAt);
        if (used < _slowUsed || used - _slowUsed > elapsed * 0.03 + TimeSpan.FromMilliseconds(100)) (_slowUsed, _slowAt, elapsed) = (used, Stopwatch.GetTimestamp(), TimeSpan.Zero);
        return elapsed > MayAskAfter;
    }

    /// <summary>Lo que han usado todos los de ese nombre, cuando no se sabe cuál es.</summary>
    private TimeSpan OnAll()
    {
        var sum = Reflow is { } reflow ? Cpu(reflow) : TimeSpan.Zero;
        foreach (var p in Process.GetProcessesByName(name ?? OfficeConverter.ProcessName(app)))
        {
            using (p) sum += Cpu(p.Id);
        }
        return sum;
    }

    private static readonly TimeSpan LooksElsewhere = TimeSpan.FromSeconds(3);
    private bool _elsewhere;

    /// <summary>La ventana que espera a la persona. Las de tipo conocido, enseguida; las demás, si siguen ahí un momento después.</summary>
    private IntPtr Asking(List<(IntPtr Handle, string Class)> windows)
    {
        windows.RemoveAll(w => before?.Contains(w.Handle) == true);
        if (windows.FirstOrDefault(w => IsQuestion(w.Class)).Handle is var known && known != IntPtr.Zero) return known;
        long now = Stopwatch.GetTimestamp();
        IntPtr found = IntPtr.Zero;
        foreach (var (window, type) in windows)
        {
            // Sin saber cuál es el programa que abrió THOR, solo valen los diálogos: lo demás puede ser de la persona.
            if (!IsDocument(type) || IsMain(type) || !IsReadable(window) || (!IsModal(window) && !(Known && OwnerOf(window) is var owner && (owner == process || owner == Reflow)))) continue;
            _since.TryAdd(window, now);
            if (found == IntPtr.Zero && Stopwatch.GetElapsedTime(_since[window]) >= StaysFor) found = window;
        }
        return found;
    }

    /// <summary>Del tamaño de algo que se pueda leer y contestar. Minimizada no tiene su tamaño, pero sigue esperando.</summary>
    private static bool IsReadable(IntPtr window) => IsIconic(window) || GetWindowRect(window, out var r) && r.Right - r.Left >= 160 && r.Bottom - r.Top >= 80;

    /// <summary>
    /// La persona pidió verla con un botón de THOR. Windows solo deja pasar el teclado a otro programa a quien acaba de recibir un clic: este es el momento. También se la
    /// restaura si está minimizada y se la acerca si quedó fuera de las pantallas.
    /// </summary>
    /// <returns>Falso si ya no hay ninguna.</returns>
    public bool Show()
    {
        if (!IsWindow(_question) || !IsWindowVisible(_question)) Look(bringForward: false);
        var shown = _question != IntPtr.Zero ? _question : Any();
        if (shown == IntPtr.Zero) return false;
        _raised.Add(shown);
        if (IsIconic(shown)) ShowWindow(shown, SW_RESTORE);
        if (MonitorFromWindow(shown, 0) == IntPtr.Zero && GetWindowRect(GetForegroundWindow(), out var here) && GetWindowRect(shown, out var r))
        {
            SetWindowPos(shown, IntPtr.Zero, (here.Left + here.Right - r.Right + r.Left) / 2, (here.Top + here.Bottom - r.Bottom + r.Top) / 2, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOZORDER);
        }
        Raise(shown);
        if (!SetForegroundWindow(shown)) FlashWindow(shown, true);
        return true;
    }

    /// <summary>Cualquier ventana nueva del programa que se pueda leer; la principal, solo si no hay otra. Mostrarla no la cambia ni permite cerrarla después.</summary>
    private IntPtr Any() => WindowsOf(name ?? OfficeConverter.ProcessName(app)).Concat(Known ? Windows() : []).Concat(Reflow is { } converter ? Windows(converter) : [])
        .Where(w => before?.Contains(w.Handle) != true && (IsDocument(w.Class) || IsQuestion(w.Class)) && IsReadable(w.Handle))
        .OrderBy(w => IsMain(w.Class)).Select(w => w.Handle).FirstOrDefault();

    /// <summary>
    /// La primera vez, con el teclado. Después, solo si la ventana de THOR volvió a quedar encima: Office a veces la reubica al terminar de dibujarla, o se hizo clic en THOR.
    /// Entonces se la sube sin quitar el teclado, para que siempre se pueda pulsar «Cancelar».
    /// </summary>
    private void KeepForward(IntPtr question)
    {
        // Solo queda fija encima si no bastó con subirla, y nunca sobre un programa que no sea THOR ni Office.
        if (_fixed == question && OwnerOf(GetForegroundWindow()) is var active && active != Environment.ProcessId && active != OwnerOf(question))
        {
            SetWindowPos(question, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            _fixed = IntPtr.Zero;
        }
        if (_raised.Add(question)) BringForward(question);
        else if (_fixed != question && IsCovered(question)) Raise(question);
    }

    private IntPtr _fixed;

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

    /// <summary>Las ventanas que hay en pantalla de todos los programas con ese nombre.</summary>
    internal static HashSet<IntPtr> OnScreen(string name) => [.. WindowsOf(name).Select(w => w.Handle)];

    private static List<(IntPtr Handle, string Class)> WindowsOf(string name)
    {
        var found = new List<(IntPtr, string)>();
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p) found.AddRange(Windows(p.Id));
        }
        return found;
    }

    /// <summary>
    /// Cierra la pregunta como si se hubiera pulsado Cancelar: así Word suelta el documento y termina por su cuenta. Si no se sabe qué programa abrió THOR, solo la que se estaba
    /// mostrando y si es un aviso del propio programa: los demás diálogos pueden ser de un documento de la persona.
    /// </summary>
    public void DismissQuestions()
    {
        if (_question != IntPtr.Zero && OwnerOf(_question) is var owner && owner != process && (owner == Reflow || TitleOf(_question) == $"Microsoft {app}")) PostMessage(_question, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        if (!Known) return;
        foreach (var window in Windows().Where(w => IsQuestion(w.Class) || (IsDocument(w.Class) && !IsMain(w.Class) && IsModal(w.Handle)))) PostMessage(window.Handle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Lo termina, salvo que muestre un documento: la persona pudo abrir el suyo en ese mismo programa.</summary>
    public bool Close()
    {
        bool closed = !Windows().Any(w => IsDocument(w.Class) && !(IsModal(w.Handle) && !IsMain(w.Class))) && Kill(process, OfficeConverter.ProcessName(app));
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
    private void BringForward(IntPtr question)
    {
        // Si no hay ninguna activa (pasa un instante cuando Word abre), tampoco se le quita el teclado a nadie.
        bool here = OwnerOf(GetForegroundWindow()) is var active && (active == Environment.ProcessId || active == 0);
        Raise(question);
        if (here) SetForegroundWindow(question);
        else FlashWindow(question, true);
    }

    /// <summary>Fija encima y se suelta: Windows no deja pasar adelante de otra forma una ventana de otro programa.</summary>
    private void Raise(IntPtr question)
    {
        SetWindowPos(question, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        SetWindowPos(question, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        if (!IsCovered(question)) return;
        SetWindowPos(question, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        _fixed = question;
    }

    private static string TitleOf(IntPtr window)
    {
        var title = new StringBuilder(128);
        _ = GetWindowText(window, title, title.Capacity);
        return title.ToString();
    }

    private static int OwnerOf(IntPtr window)
    {
        _ = GetWindowThreadProcessId(window, out uint owner);
        return (int)owner;
    }

    private const uint WM_CLOSE = 0x0010, SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010, SWP_NOZORDER = 0x0004, GW_OWNER = 4;
    private const int SW_RESTORE = 9;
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
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint which);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint otherwise);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder title, int length);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool FlashWindow(IntPtr window, bool invert);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
