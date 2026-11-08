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
    /// Ersetzt die Warteschlange und spielt ab <paramref name="startIndex"/> bzw. <paramref name="startAt"/>.
    /// </summary>
    Task PlayAsync(IReadOnlyList<Track> queue, int startIndex = 0, TimeSpan? startAt = null);

    Task PlayAsync(Track track, TimeSpan? startAt = null) => PlayAsync([track], 0, startAt);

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
