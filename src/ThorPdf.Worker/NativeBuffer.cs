using System.Buffers;
using System.Runtime.InteropServices;

namespace ThorPdf.Worker;

/// <summary>
/// Bloque de memoria nativa con un PDF guardado (copia para deshacer o documento a enviar). Se puede enviar tal cual
/// como <see cref="Memory{T}"/> sin copiarlo al montón administrado: con PDF de cientos de MB, cada copia de más
/// acercaba el motor a su límite de memoria.
/// </summary>
internal sealed unsafe class NativeBuffer(IntPtr pointer, nuint length) : MemoryManager<byte>
{
    public IntPtr Pointer { get; private set; } = pointer;
    public nuint Length { get; } = length;

    /// <summary>Entrega el bloque (quien lo recibe pasa a ser su dueño).</summary>
    public IntPtr Take()
    {
        IntPtr p = Pointer;
        Pointer = IntPtr.Zero;
        return p;
    }

    public override Span<byte> GetSpan() =>
        Pointer == IntPtr.Zero ? throw new ObjectDisposedException(nameof(NativeBuffer)) : new Span<byte>((void*)Pointer, checked((int)Length));

    public override MemoryHandle Pin(int elementIndex = 0) => new((byte*)Pointer + elementIndex);

    public override void Unpin()
    {
    }

    protected override void Dispose(bool disposing)
    {
        if (Pointer != IntPtr.Zero) Marshal.FreeHGlobal(Pointer);
        Pointer = IntPtr.Zero;
    }
}
