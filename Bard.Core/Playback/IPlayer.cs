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

    Task PlayAsync(Track track, TimeSpan? startAt = null);

    Task PauseAsync();

    Task ResumeAsync();

    Task SeekAsync(TimeSpan position);

    Task StopAsync();

    Task SetSpeedAsync(float speed);
}
