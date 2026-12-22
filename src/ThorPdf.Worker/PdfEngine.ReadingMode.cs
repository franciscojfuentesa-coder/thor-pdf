using System.Runtime.CompilerServices;
using ThorPdf.Core.Ipc;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

/// <summary>
/// Modos de lectura (sepia, gris suave, oscuro): cambian los píxeles ya dibujados de una página que se va a mostrar, en su
/// mismo búfer. El documento no se toca, y todo lo demás (imprimir, exportar, OCR, comprimir…) pide el modo original.
/// </summary>
internal sealed partial class PdfEngine
{
    // Papel y tinta del modo oscuro: ni negro ni blanco puros, que cansan más la vista.
    private const int DarkPaper = 0x1E, DarkInk = 0xE4;

    private static unsafe void ApplyReadingMode(IntPtr page, uint* pixels, int width, int height, int rotation, ReadingMode mode)
    {
        switch (mode)
        {
            case ReadingMode.Sepia: Tint(pixels, width * height, 0xF6, 0xEC, 0xD9); break;
            case ReadingMode.Gray: Tint(pixels, width * height, 0xE3, 0xE5, 0xE8); break;
            case ReadingMode.Dark: Darken(page, pixels, width, height, rotation); break;
        }
    }

    /// <summary>El blanco toma el color del papel y el negro sigue negro, como al imprimir sobre papel de color.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static unsafe void Tint(uint* pixels, int count, int r, int g, int b)
    {
        Span<byte> lr = stackalloc byte[256], lg = stackalloc byte[256], lb = stackalloc byte[256];
        for (int i = 0; i < 256; i++)
        {
            lr[i] = (byte)(i * r / 255);
            lg[i] = (byte)(i * g / 255);
            lb[i] = (byte)(i * b / 255);
        }
        for (int i = 0; i < count; i++)
        {
            uint p = pixels[i];
            pixels[i] = 0xFF000000 | ((uint)lr[(int)(p >> 16) & 0xFF] << 16) | ((uint)lg[(int)(p >> 8) & 0xFF] << 8) | lb[(int)p & 0xFF];
        }
    }

    /// <summary>Oscuro: papel oscuro y texto claro, sin tocar las fotografías e ilustraciones.</summary>
    private static unsafe void Darken(IntPtr page, uint* pixels, int width, int height, int rotation)
    {
        var keep = PhotoAreas(page, pixels, width, height, rotation);
        if (IsAlreadyDark(pixels, width, height, keep)) return;
        if (keep.Count == 0)
        {
            Darken(pixels, width * height);
            return;
        }
        for (int y = 0; y < height; y++)
        {
            uint* row = pixels + (long)y * width;
            int x = 0;
            while (x < width)
            {
                // ¿Dónde empieza la próxima foto en esta fila, y hasta dónde llega si ya estamos en una?
                int next = width, inside = -1;
                foreach (var r in keep)
                {
                    if (y < r.Top || y >= r.Bottom || r.Right <= x) continue;
                    if (r.Left <= x) inside = Math.Max(inside, r.Right);
                    else next = Math.Min(next, r.Left);
                }
                if (inside > x) { x = inside; continue; }
                Darken(row + x, next - x);
                x = next;
            }
        }
    }

    /// <summary>
    /// La página ya tiene fondo oscuro (una portada, una lámina, una presentación): invertirla la volvería clara. Se mira
    /// lo que no es fotografía; si casi todo lo es, no hay nada que oscurecer.
    /// </summary>
    private static unsafe bool IsAlreadyDark(uint* pixels, int width, int height, List<Area> photos)
    {
        int stepX = Math.Max(1, width / 100), stepY = Math.Max(1, height / 140), total = 0, dark = 0, all = 0;
        for (int y = stepY / 2; y < height; y += stepY)
        {
            for (int x = stepX / 2; x < width; x += stepX)
            {
                all++;
                bool photo = false;
                foreach (var a in photos) photo |= x >= a.Left && x < a.Right && y >= a.Top && y < a.Bottom;
                if (photo) continue;
                uint p = pixels[(long)y * width + x];
                total++;
                if (54 * ((p >> 16) & 0xFF) + 183 * ((p >> 8) & 0xFF) + 19 * (p & 0xFF) < 100 << 8) dark++;
            }
        }
        return total > all / 50 && dark > total * 0.6;
    }

    /// <summary>Nivel de salida para cada claridad de entrada, de -255 a 510 (lo que puede dar el desplazamiento).</summary>
    private static readonly byte[] s_levels = [.. Enumerable.Range(-255, 766).Select(v => (byte)(DarkPaper + Math.Clamp(v, 0, 255) * (DarkInk - DarkPaper) / 255))];

