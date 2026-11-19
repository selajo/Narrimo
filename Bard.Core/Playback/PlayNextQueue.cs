namespace Bard.Core.Playback;

/// <summary>
/// Merkt sich, welche mit "Als Nächstes abspielen" eingereihten Titel noch nicht gespielt wurden – in der
/// Reihenfolge, in der sie eingereiht wurden. Die Titel werden über einen Schlüssel erkannt, der beim
/// Verschieben gleich bleibt (bei Media3 die Uid des Timeline-Fensters).
/// </summary>
public sealed class PlayNextQueue<TKey> where TKey : notnull
{
    private readonly List<TKey> _pending = [];
    private HashSet<TKey> _known = [];

    /// <summary>
    /// Nach jeder Änderung der Warteschlange aufrufen. Neu hinzugekommene, als "Als Nächstes" markierte
    /// Titel werden hinten angestellt; entfernte vergessen.
    /// </summary>
    /// <returns>
    /// True, wenn es eine ganz neue Warteschlange ist (der aktuelle Titel war vorher nicht drin);
    /// dann ist auch nichts mehr eingereiht.
    /// </returns>
    public bool Update(IReadOnlyList<TKey> items, int current, Func<int, bool> isPlayNext)
    {
        var isNewQueue = current >= 0 && current < items.Count && !_known.Contains(items[current]);
        if (isNewQueue)
        {
            _pending.Clear();
        }
        else
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (i != current && isPlayNext(i) && !_known.Contains(items[i]))
                {
                    _pending.Add(items[i]);
                }
            }
        }

        _known = [.. items];
        _pending.RemoveAll(key => !_known.Contains(key));
        return isNewQueue;
    }

    /// <summary>
    /// Der Titel läuft jetzt; er ist damit nicht mehr eingereiht.
    /// </summary>
    public void Played(TKey item) => _pending.Remove(item);

    /// <summary>
    /// Die noch eingereihten Titel als Indizes in <paramref name="items"/>, der zuerst eingereihte vorn.
    /// </summary>
    public IReadOnlyList<int> IndicesIn(IReadOnlyList<TKey> items)
    {
        var indices = new List<int>(_pending.Count);
        foreach (var key in _pending)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (EqualityComparer<TKey>.Default.Equals(items[i], key))
                {
                    indices.Add(i);
                    break;
                }
            }
        }

        return indices;
    }
}
