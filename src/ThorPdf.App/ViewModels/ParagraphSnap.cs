using ThorPdf.Core.Ipc;

namespace ThorPdf.App.ViewModels;

/// <summary>Línea guía (en DIP sobre la página mostrada) que aparece al acomodar un párrafo, texto o imagen.</summary>
public sealed record SnapGuide(double X1, double Y1, double X2, double Y2);

/// <summary>
/// Alineación automática al mover o agregar algo en la página: el borde izquierdo se ajusta al de otro párrafo y la
/// altura, al espacio habitual entre párrafos (debajo o encima de otro) o a la misma altura que otro. Todo en
/// coordenadas relativas a la página (0..1).
/// </summary>
internal static class ParagraphSnap
{
    /// <summary>Espacio visible típico entre párrafos seguidos de la misma columna (relativo al alto de la página).</summary>
    public static double TypicalGap(IReadOnlyList<TextBlockInfo> blocks)
    {
        var ordered = blocks.OrderBy(b => b.Y).ToList();
        var gaps = new List<double>();
        for (int i = 0; i + 1 < ordered.Count; i++)
        {
            var a = ordered[i];
            var b = ordered.Skip(i + 1).FirstOrDefault(o => Math.Abs(o.X - a.X) < 0.03);
            if (b is null) continue;
            double g = b.Y - (a.Y + a.H);
            if (g > 0.001 && g < 0.08) gaps.Add(g);
        }
        if (gaps.Count == 0) return 0.012;
        gaps.Sort();
        return gaps[gaps.Count / 2];
    }

    /// <summary>
    /// Ajusta la esquina superior izquierda (x, y) de algo de tamaño w × h a lo más cercano dentro de los umbrales.
    /// Devuelve también las guías a dibujar (en DIP).
    /// </summary>
    public static (double X, double Y, List<SnapGuide> Guides) Snap(IReadOnlyList<TextBlockInfo> blocks, int excludeId,
        double x, double y, double w, double h, double thresholdX, double thresholdY, double displayWidth, double displayHeight)
    {
        var others = blocks.Where(b => b.Id != excludeId).ToList();
        double gap = TypicalGap(blocks);
        var guides = new List<SnapGuide>();

        double bestX = x, dX = thresholdX;
        bool snappedX = false;
        foreach (var o in others)
        {
            if (Math.Abs(o.X - x) < dX) { dX = Math.Abs(o.X - x); bestX = o.X; snappedX = true; }
        }
        if (snappedX)
        {
            guides.Add(new SnapGuide(bestX * displayWidth, 0, bestX * displayWidth, displayHeight));
        }

        double bestY = y, dY = thresholdY;
        TextBlockInfo? anchor = null;
        foreach (var o in others)
        {
            foreach (double candidate in new[] { o.Y + o.H + gap, o.Y, o.Y - gap - h })
            {
                if (Math.Abs(candidate - y) < dY) { dY = Math.Abs(candidate - y); bestY = candidate; anchor = o; }
            }
        }
        if (anchor is not null)
        {
            double left = Math.Min(anchor.X, bestX), right = Math.Max(anchor.X + anchor.W, bestX + w);
            guides.Add(new SnapGuide(left * displayWidth, bestY * displayHeight, right * displayWidth, bestY * displayHeight));
        }
        return (bestX, bestY, guides);
    }

    /// <summary>Ancho disponible desde x: el de la columna de párrafos que empieza ahí o, si no hay, hasta el margen.</summary>
    public static double ColumnWidth(IReadOnlyList<TextBlockInfo> blocks, double x)
    {
        var column = blocks.Where(b => Math.Abs(b.X - x) < 0.01).ToList();
        if (column.Count > 0) return Math.Clamp(column.Max(b => b.W), 0.05, 1 - x);
        double right = blocks.Count > 0 ? blocks.Max(b => b.X + b.W) : 0.9;
        if (right - x < 0.15) right = 0.92;
        return Math.Clamp(right - x, 0.05, Math.Max(0.05, 1 - x));
    }

    /// <summary>Párrafo de referencia para el estilo de un texto nuevo: el más cercano por encima (o el primero).</summary>
    public static TextBlockInfo? StyleFor(IReadOnlyList<TextBlockInfo> blocks, double x, double y) =>
        blocks.Where(b => b.Y <= y + 0.005).OrderByDescending(b => b.Y + b.H).ThenBy(b => Math.Abs(b.X - x)).FirstOrDefault()
        ?? blocks.OrderBy(b => Math.Abs(b.Y - y)).FirstOrDefault();
}