    /// <summary>
    /// Invierte la claridad (no los colores): un título rojo queda rojo claro, y un resaltado amarillo, amarillo oscuro.
    /// Los tramos de un mismo color (casi toda la página) se calculan una sola vez.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)] // rápido desde la primera página, sin esperar a que .NET lo optimice
    private static unsafe void Darken(uint* pixels, int count)
    {
        fixed (byte* table = s_levels)
        {
            byte* level = table + 255;
            uint last = 0xFFFFFFFF, output = 0;
            for (int i = 0; i < count; i++)
            {
                uint p = pixels[i] & 0xFFFFFF;
                if (p != last)
                {
                    int r = (int)(p >> 16), g = (int)(p >> 8) & 0xFF, b = (int)p & 0xFF;
                    int shift = 255 - 2 * ((54 * r + 183 * g + 19 * b) >> 8);
                    last = p;
                    output = 0xFF000000 | ((uint)level[r + shift] << 16) | ((uint)level[g + shift] << 8) | level[b + shift];
                }
                pixels[i] = output;
            }
        }
    }

    private readonly record struct Area(int Left, int Top, int Right, int Bottom);

    /// <summary>
    /// Zonas de la página con fotografías o ilustraciones. Una imagen que es casi toda papel blanco con tinta (una página
    /// escaneada, una fórmula) no cuenta: se oscurece como el texto, o el modo oscuro no serviría para escaneos.
    /// </summary>
    private static unsafe List<Area> PhotoAreas(IntPtr page, uint* pixels, int width, int height, int rotation)
    {
        var areas = new List<Area>();
        int budget = 20_000; // objetos que se miran como mucho: una página hostil no puede demorar el dibujo
        for (int i = 0, n = FPDFPage_CountObjects(page); i < n && budget > 0 && areas.Count < 200; i++)
        {
            Visit(FPDFPage_GetObject(page, i), new FS_MATRIX { A = 1, D = 1 }, 0);
        }
        return areas;

        void Visit(IntPtr obj, FS_MATRIX outer, int depth)
        {
            if (obj == IntPtr.Zero || --budget <= 0 || areas.Count >= 200) return;
            int type = FPDFPageObj_GetType(obj);
            if (type == FPDF_PAGEOBJ_FORM && depth < 6)
            {
                if (FPDFPageObj_GetMatrix(obj, out var m) == 0) return;
                var inner = new FS_MATRIX
                {
                    A = m.A * outer.A + m.B * outer.C, B = m.A * outer.B + m.B * outer.D,
                    C = m.C * outer.A + m.D * outer.C, D = m.C * outer.B + m.D * outer.D,
                    E = m.E * outer.A + m.F * outer.C + outer.E, F = m.E * outer.B + m.F * outer.D + outer.F,
                };
                for (int i = 0, n = FPDFFormObj_CountObjects(obj); i < n && budget > 0; i++) Visit(FPDFFormObj_GetObject(obj, (uint)i), inner, depth + 1);
                return;
            }
            if (type != FPDF_PAGEOBJ_IMAGE || FPDFPageObj_GetBounds(obj, out float left, out float bottom, out float right, out float top) == 0) return;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
            foreach (var (px, py) in new[] { (left, bottom), (right, bottom), (left, top), (right, top) })
            {
                double ux = px * outer.A + py * outer.C + outer.E, uy = px * outer.B + py * outer.D + outer.F;
                if (!double.IsFinite(ux) || !double.IsFinite(uy)) return;
                if (FPDF_PageToDevice(page, 0, 0, width, height, rotation, ux, uy, out int dx, out int dy) == 0) return;
                x0 = Math.Min(x0, dx); y0 = Math.Min(y0, dy); x1 = Math.Max(x1, dx); y1 = Math.Max(y1, dy);
            }
            var area = new Area(Math.Max(0, x0), Math.Max(0, y0), Math.Min(width, x1), Math.Min(height, y1));
            if (area.Right - area.Left < 8 || area.Bottom - area.Top < 8) return;
            if (LooksLikePhoto(pixels, width, area)) areas.Add(area);
        }
    }

    private static unsafe bool LooksLikePhoto(uint* pixels, int width, Area a)
    {
        int stepX = Math.Max(1, (a.Right - a.Left) / 96), stepY = Math.Max(1, (a.Bottom - a.Top) / 96);
        int total = 0, paper = 0, color = 0;
        for (int y = a.Top + stepY / 2; y < a.Bottom; y += stepY)
        {
            for (int x = a.Left + stepX / 2; x < a.Right; x += stepX)
            {
                uint p = pixels[(long)y * width + x];
                int r = (int)(p >> 16) & 0xFF, g = (int)(p >> 8) & 0xFF, b = (int)p & 0xFF;
                int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                total++;
                if (max - min > 48) color++;
                else if (min > 195) paper++;
            }
        }
        return total > 0 && (paper < total * 0.55 || color > total * 0.12);
    }
}
