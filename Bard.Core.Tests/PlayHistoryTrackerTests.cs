using Bard.Core.History;
using Bard.Core.Models;
using Bard.Core.Playback;

namespace Bard.Core.Tests;

public class PlayHistoryTrackerTests
{
    private readonly FakePlayer _player = new();
    private readonly InMemoryHistoryStore _store = new();
    private readonly ManualTime _time = new();

    [Fact]
    public async Task TrackPlayedLongEnough_IsSavedOnPause()
    {
        using var tracker = new PlayHistoryTracker(_player, _store, time: _time);
        await _player.PlayAsync([NewTrack("a", genre: "Metal")]);

        _time.Advance(TimeSpan.FromSeconds(45));
        _player.SetState(PlaybackState.Paused);

        var record = Assert.Single(_store.Records);
        Assert.Equal("a", record.TrackId);
        Assert.Equal("Metal", record.Genre);
        Assert.Equal(TimeSpan.FromSeconds(45), record.Listened);
    }

    [Fact]
    public async Task TrackChangedEarly_IsSavedAsSkipped()
    {
        using var tracker = new PlayHistoryTracker(_player, _store, time: _time);
        await _player.PlayAsync([NewTrack("a", year: 2025), NewTrack("b")]);

        _time.Advance(TimeSpan.FromSeconds(10));
        _player.MoveTo(1);

        var record = Assert.Single(_store.Records);
        Assert.True(record.Skipped);
        Assert.Equal(2025, record.Year);
    }

    [Fact]
    public async Task ClickingThroughQuickly_IsNotSavedAsSkipped()
    {
        using var tracker = new PlayHistoryTracker(_player, _store, time: _time);
        await _player.PlayAsync([NewTrack("a"), NewTrack("b")]);

        _time.Advance(TimeSpan.FromMilliseconds(500));
        _player.MoveTo(1);

        Assert.Empty(_store.Records);
    }

    [Fact]
    public async Task ShortListenThenPause_IsNotSavedYet()
    {
        using var tracker = new PlayHistoryTracker(_player, _store, time: _time);
        await _player.PlayAsync([NewTrack("a")]);

        _time.Advance(TimeSpan.FromSeconds(10));
        _player.SetState(PlaybackState.Paused);

        Assert.Empty(_store.Records);
    }

    [Fact]
    public async Task TrackChange_SavesPreviousTrack_AndKeepsMeasuringTheNext()
    {
        using var tracker = new PlayHistoryTracker(_player, _store, time: _time);
        await _player.PlayAsync([NewTrack("a"), NewTrack("b")]);

        _time.Advance(TimeSpan.FromMinutes(3));
        _player.MoveTo(1);
        _time.Advance(TimeSpan.FromMinutes(2));
        _player.SetState(PlaybackState.Ended);

        Assert.Equal(["a", "b"], _store.Records.Select(r => r.TrackId));
        Assert.Equal(TimeSpan.FromMinutes(2), _store.Records[1].Listened);
    }

    [Fact]
    public async Task PausedTime_DoesNotCount_AndResumingUpdatesTheSamePlay()
    {
        using var tracker = new PlayHistoryTracker(_player, _store, time: _time);
        await _player.PlayAsync([NewTrack("a")]);

        _time.Advance(TimeSpan.FromSeconds(40));
        _player.SetState(PlaybackState.Paused);
        _time.Advance(TimeSpan.FromHours(1));
        _player.SetState(PlaybackState.Playing);
        _time.Advance(TimeSpan.FromSeconds(20));
        _player.SetState(PlaybackState.Paused);

        var record = Assert.Single(_store.Records);
        Assert.Equal(TimeSpan.FromMinutes(1), record.Listened);
    }

    [Fact]
    public async Task ChangedTrackInfo_DoesNotStartANewPlay()
    {
        using var tracker = new PlayHistoryTracker(_player, _store, time: _time);
        await _player.PlayAsync([NewTrack("a")]);

        _time.Advance(TimeSpan.FromSeconds(20));
        _player.MoveTo(0); // z. B. Cover nachgeladen
        _time.Advance(TimeSpan.FromSeconds(20));
        _player.SetState(PlaybackState.Paused);

        var record = Assert.Single(_store.Records);
        Assert.Equal(TimeSpan.FromSeconds(40), record.Listened);
    }

    [Fact]
    public async Task ExcludedTracks_AreNotRecorded()
    {
        using var tracker = new PlayHistoryTracker(_player, _store, t => t.Id.StartsWith("book"), _time);
        await _player.PlayAsync([NewTrack("book-1")]);

        _time.Advance(TimeSpan.FromMinutes(30));
        _player.SetState(PlaybackState.Paused);

        Assert.Empty(_store.Records);
    }

    [Theory]
    [InlineData(29, 240, false)]
    [InlineData(30, 240, true)]
    [InlineData(20, 40, true)]
    [InlineData(19, 40, false)]
    public void Counts_NeedsThirtySeconds_OrHalfOfAShortTrack(int listenedSeconds, int durationSeconds, bool expected) =>
        Assert.Equal(expected, PlayHistoryTracker.Counts(TimeSpan.FromSeconds(listenedSeconds), TimeSpan.FromSeconds(durationSeconds)));

    private static Track NewTrack(string id, string? genre = null, int? year = null) =>
        new(id, id, "Artist", "Album", TimeSpan.FromMinutes(4), new Uri($"content://media/{id}"), TrackSource.Local, Genre: genre, Year: year);

    private sealed class InMemoryHistoryStore : IPlayHistoryStore
    {
        private int _nextId = 1;

        public List<PlayRecord> Records { get; } = [];

        public Task SaveAsync(PlayRecord record)
        {
            if (record.Id == 0)
            {
                record.Id = _nextId++;
                Records.Add(record);
            }

            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<PlayRecord>> GetBetweenAsync(DateTime fromUtc, DateTime toUtc) =>
            Task.FromResult<IReadOnlyList<PlayRecord>>(Records.Where(r => r.PlayedAtUtc >= fromUtc && r.PlayedAtUtc < toUtc).ToList());

        public Task<DateTime?> GetFirstPlayedAtAsync() =>
            Task.FromResult<DateTime?>(Records.Count > 0 ? Records.Min(r => r.PlayedAtUtc) : null);
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _now.UtcTicks;

        public void Advance(TimeSpan by) => _now += by;
    }
}
