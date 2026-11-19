namespace Bard.Core.Playback;

/// <summary>
/// Zufallsreihenfolge, bei der der aktuelle Titel vorn steht und alle übrigen gemischt danach kommen –
/// sonst würde alles, was beim Mischen "vor" dem aktuellen Titel landet, ohne Wiederholung nie gespielt.
/// </summary>
public static class ShuffleFromCurrent
{
    /// <summary>
    /// Liefert die neue Reihenfolge als Indizes der Warteschlange, oder null, wenn nichts zu tun ist.
    /// </summary>
    /// <param name="count">Anzahl der Titel in der Warteschlange.</param>
    /// <param name="current">Index des aktuellen Titels; negativ, wenn keiner.</param>
    /// <param name="firstInOrder">Index, mit dem die bisherige Zufallsreihenfolge beginnt.</param>
    /// <param name="force">
    /// Auch neu mischen, wenn der aktuelle Titel schon vorn steht – beim Einschalten der Zufallswiedergabe,
    /// damit nicht jedes Mal dieselbe Reihenfolge herauskommt.
    /// </param>
    public static int[]? Create(int count, int current, int? firstInOrder, bool force, Random random)
    {
        if (count < 2 || current < 0 || current >= count || (!force && firstInOrder == current))
        {
            return null;
        }

        var rest = Enumerable.Range(0, count).Where(i => i != current).ToArray();
        random.Shuffle(rest);
        return [current, .. rest];
    }
}
