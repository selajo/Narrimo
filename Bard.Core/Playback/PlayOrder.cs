namespace Bard.Core.Playback;

/// <summary>
/// Abspielreihenfolgen als Indizes der Warteschlange, der früheste zuerst.
/// </summary>
public static class PlayOrder
{
    /// <summary>
    /// Zufallsreihenfolge, bei der der aktuelle Titel vorn steht und alle übrigen gemischt danach kommen –
    /// sonst würde alles, was beim Mischen "vor" dem aktuellen Titel landet, ohne Wiederholung nie gespielt.
    /// </summary>
    public static int[] ShuffleFromCurrent(int count, int current, Random random)
    {
        var rest = Enumerable.Range(0, count).Where(i => i != current).ToArray();
        random.Shuffle(rest);
        return [current, .. rest];
    }

    /// <summary>
    /// Zieht die mit "Als Nächstes abspielen" eingereihten Titel direkt hinter den aktuellen,
    /// in der Reihenfolge von <paramref name="playNext"/>. Alles andere behält seinen Platz.
    /// </summary>
    public static int[] PutNext(IReadOnlyList<int> order, int current, IReadOnlyList<int> playNext)
    {
        var position = IndexOf(order, current);
        if (position < 0)
        {
            return [.. order];
        }

        var next = playNext.Where(i => i != current).Distinct().ToList();
        return
        [
            .. order.Take(position).Except(next),
            current,
            .. next,
            .. order.Skip(position + 1).Except(next),
        ];
    }

    /// <summary>
    /// Stelle in der Warteschlange für einen neuen "Als Nächstes"-Titel: hinter dem aktuellen und hinter
    /// den direkt folgenden, schon eingereihten – so kommen mehrere in der Reihenfolge, in der sie eingereiht wurden.
    /// </summary>
    public static int InsertIndex(int current, int count, Func<int, bool> isPlayNext)
    {
        var index = current + 1;
        while (index < count && isPlayNext(index))
        {
            index++;
        }

        return index;
    }

    private static int IndexOf(IReadOnlyList<int> order, int value)
    {
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i] == value)
            {
                return i;
            }
        }

        return -1;
    }
}
