namespace Bard.Core.Playback;

/// <summary>
/// Entscheidet, ob der Player nach einem Wiedergabefehler (Datei fehlt, Server nicht erreichbar) zum nächsten Titel
/// springt. Höchstens so oft hintereinander, wie die Warteschlange lang ist: Mit "Alle wiederholen" gibt es immer
/// einen nächsten Titel, und eine Warteschlange, in der nichts abspielbar ist, liefe sonst endlos im Kreis.
/// </summary>
public sealed class FailedTrackSkipper
{
    private int _failedInARow;

    public bool ShouldSkip(int queueLength, bool hasNext)
    {
        _failedInARow++;
        return hasNext && _failedInARow < queueLength;
    }

    /// <summary>
    /// Ein Titel läuft: Die Zählung beginnt von vorn.
    /// </summary>
    public void OnPlaying() => _failedInARow = 0;
}
