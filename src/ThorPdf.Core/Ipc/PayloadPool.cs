namespace ThorPdf.Core.Ipc;

/// <summary>
/// Reutiliza los búferes grandes de las tramas (páginas dibujadas): cada página de pantalla completa ocupa decenas de
/// MB y, sin reutilizar, cada dibujo dejaba un arreglo así como basura en el montón de objetos grandes, que .NET
/// recoge tarde. Guarda pocos (como mucho 2 por tamaño exacto y 160 MB en total); lo demás se descarta normalmente.
/// </summary>
public static class PayloadPool
{
    public const int MinPooledBytes = 1 << 20;
    private const int MaxPerLength = 2;
    private const long MaxTotalBytes = 160L << 20;

    private static readonly Dictionary<int, Stack<byte[]>> s_free = [];
    private static readonly LinkedList<int> s_order = new(); // tamaños, del usado más recientemente al más antiguo
    private static long s_total;
    private static readonly Lock s_lock = new();

    public static long PooledBytes { get { lock (s_lock) return s_total; } }

    private static long s_lastUse = Environment.TickCount64;

    /// <summary>Tiempo desde que se pidió por última vez un búfer grande (para soltar la reserva si no se usa).</summary>
    public static TimeSpan SinceLastUse => TimeSpan.FromMilliseconds(Environment.TickCount64 - Interlocked.Read(ref s_lastUse));

    /// <summary>Un arreglo de exactamente <paramref name="length"/> bytes (reutilizado si hay uno libre). Su contenido no está limpio.</summary>
    public static byte[] Rent(int length)
    {
        if (length < MinPooledBytes) return new byte[length];
        Interlocked.Exchange(ref s_lastUse, Environment.TickCount64);
        lock (s_lock)
        {
            if (s_free.TryGetValue(length, out var stack) && stack.Count > 0)
            {
                s_total -= length;
                return stack.Pop();
            }
        }
        return GC.AllocateUninitializedArray<byte>(length);
    }

    /// <summary>Devuelve un arreglo que ya no se usará (ni se debe leer después).</summary>
    public static void Return(byte[] array)
    {
        if (array is null || array.Length < MinPooledBytes) return;
        lock (s_lock)
        {
            if (!s_free.TryGetValue(array.Length, out var stack)) s_free[array.Length] = stack = new Stack<byte[]>();
            if (stack.Count >= MaxPerLength) return;
            stack.Push(array);
            s_total += array.Length;
            s_order.Remove(array.Length);
            s_order.AddFirst(array.Length);
            while (s_total > MaxTotalBytes && s_order.Last is { } oldest)
            {
                var old = s_free[oldest.Value];
                while (old.Count > 0 && s_total > MaxTotalBytes)
                {
                    old.Pop();
                    s_total -= oldest.Value;
                }
                if (old.Count == 0)
                {
                    s_free.Remove(oldest.Value);
                    s_order.RemoveLast();
                }
            }
        }
    }

    /// <summary>
    /// Suelta todo lo guardado: cuando Windows tiene poca memoria libre, al cerrar el último documento o tras un rato
    /// sin dibujar páginas.
    /// </summary>
    public static void Clear()
    {
        lock (s_lock)
        {
            s_free.Clear();
            s_order.Clear();
            s_total = 0;
        }
    }
}
