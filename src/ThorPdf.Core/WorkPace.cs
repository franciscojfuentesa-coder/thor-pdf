namespace ThorPdf.Core;

/// <summary>
/// Cuánto falta para terminar algo que se cuenta de a uno (páginas, imágenes, archivos). Solo responde cuando el ritmo ya es conocido y parejo: un tiempo que
/// salta de «1 minuto» a «9 minutos» es peor que ninguno.
/// </summary>
public sealed class WorkPace
{
    private const double MinSeconds = 5;
    private const int MinDone = 3;

    private readonly List<(double Seconds, int Done)> _marks = [];

    /// <param name="seconds">Tiempo desde que empezó esta cuenta.</param>
    public void Add(double seconds, int done)
    {
        if (_marks.Count == 0) _marks.Add((seconds, done));
        else if (done > _marks[^1].Done) _marks.Add((seconds, done));
    }

    /// <returns>Los segundos que faltan, o null si todavía no se puede decir con confianza.</returns>
    public double? Remaining(double now, int total)
    {
        if (_marks.Count < 2) return null;
        var (start, last) = (_marks[0], _marks[^1]);
        int made = last.Done - start.Done, left = total - last.Done;
        if (left <= 0 || made < MinDone || made < (total - start.Done) * 0.1 || last.Seconds - start.Seconds < MinSeconds) return null;
        double average = (last.Seconds - start.Seconds) / made;

        // Lo último pesa más que el comienzo, pero si se parecen poco el trabajo no es parejo y no se promete nada.
        var middle = _marks.First(m => m.Done >= start.Done + made / 2);
        if (last.Done == middle.Done) return null;
        double recent = (last.Seconds - middle.Seconds) / (last.Done - middle.Done), since = now - last.Seconds;
        if (recent < average * 0.6 || recent > average * 1.6 || since > recent * 3 + 2) return null;
        return Math.Max(1, left * recent - since);
    }
}
