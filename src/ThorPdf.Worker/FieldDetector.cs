using ThorPdf.Core.Ipc;

namespace ThorPdf.Worker;

/// <summary>
/// Busca en una página dibujada (máscara de píxeles oscuros) los recuadros, casillas, líneas para escribir y círculos
/// de un formulario impreso o escaneado. Solo trabaja con píxeles: no lee ni ejecuta nada del documento.
/// </summary>
/// <remarks>
/// 1. Líneas horizontales y verticales finas (las gruesas son bloques de color y se descartan).
/// 2. Rectángulos: dos horizontales con los mismos extremos unidas por dos verticales, vacíos por dentro y sin otro
///    rectángulo dentro. Cuadrados pequeños → casilla; el resto → campo de texto.
/// 3. Líneas sueltas largas con espacio libre encima y algo escrito a la izquierda → campo de texto sobre la línea.
/// 4. Círculos pequeños aislados (anillo) → opción.
/// </remarks>
internal sealed class FieldDetector
{
    internal readonly record struct Box(FormFieldKind Kind, int X0, int Y0, int X1, int Y1);

    private readonly bool[] _dark;
    private readonly bool[] _blob; // máscara más estricta para los círculos (los bordes claros no los unen)
    private readonly int _w, _h;
    private readonly double _s; // píxeles por punto PDF
    private readonly int[] _integral; // suma acumulada de píxeles oscuros

    public FieldDetector(bool[] dark, int width, int height, double pixelsPerPoint, bool[]? blob = null)
    {
        _dark = dark;
        _blob = blob ?? dark;
        _w = width;
        _h = height;
        _s = pixelsPerPoint;
        _integral = new int[(width + 1) * (height + 1)];
        for (int y = 0; y < height; y++)
        {
            int row = 0;
            for (int x = 0; x < width; x++)
            {
                if (dark[y * width + x]) row++;
                _integral[(y + 1) * (width + 1) + x + 1] = _integral[y * (width + 1) + x + 1] + row;
            }
        }
    }

    private int Pt(double points) => Math.Max(1, (int)Math.Round(points * _s));

    /// <summary>Píxeles oscuros en el rectángulo [x0,x1) × [y0,y1) (recortado a la página).</summary>
    private int Count(int x0, int y0, int x1, int y1)
    {
        x0 = Math.Clamp(x0, 0, _w); x1 = Math.Clamp(x1, 0, _w);
        y0 = Math.Clamp(y0, 0, _h); y1 = Math.Clamp(y1, 0, _h);
        if (x1 <= x0 || y1 <= y0) return 0;
        int W = _w + 1;
        return _integral[y1 * W + x1] - _integral[y0 * W + x1] - _integral[y1 * W + x0] + _integral[y0 * W + x0];
    }

    private double Density(int x0, int y0, int x1, int y1)
    {
        long area = (long)Math.Max(0, Math.Min(x1, _w) - Math.Max(x0, 0)) * Math.Max(0, Math.Min(y1, _h) - Math.Max(y0, 0));
        return area <= 0 ? 0 : Count(x0, y0, x1, y1) / (double)area;
    }

    private readonly record struct HLine(int X0, int X1, int Y0, int Y1);
    private readonly record struct VLine(int Y0, int Y1, int X0, int X1);

    public List<Box> Run(int maxResults)
    {
        int minRun = Pt(5);
        int maxThick = Math.Max(4, Pt(2.2));
        var hl = HorizontalLines(minRun, maxThick);
        var vl = VerticalLines(minRun, maxThick);
        var results = new List<Box>();

        var rects = Rectangles(hl, vl);
        var usedH = new HashSet<int>();
        foreach (var (box, top, bottom) in rects)
        {
            results.Add(box);
            usedH.Add(top);
            usedH.Add(bottom);
        }
        results.AddRange(UnderlineFields(hl, vl, usedH, results));
        results.AddRange(Circles());

        // Orden de lectura: de arriba abajo y de izquierda a derecha (con tolerancia de una fila).
        int band = Pt(6);
        results.Sort((a, b) =>
        {
            int ca = (a.Y0 + a.Y1) / 2 / band, cb = (b.Y0 + b.Y1) / 2 / band;
            return ca != cb ? ca.CompareTo(cb) : a.X0.CompareTo(b.X0);
        });
        return results.Count > maxResults ? results.GetRange(0, maxResults) : results;
    }

