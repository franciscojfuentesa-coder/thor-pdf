using System.Runtime.InteropServices;
using System.Windows;

namespace ThorPdf.App.Tests;

/// <summary>
/// El ratón y el teclado como los recibe Windows, y no eventos levantados dentro de la ventana: así cuentan también qué programa está activo, dónde está el teclado y qué pasa si se
/// pulsa algo mientras THOR está ocupado. Se usa desde fuera del hilo de la ventana, como una persona.
/// </summary>
internal static class RealInput
{
    public const ushort Control = 0x11, Y = 0x59, Z = 0x5A;

    public static void Click(Point at, int times = 1)
    {
        SetCursorPos((int)at.X, (int)at.Y);
        Thread.Sleep(80);
        for (int i = 0; i < times; i++)
        {
            Send(new Input { Type = 0, Data = new Data { Mouse = new MouseData { Flags = 2 } } });
            Thread.Sleep(20);
            Send(new Input { Type = 0, Data = new Data { Mouse = new MouseData { Flags = 4 } } });
            Thread.Sleep(40);
        }
    }

    /// <param name="repeat">Cuántas veces la repite Windows por mantenerla apretada.</param>
    public static void WithControl(ushort key, int repeat = 1)
    {
        Key(Control, 0, 0);
        for (int i = 0; i < repeat; i++)
        {
            Key(key, 0, 0);
            Thread.Sleep(30);
        }
        Key(key, 0, 2);
        Key(Control, 0, 2);
    }

    public static void Write(string text)
    {
        foreach (char c in text)
        {
            Key(0, c, 4);
            Key(0, c, 4 | 2);
            Thread.Sleep(10);
        }
    }

    public static int ActiveProcess()
    {
        _ = GetWindowThreadProcessId(GetForegroundWindow(), out uint active);
        return (int)active;
    }

    private static void Key(ushort key, ushort letter, uint flags) => Send(new Input { Type = 1, Data = new Data { Key = new KeyData { Key = key, Scan = letter, Flags = flags } } });

    private static void Send(Input input)
    {
        if (SendInput(1, [input], Marshal.SizeOf<Input>()) != 1) throw new InvalidOperationException("Windows no aceptó la entrada.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseData
    {
        public int X, Y;
        public uint Wheel, Flags, Time;
        public IntPtr Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyData
    {
        public ushort Key, Scan;
        public uint Flags, Time;
        public IntPtr Extra;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct Data
    {
        [FieldOffset(0)] public MouseData Mouse;
        [FieldOffset(0)] public KeyData Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public Data Data;
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
}
