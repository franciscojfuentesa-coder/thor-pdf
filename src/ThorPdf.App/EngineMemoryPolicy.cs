namespace ThorPdf.App;

/// <summary>Lo que hay que saber de un motor para decidir si descansa. Los tiempos son «hace cuánto».</summary>
/// <param name="Unused">Desde que se dejó de mirar la pestaña (cero en la que se mira).</param>
/// <param name="Quiet">Desde que el motor dibujó por última vez.</param>
/// <param name="SinceWake">Desde que se reinició por última vez (<see cref="TimeSpan.MaxValue"/> si nunca).</param>
internal readonly record struct EngineState(object Document, long PrivateBytes, bool IsActive, bool CanRest, TimeSpan Unused, TimeSpan Quiet, TimeSpan SinceWake);

/// <summary>
/// Decide qué motores descansan. Son reglas puras (sin reloj ni procesos), para poder probarlas y compararlas:
/// <list type="bullet">
/// <item>una pestaña sin mirar por un rato descansa siempre;</item>
/// <item>si entre todos los motores pasan del presupuesto, descansan las pestañas usadas hace más tiempo hasta bajar al
/// 75 % (esa diferencia evita dormir y despertar pestañas sin parar);</item>
/// <item>un motor que creció demasiado se reinicia; el de la pestaña que se mira, solo si está quieto y no se reinició
/// hace poco.</item>
/// </list>
/// Quien llama garantiza <see cref="EngineState.CanRest"/>: sin cambios pendientes, deshacer, contraseña ni trabajo en curso.
/// </summary>
internal static class EngineMemoryPolicy
{
    /// <summary>Sin mirar por menos de esto, una pestaña no se duerme por presupuesto (se puede estar alternando entre dos).</summary>
    public static readonly TimeSpan MinUnused = TimeSpan.FromSeconds(10);

    /// <summary>Recién despertada, no se vuelve a dormir por presupuesto.</summary>
    public static readonly TimeSpan MinAwake = TimeSpan.FromSeconds(30);

    /// <summary>La pestaña que se mira se reinicia como mucho una vez en este tiempo.</summary>
    public static readonly TimeSpan ActiveCooldown = TimeSpan.FromMinutes(2);

    /// <summary>
    /// …y solo si lleva este tiempo sin dibujar, para no interrumpir a quien pasa páginas rápido. Si ya va en una vez y media
    /// el umbral no se espera más: leyendo sin pausa crecería sin fin.
    /// </summary>
    public static readonly TimeSpan ActiveQuiet = TimeSpan.FromSeconds(5);

    private const long MB = 1L << 20;
    private const long GB = 1L << 30;

    /// <summary>
    /// Desde qué tamaño conviene reiniciar un motor, según la RAM del equipo. Medido con 500 páginas ilustradas seguidas:
    /// con 150 MB el pico baja de 303 a 153 MB a cambio de 5 reinicios de unos 120 ms, sin cambiar lo que tarda una página.
    /// Con RAM de sobra no vale la pena. Los cortes dejan margen porque Windows informa algo menos que la RAM instalada.
    /// </summary>
    public static long EngineLimit(long totalRam) => totalRam switch
    {
        < 6 * GB => 150 * MB,
        < 12 * GB => 200 * MB,
        < 24 * GB => 250 * MB,
        _ => 300 * MB,
    };

    /// <summary>Lo que pueden ocupar todos los motores juntos: 1/16 de la RAM, entre 256 MB y 1,5 GB; menos si a Windows le falta memoria.</summary>
    public static long Budget(long totalRam, int memoryLoad)
    {
        long budget = Math.Clamp(totalRam / 16, 256 * MB, 1536 * MB);
        return memoryLoad >= 90 ? budget / 4 : memoryLoad >= 80 ? budget / 2 : budget;
    }

    /// <summary>Tiempo sin mirar una pestaña antes de que descanse, haya o no memoria de sobra.</summary>
    public static TimeSpan IdleTime(int memoryLoad, int openDocuments) =>
        memoryLoad >= 80 || openDocuments > 4 ? TimeSpan.FromSeconds(20) : TimeSpan.FromMinutes(3);

    /// <summary>Documentos cuyo motor debe descansar ahora, en orden.</summary>
    public static List<object> Plan(IReadOnlyList<EngineState> engines, long totalRam, int memoryLoad, int openDocuments, long? engineLimit = null)
    {
        long limit = engineLimit ?? EngineLimit(totalRam);
        var idle = IdleTime(memoryLoad, openDocuments);
        var plan = new List<object>();
        long total = engines.Sum(e => e.PrivateBytes);
        foreach (var e in engines)
        {
            if (!e.CanRest) continue;
            bool rest = e.IsActive
                ? e.PrivateBytes > limit && (e.Quiet >= ActiveQuiet || e.PrivateBytes > limit * 3 / 2) && e.SinceWake >= ActiveCooldown
                : e.Unused >= idle || (e.PrivateBytes > limit && e.Unused >= MinUnused);
            if (!rest) continue;
            plan.Add(e.Document);
            total -= e.PrivateBytes;
        }

        long budget = Budget(totalRam, memoryLoad);
        if (total <= budget) return plan;
        foreach (var e in engines.Where(e => !e.IsActive && e.CanRest && e.Unused >= MinUnused && e.SinceWake >= MinAwake && !plan.Contains(e.Document))
                     .OrderByDescending(e => e.Unused).ToList())
        {
            if (total <= budget * 3 / 4) break;
            plan.Add(e.Document);
            total -= e.PrivateBytes;
        }
        return plan;
    }
}