    private List<HLine> HorizontalLines(int minRun, int maxThick)
    {
        // Tramos por fila, luego unidos con los de las filas siguientes que tengan los mismos extremos.
        var open = new List<(int X0, int X1, int Y0, int Y1)>();
        var done = new List<HLine>();
        for (int y = 0; y < _h; y++)
        {
            var runs = new List<(int, int)>();
            int x = 0;
            while (x < _w)
            {
                if (!_dark[y * _w + x]) { x++; continue; }
                int start = x;
                while (x < _w && _dark[y * _w + x]) x++;
                if (x - start >= minRun) runs.Add((start, x - 1));
            }
            var next = new List<(int X0, int X1, int Y0, int Y1)>();
            var matched = new bool[open.Count];
            foreach (var (a, b) in runs)
            {
                int k = open.FindIndex(o => Math.Abs(o.X0 - a) <= 2 && Math.Abs(o.X1 - b) <= 2);
                if (k >= 0 && !matched[k])
                {
                    matched[k] = true;
                    var o = open[k];
                    next.Add((Math.Min(o.X0, a), Math.Max(o.X1, b), o.Y0, y));
                }
                else next.Add((a, b, y, y));
            }
            for (int i = 0; i < open.Count; i++)
            {
                if (matched[i]) continue;
                var o = open[i];
                if (o.Y1 - o.Y0 + 1 <= maxThick) done.Add(new HLine(o.X0, o.X1, o.Y0, o.Y1));
            }
            open = next;
            if (done.Count > 20_000) break; // página llena de trazos: no es un formulario
        }
        foreach (var o in open) if (o.Y1 - o.Y0 + 1 <= maxThick) done.Add(new HLine(o.X0, o.X1, o.Y0, o.Y1));
        return done;
    }

    private List<VLine> VerticalLines(int minRun, int maxThick)
    {
        var open = new List<(int Y0, int Y1, int X0, int X1)>();
        var done = new List<VLine>();
        for (int x = 0; x < _w; x++)
        {
            var runs = new List<(int, int)>();
            int y = 0;
            while (y < _h)
            {
                if (!_dark[y * _w + x]) { y++; continue; }
                int start = y;
                while (y < _h && _dark[y * _w + x]) y++;
                if (y - start >= minRun) runs.Add((start, y - 1));
            }
            var next = new List<(int Y0, int Y1, int X0, int X1)>();
            var matched = new bool[open.Count];
            foreach (var (a, b) in runs)
            {
                int k = open.FindIndex(o => Math.Abs(o.Y0 - a) <= 2 && Math.Abs(o.Y1 - b) <= 2);
                if (k >= 0 && !matched[k])
                {
                    matched[k] = true;
                    var o = open[k];
                    next.Add((Math.Min(o.Y0, a), Math.Max(o.Y1, b), o.X0, x));
                }
                else next.Add((a, b, x, x));
            }
            for (int i = 0; i < open.Count; i++)
            {
                if (matched[i]) continue;
                var o = open[i];
                if (o.X1 - o.X0 + 1 <= maxThick) done.Add(new VLine(o.Y0, o.Y1, o.X0, o.X1));
            }
            open = next;
            if (done.Count > 20_000) break;
        }
        foreach (var o in open) if (o.X1 - o.X0 + 1 <= maxThick) done.Add(new VLine(o.Y0, o.Y1, o.X0, o.X1));
        return done;
    }

