using Bard.Core.Audiobooks;
using Bard.Core.Models;
using Bard.Core.Playback;

namespace Bard.Core.Tests;

public class AudiobookProgressTrackerTests
{
    private static readonly Audiobook Book = new("Audiobooks/Eragon 2", "Eragon 2", null,
    [
        NewTrack("eragon-1"),
        NewTrack("eragon-2"),
        NewTrack("eragon-3"),
    ]);

    private readonly FakePlayer _player = new();
    private readonly InMemoryStore _store = new();

    [Fact]
    public async Task PlayAsync_ResumesSavedChapterAndPosition()
    {
        await _store.SaveAsync(Book.Id, "eragon-2", TimeSpan.FromMinutes(3));
        using var tracker = new AudiobookProgressTracker(_player, _store);

        await tracker.PlayAsync(Book);

        Assert.Equal(1, _player.StartIndex);
        Assert.Equal(TimeSpan.FromMinutes(3), _player.StartAt);
    }

    [Fact]
    public async Task PlayAsync_StartsAtBeginning_WithoutSavedProgress()
    {
        using var tracker = new AudiobookProgressTracker(_player, _store);

        await tracker.PlayAsync(Book);

        Assert.Equal(0, _player.StartIndex);
        Assert.Null(_player.StartAt);
    }

    [Fact]
    public async Task PlayAsync_TurnsOffShuffleAndRepeat()
    {
        await _player.SetShuffleAsync(true);
        await _player.SetRepeatModeAsync(RepeatMode.All);
        using var tracker = new AudiobookProgressTracker(_player, _store);

        await tracker.PlayAsync(Book);

        Assert.False(_player.IsShuffleEnabled);
        Assert.Equal(RepeatMode.Off, _player.RepeatMode);
    }

    [Fact]
    public async Task Pause_SavesCurrentChapterAndPosition()
    {
        using var tracker = new AudiobookProgressTracker(_player, _store);
        await tracker.PlayAsync(Book);

        _player.Position = TimeSpan.FromSeconds(42);
        _player.SetState(PlaybackState.Paused);

        var saved = await _store.GetAsync(Book.Id);
        Assert.Equal("eragon-1", saved?.TrackId);
        Assert.Equal(TimeSpan.FromSeconds(42), saved?.Position);
    }

    [Fact]
    public async Task OtherTrackPlaying_DoesNotOverwriteBookProgress()
    {
        using var tracker = new AudiobookProgressTracker(_player, _store);
        await tracker.PlayAsync(Book);
        _player.Position = TimeSpan.FromSeconds(42);
        _player.SetState(PlaybackState.Paused);

        await ((IPlayer)_player).PlayAsync(NewTrack("some-song"));
        _player.Position = TimeSpan.FromSeconds(5);
        _player.SetState(PlaybackState.Paused);

        Assert.Null(tracker.CurrentBook);
        Assert.Equal("eragon-1", (await _store.GetAsync(Book.Id))?.TrackId);
    }

    [Fact]
    public async Task SongPlayedNextInBetween_KeepsTrackingTheBook()
    {
        using var tracker = new AudiobookProgressTracker(_player, _store);
        await tracker.PlayAsync(Book);

        await _player.PlayNextAsync(NewTrack("some-song"));
        _player.MoveTo(1);
        _player.Position = TimeSpan.FromSeconds(5);
        _player.SetState(PlaybackState.Paused);
        _player.MoveTo(2);
        _player.Position = TimeSpan.FromSeconds(7);
        _player.SetState(PlaybackState.Paused);

        Assert.Same(Book, tracker.CurrentBook);
        var saved = await _store.GetAsync(Book.Id);
        Assert.Equal("eragon-2", saved?.TrackId);
        Assert.Equal(TimeSpan.FromSeconds(7), saved?.Position);
    }

    private static Track NewTrack(string id) =>
        new(id, id, null, null, TimeSpan.FromMinutes(10), new Uri($"content://media/{id}"), TrackSource.Local);

    private sealed class FakePlayer : IPlayer
    {
        private IReadOnlyList<Track> _queue = [];

        public PlaybackState State { get; private set; }

        public Track? CurrentTrack => _queue.Count > 0 ? _queue[StartIndex] : null;

        public TimeSpan Position { get; set; }

        public TimeSpan? Duration => null;

        public bool HasNext => false;

        public IReadOnlyList<Track> Queue => _queue;

        public int CurrentIndex => _queue.Count > 0 ? StartIndex : -1;

        public IReadOnlyList<int> UpcomingIndices => [];

        public IReadOnlyList<int> PreviousIndices => [];

        public bool IsShuffleEnabled { get; private set; }

        public RepeatMode RepeatMode { get; private set; }

        public byte[]? Artwork => null;

        public int StartIndex { get; private set; }

        public TimeSpan? StartAt { get; private set; }

        public event EventHandler? StateChanged;

        public event EventHandler? TrackChanged;

        public event EventHandler? QueueChanged;

        public Task PlayAsync(IReadOnlyList<Track> queue, int startIndex = 0, TimeSpan? startAt = null)
        {
            _queue = queue;
            StartIndex = startIndex;
            StartAt = startAt;
            TrackChanged?.Invoke(this, EventArgs.Empty);
            SetState(PlaybackState.Playing);
            return Task.CompletedTask;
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

    private sealed class InMemoryStore : IAudiobookProgressStore
    {
        private readonly Dictionary<string, AudiobookProgress> _items = [];

        public Task<AudiobookProgress?> GetAsync(string bookId) => Task.FromResult(_items.GetValueOrDefault(bookId));

        public Task SaveAsync(string bookId, string trackId, TimeSpan position)
        {
            _items[bookId] = new AudiobookProgress
            {
                BookId = bookId,
                TrackId = trackId,
                PositionMs = (long)position.TotalMilliseconds,
                UpdatedAtUtc = DateTime.UtcNow,
            };
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<AudiobookProgress>> GetRecentAsync(int limit = 10) =>
            Task.FromResult<IReadOnlyList<AudiobookProgress>>(_items.Values.OrderByDescending(p => p.UpdatedAtUtc).Take(limit).ToList());
    }
}
