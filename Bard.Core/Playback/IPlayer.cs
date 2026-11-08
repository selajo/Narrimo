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

    event EventHandler? StateChanged;

    /// <summary>
    /// Wird ausgelöst, wenn ein anderer Titel aus der Warteschlange dran ist.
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

    Task StopAsync();

    Task SetSpeedAsync(float speed);
}
