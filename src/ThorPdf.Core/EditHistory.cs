namespace ThorPdf.Core;

/// <summary>Cada clase de cambio la deshace el motor por su lado: comentarios, o el contenido de la página (texto e imágenes).</summary>
public enum EditKind
{
    Comment,
    Page,
}

/// <summary>Un cambio hecho: su clase, cómo repetirlo (null si ya no se guarda: se puede deshacer, pero no rehacer) y las páginas que cambió.</summary>
public sealed record EditEntry<TStep>(EditKind Kind, TStep? Step, int[] Pages) where TStep : class;

/// <summary>
/// Lo que se puede deshacer y rehacer en un documento, en el orden en que se hizo. El motor lleva dos listas aparte (comentarios y contenido), y cada una
/// deshace solo lo último suyo: esta es la que dice a cuál le toca. Sin ella, tras alternar textos y comentarios se deshacía uno que no era el último.
/// </summary>
public sealed class EditHistory<TStep> where TStep : class
{
    /// <summary>Las que guarda el motor en su lista más larga.</summary>
    public const int Max = 200;

    private readonly List<EditEntry<TStep>> _done = [], _undone = [];

    /// <summary>Lo próximo que se deshace, si hay algo.</summary>
    public EditEntry<TStep>? Last => _done.Count > 0 ? _done[^1] : null;

    /// <summary>Lo próximo que se rehace, si hay algo.</summary>
    public EditEntry<TStep>? Next => _undone.Count > 0 ? _undone[^1] : null;

    /// <summary>Un cambio nuevo: lo que estaba deshecho ya no se puede rehacer.</summary>
    /// <param name="available">Cuántos de esta clase puede deshacer el motor, contando este.</param>
    public void Add(EditKind kind, TStep step, int[] pages, int available = Max)
    {
        _undone.Clear();
        Append(new EditEntry<TStep>(kind, step, pages), available);
    }

    /// <summary>El último se deshizo: pasa a poder rehacerse.</summary>
    /// <param name="keepOlder">Falso si hubo un cambio entremedio que no pasa por aquí: lo deshecho antes ya no se puede rehacer.</param>
    public void Undone(bool keepOlder = true)
    {
        if (_done.Count == 0) return;
        if (!keepOlder || _done[^1].Step is null) _undone.Clear();
        if (_done[^1].Step is not null) _undone.Add(_done[^1]);
        _done.RemoveAt(_done.Count - 1);
    }

    /// <summary>El último deshecho se volvió a hacer.</summary>
    public void Redone(int available = Max)
    {
        if (_undone.Count == 0) return;
        var entry = _undone[^1];
        _undone.RemoveAt(_undone.Count - 1);
        Append(entry, available);
    }

    public void ForgetUndone() => _undone.Clear();

    /// <summary>El motor olvidó lo de una clase. Lo de la otra se sigue pudiendo deshacer: vive aparte y no depende de aquello.</summary>
    public void Forget(EditKind kind)
    {
        _undone.Clear();
        _done.RemoveAll(e => e.Kind == kind);
    }

    /// <summary>
    /// Suelta los pedidos más antiguos hasta que los demás ocupen lo indicado: llevan dentro las imágenes agregadas, y un documento abierto no debe
    /// retenerlas sin límite. Esos cambios se pueden deshacer igual; solo no se podrán rehacer.
    /// </summary>
    public void Trim(long max, Func<TStep, long> size)
    {
        ArgumentNullException.ThrowIfNull(size);
        long used = _undone.Sum(e => size(e.Step!));
        if (used > max) _undone.Clear();
        used = _undone.Count == 0 ? 0 : used;
        for (int i = _done.Count - 1; i >= 0; i--)
        {
            if (_done[i].Step is not { } step) continue;
            used += size(step);
            if (used > max) _done[i] = _done[i] with { Step = null };
        }
    }

    public void Clear()
    {
        _done.Clear();
        _undone.Clear();
    }

    private void Append(EditEntry<TStep> entry, int available)
    {
        _done.Add(entry);
        int extra = _done.Count(e => e.Kind == entry.Kind) - Math.Max(available, 0);
        while (extra > 0 || _done.Count > Max)
        {
            if (_done[0].Kind == entry.Kind) extra--;
            _done.RemoveAt(0);
        }
    }
}
