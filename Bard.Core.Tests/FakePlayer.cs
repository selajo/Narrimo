using Bard.Core.Models;
using Bard.Core.Playback;

namespace Bard.Core.Tests;

/// <summary>
/// Player ohne Wiedergabe: merkt sich, was abgespielt werden soll, und löst die Ereignisse aus.
/// </summary>
internal sealed class FakePlayer : IPlayer
{
    private IReadOnlyList<Track> _queue = [];

    public PlaybackState State { get; private set; }

    public Track? CurrentTrack => _queue.Count > 0 ? _queue[StartIndex] : null;

    public TimeSpan Position { get; set; }

    public TimeSpan? Duration => null;

    public bool HasNext => false;

    public IReadOnlyList<Track> Queue => _queue;

    public int CurrentIndex => _queue.Count > 0 ? StartIndex : -1;

    /// <summary>
    /// Ohne gesetzte Reihenfolge die Listenreihenfolge; mit <see cref="PlayOrder"/> lässt sich eine gemischte vorgeben.
    /// </summary>
    public IReadOnlyList<int>? PlayOrder { get; set; }

    private IReadOnlyList<int> Order => PlayOrder ?? [.. Enumerable.Range(0, _queue.Count)];

    public IReadOnlyList<int> UpcomingIndices => CurrentIndex < 0 ? [] : [.. Order.SkipWhile(i => i != CurrentIndex).Skip(1)];

    public IReadOnlyList<int> PreviousIndices => CurrentIndex < 0 ? [] : [.. Order.TakeWhile(i => i != CurrentIndex)];

    public bool IsShuffleEnabled { get; private set; }

    public RepeatMode RepeatMode { get; private set; }

    public byte[]? Artwork => null;

    public int StartIndex { get; private set; }

    public TimeSpan? StartAt { get; private set; }

    public event EventHandler? StateChanged;

    public event EventHandler? TrackChanged;

    public event EventHandler? QueueChanged;

#pragma warning disable CS0067 // Der Fake löst keine Wiedergabefehler aus.
    public event EventHandler<Track?>? PlaybackFailed;
#pragma warning restore CS0067

    public Task PlayAsync(IReadOnlyList<Track> queue, int startIndex = 0, TimeSpan? startAt = null)
    {
        _queue = queue;
        StartIndex = startIndex;
        StartAt = startAt;
        TrackChanged?.Invoke(this, EventArgs.Empty);
        SetState(PlaybackState.Playing);
        return Task.CompletedTask;
    }

    public Task<bool> RestoreAsync(IReadOnlyList<Track> queue, int startIndex, TimeSpan startAt)
    {
        if (_queue.Count > 0)
        {
            return Task.FromResult(false);
        }

        _queue = queue;
        StartIndex = startIndex;
        StartAt = startAt;
        TrackChanged?.Invoke(this, EventArgs.Empty);
        SetState(PlaybackState.Paused);
        return Task.FromResult(true);
    }

    public void SetState(PlaybackState state)
    {
        State = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task PlayNextAsync(Track track)
    {
        _queue = [.. _queue.Take(StartIndex + 1), track, .. _queue.Skip(StartIndex + 1)];
        QueueChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public void MoveTo(int index)
    {
        StartIndex = index;
        TrackChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task PauseAsync() => Task.CompletedTask;

    public Task ResumeAsync() => Task.CompletedTask;

    public Task SeekAsync(TimeSpan position) => Task.CompletedTask;

    public Task SeekAsync(int trackIndex, TimeSpan position) => Task.CompletedTask;

    public Task NextAsync() => Task.CompletedTask;

    public Task PreviousAsync() => Task.CompletedTask;

    public Task StopAsync() => Task.CompletedTask;

    public Task SetSpeedAsync(float speed) => Task.CompletedTask;

    public Task ReorderAsync(IReadOnlyList<int> playOrder) => Task.CompletedTask;

    public Task SetShuffleAsync(bool enabled)
    {
        IsShuffleEnabled = enabled;
        QueueChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public Task SetRepeatModeAsync(RepeatMode mode)
    {
        RepeatMode = mode;
        QueueChanged?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }
}
