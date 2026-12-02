using Bard.Core.Models;

namespace Bard.Core.Playback;

public enum PlaybackState
{
    Idle,
    Buffering,
    Playing,
    Paused,
    Ended,
}

public enum RepeatMode
{
    Off,

    /// <summary>
    /// Nach dem letzten Titel wieder von vorn.
    /// </summary>
    All,

    /// <summary>
    /// Den aktuellen Titel immer wieder.
    /// </summary>
    One,
}

/// <summary>
/// Plattformunabhängige Sicht auf den Player. Android implementiert das mit Media3,
/// iOS später mit AVPlayer.
/// </summary>
public interface IPlayer
{
    PlaybackState State { get; }

    Track? CurrentTrack { get; }

    TimeSpan Position { get; }

    /// <summary>
    /// Länge des aktuellen Titels; null, solange sie noch nicht bekannt ist.
    /// </summary>
    TimeSpan? Duration { get; }

    bool HasNext { get; }

    /// <summary>
    /// Die Warteschlange in der Reihenfolge, in der sie übergeben wurde (auch bei Zufallswiedergabe).
    /// </summary>
    IReadOnlyList<Track> Queue { get; }

    /// <summary>
    /// Index des aktuellen Titels in <see cref="Queue"/>; -1, wenn nichts geladen ist.
    /// </summary>
    int CurrentIndex { get; }

    /// <summary>
    /// Indizes in <see cref="Queue"/>, die nach dem aktuellen Titel kommen – in Abspielreihenfolge,
    /// bei Zufallswiedergabe also gemischt. Ohne Wiederholung, endet also beim letzten Titel.
    /// </summary>
    IReadOnlyList<int> UpcomingIndices { get; }

    /// <summary>
    /// Gegenstück zu <see cref="UpcomingIndices"/>: die Titel vor dem aktuellen in Abspielreihenfolge, der früheste zuerst.
    /// </summary>
    IReadOnlyList<int> PreviousIndices { get; }

    bool IsShuffleEnabled { get; }

    RepeatMode RepeatMode { get; }

    /// <summary>
    /// In die Datei eingebettetes Cover des aktuellen Titels, sobald der Player es gelesen hat.
    /// </summary>
    byte[]? Artwork { get; }

    event EventHandler? StateChanged;

    /// <summary>
    /// Wird ausgelöst, wenn ein anderer Titel aus der Warteschlange dran ist
    /// oder sich dessen Infos (z. B. das Cover) geändert haben.
    /// </summary>
    event EventHandler? TrackChanged;

    /// <summary>
    /// Wird ausgelöst, wenn sich Warteschlange, Zufallswiedergabe oder Wiederholung geändert haben.
    /// </summary>
    event EventHandler? QueueChanged;

    /// <summary>
    /// Ein Titel ließ sich nicht abspielen (Datei fehlt, Server nicht erreichbar …). Übergeben wird der Titel, der
    /// fehlschlug; der Player springt danach selbst zum nächsten, sofern es einen gibt.
    /// </summary>
    event EventHandler<Track?>? PlaybackFailed;

    /// <summary>
    /// Ersetzt die Warteschlange und spielt ab <paramref name="startIndex"/> bzw. <paramref name="startAt"/>.
    /// </summary>
    Task PlayAsync(IReadOnlyList<Track> queue, int startIndex = 0, TimeSpan? startAt = null);

    Task PlayAsync(Track track, TimeSpan? startAt = null) => PlayAsync([track], 0, startAt);

    /// <summary>
    /// Lädt eine gespeicherte Warteschlange pausiert – aber nur, wenn der Player noch nichts geladen hat.
    /// Liefert false, wenn schon etwas da war (z. B. weil die Wiedergabe im Hintergrund weiterlief).
    /// </summary>
    Task<bool> RestoreAsync(IReadOnlyList<Track> queue, int startIndex, TimeSpan startAt);

    /// <summary>
    /// Reiht den Titel direkt nach dem aktuellen ein, ohne diesen zu unterbrechen – auch bei Zufallswiedergabe.
    /// Mehrere eingereihte Titel kommen in der Reihenfolge, in der sie eingereiht wurden. Läuft nichts, spielt er gleich.
    /// </summary>
    Task PlayNextAsync(Track track);

    /// <summary>
    /// Legt die Abspielreihenfolge fest: <paramref name="playOrder"/> enthält alle Indizes aus <see cref="Queue"/>,
    /// der früheste zuerst. Titel vor dem aktuellen gelten danach als gespielt, die danach kommen als Nächstes.
    /// Schaltet die Zufallswiedergabe aus, weil die Reihenfolge jetzt feststeht.
    /// </summary>
    Task ReorderAsync(IReadOnlyList<int> playOrder);

    Task SetShuffleAsync(bool enabled);

    Task SetRepeatModeAsync(RepeatMode mode);

    Task PauseAsync();

    Task ResumeAsync();

    Task SeekAsync(TimeSpan position);

    /// <summary>
    /// Springt zu einem anderen Titel der Warteschlange, z. B. in ein anderes Hörbuch-Kapitel.
    /// </summary>
    Task SeekAsync(int trackIndex, TimeSpan position);

    Task NextAsync();

    /// <summary>
    /// Zum vorigen Titel – oder an den Anfang, wenn der aktuelle schon ein paar Sekunden läuft.
    /// </summary>
    Task PreviousAsync();

    Task StopAsync();

    Task SetSpeedAsync(float speed);
}