    private List<(Box Box, int Top, int Bottom)> Rectangles(List<HLine> hl, List<VLine> vl)
    {
        int tol = Math.Max(3, Pt(1.5));
        int minSide = Pt(5);
        var found = new List<(Box Box, int Top, int Bottom)>();
        var order = Enumerable.Range(0, hl.Count).OrderBy(i => hl[i].Y0).ToArray();
        for (int ai = 0; ai < order.Length; ai++)
        {
            var a = hl[order[ai]];
            for (int bi = ai + 1; bi < order.Length; bi++)
            {
                var b = hl[order[bi]];
                int height = b.Y1 - a.Y0;
                if (b.Y0 - a.Y1 < minSide - 2) continue;
                if (height > Pt(400)) break;
                if (Math.Abs(a.X0 - b.X0) > tol || Math.Abs(a.X1 - b.X1) > tol) continue;
                int x0 = Math.Min(a.X0, b.X0), x1 = Math.Max(a.X1, b.X1);
                if (!HasVertical(vl, x0, a.Y0, b.Y1, tol) || !HasVertical(vl, x1, a.Y0, b.Y1, tol)) continue;
                // Una fila de tabla: las verticales interiores la dividen en celdas, cada una se revisa por separado.
                var edges = vl.Where(v => v.X0 > x0 + tol && v.X1 < x1 - tol && v.Y0 <= a.Y1 + tol && v.Y1 >= b.Y0 - tol)
                    .Select(v => (v.X0 + v.X1) / 2).Distinct().OrderBy(x => x).ToList();
                edges.Insert(0, x0);
                edges.Add(x1);
                int inset = Math.Max(3, Pt(1.5));
                for (int c = 0; c + 1 < edges.Count; c++)
                {
                    int cx0 = edges[c], cx1 = edges[c + 1];
                    // Vacío por dentro: una celda con texto no es un campo.
                    if (Density(cx0 + inset, a.Y1 + inset, cx1 - inset + 1, b.Y0 - inset + 1) > 0.004) continue;
                    double wPt = (cx1 - cx0) / _s, hPt = (b.Y1 - a.Y0) / _s;
                    FormFieldKind? kind = null;
                    if (wPt <= 30 && hPt <= 30 && wPt >= 5 && hPt >= 5 && wPt / hPt is > 0.7 and < 1.4) kind = FormFieldKind.CheckBox;
                    else if (hPt >= 8 && wPt >= 30 && wPt >= 1.6 * hPt) kind = FormFieldKind.Text;
                    else if (hPt > 40 && wPt >= 60) kind = FormFieldKind.Text; // recuadro grande para comentarios
                    // Una casilla está separada del texto; la «Q» u «O» de una palabra tiene letras pegadas.
                    if (kind == FormFieldKind.CheckBox)
                    {
                        int gap = Math.Max(2, (int)(0.3 * (cx1 - cx0)));
                        if (Count(cx1 + 2, a.Y0, cx1 + 2 + gap, b.Y1 + 1) > 0 || Count(cx0 - 1 - gap, a.Y0, cx0 - 1, b.Y1 + 1) > 0) continue;
                    }
                    if (kind is { } k) found.Add((new Box(k, cx0, a.Y0, cx1, b.Y1), order[ai], order[bi]));
                }
                break; // el primer cierre por debajo es el recuadro (o la fila) de esta línea
            }
        }
        // Un recuadro que contiene otro (tabla vista entera) no es un campo.
        return found.Where(r => !found.Any(o => o.Box != r.Box &&
            o.Box.X0 >= r.Box.X0 - 1 && o.Box.X1 <= r.Box.X1 + 1 && o.Box.Y0 >= r.Box.Y0 - 1 && o.Box.Y1 <= r.Box.Y1 + 1)).ToList();
    }

    private static bool HasVertical(List<VLine> vl, int x, int y0, int y1, int tol) =>
        vl.Any(v => Math.Abs((v.X0 + v.X1) / 2 - x) <= tol && v.Y0 <= y0 + tol && v.Y1 >= y1 - tol);

    private IEnumerable<Box> UnderlineFields(List<HLine> hl, List<VLine> vl, HashSet<int> used, List<Box> rects)
    {
        int tol = Math.Max(3, Pt(1.5));
        for (int i = 0; i < hl.Count; i++)
        {
            if (used.Contains(i)) continue;
            var l = hl[i];
            if (l.X1 - l.X0 < Pt(60) || l.Y1 - l.Y0 + 1 > Math.Max(3, Pt(1.2))) continue;
            // Parte de una tabla: alguna vertical toca sus extremos.
            if (vl.Any(v => (Math.Abs(v.X0 - l.X0) <= tol || Math.Abs(v.X1 - l.X1) <= tol) && v.Y0 <= l.Y1 + tol && v.Y1 >= l.Y0 - tol)) continue;
            int top = l.Y0 - Pt(15);
            if (top < 0) continue;
            if (Density(l.X0 + 2, top, l.X1 - 1, l.Y0 - 1) > 0.002) continue; // algo escrito encima: es un subrayado
            if (Count(l.X0 - Pt(150), top, l.X0 - 2, l.Y0) < Pt(4)) continue; // sin texto a la izquierda: decoración
            var box = new Box(FormFieldKind.Text, l.X0, top, l.X1, l.Y0 - 1);
            if (rects.Any(r => r.X0 < box.X1 && box.X0 < r.X1 && r.Y0 < box.Y1 && box.Y0 < r.Y1)) continue;
            yield return box;
        }
    }

