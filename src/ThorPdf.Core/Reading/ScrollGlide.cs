namespace ThorPdf.Core.Reading;

/// <summary>
/// Desplazamiento suave: lo que falta por recorrer se reparte en los cuadros siguientes, rápido al comienzo y frenando al final. Depende
/// del tiempo transcurrido y no de la cantidad de cuadros, así que se ve igual a 60 que a 165 Hz. Al terminar no queda nada corriendo.
/// </summary>
public sealed class ScrollGlide
{
    /// <summary>Segundos en que se recorren dos tercios de lo que falta.</summary>
    private const double Pace = 0.055;

    /// <summary>Un cuadro que tardó más no se compensa de golpe: sería un salto.</summary>
    private const double LongestFrame = 0.05;

    public double Remaining { get; private set; }
    public bool IsMoving => Remaining != 0;

    /// <summary>Suma recorrido. Cambiar de sentido descarta lo que faltaba en el otro.</summary>
    public void Add(double distance)
    {
        if (!double.IsFinite(distance)) return;
        Remaining = Math.Sign(distance) == -Math.Sign(Remaining) ? distance : Remaining + distance;
    }

    public void Stop() => Remaining = 0;

    /// <summary>Cuánto avanzar en este cuadro.</summary>
    /// <param name="seconds">Tiempo desde el cuadro anterior.</param>
    /// <param name="pixel">Tamaño de un píxel de la pantalla: se avanza de a píxeles enteros para que el texto no se vea borroso.</param>
    public double Step(double seconds, double pixel)
    {
        if (Remaining == 0 || seconds <= 0) return 0;
        double step = Remaining * (1 - Math.Exp(-Math.Min(seconds, LongestFrame) / Pace));
        step = Math.Round(step / pixel) * pixel;
        // Lo último, de a un píxel: si no, los pasos se redondearían a cero y nunca terminaría.
        if (step == 0) step = Math.Sign(Remaining) * pixel;
        if (Math.Abs(step) >= Math.Abs(Remaining)) step = Remaining;
        Remaining -= step;
        if (Math.Abs(Remaining) < pixel / 2) Remaining = 0;
        return step;
    }
}