    private IEnumerable<Box> Circles()
    {
        int minD = Pt(5.5), maxD = Pt(22); // más chico que eso suele ser una letra «o»
        // Componentes conexos de píxeles oscuros (8 vecinos), solo los de tamaño de una opción.
        var label = new int[_w * _h];
        var stack = new Stack<int>();
        int next = 0;
        for (int start = 0; start < label.Length; start++)
        {
            if (!_blob[start] || label[start] != 0) continue;
            next++;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1, count = 0;
            bool tooBig = false;
            stack.Push(start);
            label[start] = next;
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                int px = p % _w, py = p / _w;
                count++;
                if (px < x0) x0 = px;
                if (px > x1) x1 = px;
                if (py < y0) y0 = py;
                if (py > y1) y1 = py;
                if (x1 - x0 > maxD * 2 || y1 - y0 > maxD * 2) tooBig = true;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int ny = py + dy;
                    if (ny < 0 || ny >= _h) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = px + dx;
                        if (nx < 0 || nx >= _w) continue;
                        int q = ny * _w + nx;
                        if (_blob[q] && label[q] == 0)
                        {
                            label[q] = next;
                            stack.Push(q);
                        }
                    }
                }
            }
            if (tooBig) continue;
            int w = x1 - x0 + 1, h = y1 - y0 + 1;
            if (w < minD || h < minD || w > maxD || h > maxD) continue;
            if (Math.Abs(w - h) > Math.Max(2, 0.2 * Math.Max(w, h))) continue;
            double fill = count / (double)(w * h);
            if (fill < 0.12 || fill > 0.8) continue;
            if (!IsRing(x0, y0, w, h, out bool filled)) continue;
            if (fill > 0.6 && !filled) continue; // mancha, no anillo; una opción marcada (◉) puede verse casi llena

            // Aislado: espacio libre a ambos lados (una «o» dentro de una palabra tiene letras pegadas).
            int gap = Math.Max(2, (int)(0.35 * w));
            if (Count(x0 - gap, y0, x0 - 1, y1 + 1) > 0 || Count(x1 + 2, y0, x1 + 1 + gap, y1 + 1) > 0) continue;
            yield return new Box(FormFieldKind.Radio, x0, y0, x1 + 1, y1 + 1);
        }
    }

    /// <summary>
    /// Anillo: casi todo el borde de un círculo es oscuro. Se prueban varios centros y radios dentro del recuadro (hay
    /// opciones dibujadas con dos círculos superpuestos, con relieve). <paramref name="filled"/>: el centro está
    /// relleno (opción marcada).
    /// </summary>
    private bool IsRing(int x0, int y0, int w, int h, out bool filled)
    {
        filled = false;
        double best = 0, bcx = 0, bcy = 0, br = 0;
        const int samples = 48;
        for (int ox = -2; ox <= 2; ox++)
        for (int oy = -2; oy <= 2; oy++)
        for (int rs = 0; rs < 3; rs++)
        {
            double cx = x0 + (w - 1) / 2.0 + ox * w * 0.06, cy = y0 + (h - 1) / 2.0 + oy * h * 0.06;
            double r = (w + h) / 4.0 - 1 - rs * Math.Max(1, (w + h) * 0.04);
            if (r < 2) continue;
            int hits = 0;
            for (int i = 0; i < samples; i++)
            {
                double a = i * Math.PI * 2 / samples;
                bool hit = false;
                for (double dr = -1.5; dr <= 1.5 && !hit; dr += 0.5)
                {
                    int x = (int)Math.Round(cx + (r + dr) * Math.Cos(a)), y = (int)Math.Round(cy + (r + dr) * Math.Sin(a));
                    if (x >= 0 && y >= 0 && x < _w && y < _h && _blob[y * _w + x]) hit = true;
                }
                if (hit) hits++;
            }
            if (hits > best) { best = hits; bcx = cx; bcy = cy; br = r; }
        }
        if (best < samples * 0.88) return false;
        int ir = Math.Max(1, (int)(br * 0.45));
        int dark = 0, total = 0;
        for (int y = (int)bcy - ir; y <= (int)bcy + ir; y++)
        for (int x = (int)bcx - ir; x <= (int)bcx + ir; x++)
        {
            if (x < 0 || y < 0 || x >= _w || y >= _h) continue;
            total++;
            if (_blob[y * _w + x]) dark++;
        }
        filled = total > 0 && dark / (double)total > 0.4;
        return true;
    }
}
