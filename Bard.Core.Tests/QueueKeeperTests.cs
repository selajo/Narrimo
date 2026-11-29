using Bard.Core.Audiobooks;
using Bard.Core.Models;
using Bard.Core.Playback;

namespace Bard.Core.Tests;

public class QueueKeeperTests : IDisposable
{
    private static readonly Track[] Tracks = [NewTrack("a"), NewTrack("b"), NewTrack("c"), NewTrack("d")];

    private readonly FakePlayer _player = new();
    private readonly InMemoryQueueStore _store = new();
    private readonly AudiobookProgressTracker _audiobooks;
    private readonly QueueKeeper _keeper;

    public QueueKeeperTests()
    {
        _audiobooks = new AudiobookProgressTracker(_player, new NoAudiobookProgress());
        _keeper = new QueueKeeper(_player, _store, _audiobooks, TimeSpan.Zero);
    }

    public void Dispose()
    {
        _keeper.Dispose();
        _audiobooks.Dispose();
    }

    [Fact]
    public async Task Snapshot_KeepsShuffledPlayOrder()
    {
        await _player.PlayAsync(Tracks, 2);
        _player.PlayOrder = [3, 2, 0, 1];

        var snapshot = _keeper.Snapshot()!;

        Assert.Equal(["d", "c", "a", "b"], snapshot.Tracks.Select(t => t.Id));
        Assert.Equal(1, snapshot.CurrentIndex);
    }

    [Fact]
    public async Task Snapshot_RemembersPositionAndRepeatMode()
    {
        await _player.PlayAsync(Tracks, 1);
        await _player.SetRepeatModeAsync(RepeatMode.All);
        _player.Position = TimeSpan.FromSeconds(42);

        var snapshot = _keeper.Snapshot()!;

        Assert.Equal(TimeSpan.FromSeconds(42), snapshot.Position);
        Assert.Equal(RepeatMode.All, snapshot.RepeatMode);
    }

    [Fact]
    public async Task Snapshot_StartsFromBeginning_WhenQueueHasEnded()
    {
        await _player.PlayAsync(Tracks, 3);
        _player.Position = TimeSpan.FromMinutes(3);
        _player.SetState(PlaybackState.Ended);

        Assert.Equal(TimeSpan.Zero, _keeper.Snapshot()!.Position);
    }

    [Fact]
    public void Snapshot_IsNull_WithoutQueue() => Assert.Null(_keeper.Snapshot());

    [Fact]
    public async Task Changes_AreNotSaved_BeforeRestore()
    {
        await _player.PlayAsync(Tracks);
        await _keeper.SaveNowAsync();

        Assert.Null(_store.Saved);
    }

    [Fact]
    public async Task Changes_AreSaved_AfterRestore()
    {
        await _keeper.RestoreAsync();

        await _player.PlayAsync(Tracks, 1);
        await WaitForSaveAsync();

        Assert.Equal(["a", "b", "c", "d"], _store.Saved!.Tracks.Select(t => t.Id));
        Assert.Equal(1, _store.Saved.CurrentIndex);
    }

    [Fact]
    public async Task Restore_LoadsSavedQueuePaused()
    {
        _store.Saved = new SavedQueue(Tracks, 2, TimeSpan.FromSeconds(10), RepeatMode.One);
        await _player.SetShuffleAsync(true);

        await _keeper.RestoreAsync();

        Assert.Equal(Tracks, _player.Queue);
        Assert.Equal(2, _player.StartIndex);
        Assert.Equal(TimeSpan.FromSeconds(10), _player.StartAt);
        Assert.Equal(PlaybackState.Paused, _player.State);
        Assert.False(_player.IsShuffleEnabled);
        Assert.Equal(RepeatMode.One, _player.RepeatMode);
    }

    [Fact]
    public async Task Restore_KeepsWhatIsAlreadyPlaying()
    {
        await _player.PlayAsync([NewTrack("x")]);
        _store.Saved = new SavedQueue(Tracks, 0, TimeSpan.Zero, RepeatMode.All);

        await _keeper.RestoreAsync();

        Assert.Equal("x", _player.CurrentTrack!.Id);
        Assert.Equal(RepeatMode.Off, _player.RepeatMode);
    }

    [Fact]
    public async Task Restore_ResumesAudiobookTracking()
    {
        var book = new Audiobook("Audiobooks/Eragon", "Eragon", null, Tracks);
        _store.Saved = new SavedQueue(Tracks, 1, TimeSpan.Zero, RepeatMode.Off, book);

        await _keeper.RestoreAsync();

        Assert.Equal(book, _audiobooks.CurrentBook);
        Assert.Equal(book, _keeper.Snapshot()!.Audiobook);
    }

    [Fact]
    public async Task JsonStore_RoundTripsQueue()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bard-queue-{Guid.NewGuid():N}.json");
        try
        {
            var store = new JsonSavedQueueStore(path);
            var book = new Audiobook("Audiobooks/Eragon", "Eragon", "Inheritance", Tracks);
            await store.SaveAsync(new SavedQueue(Tracks, 3, TimeSpan.FromSeconds(5), RepeatMode.All, book));

            var loaded = (await store.LoadAsync())!;

            Assert.Equal(Tracks, loaded.Tracks);
            Assert.Equal(3, loaded.CurrentIndex);
            Assert.Equal(TimeSpan.FromSeconds(5), loaded.Position);
            Assert.Equal(RepeatMode.All, loaded.RepeatMode);
            Assert.Equal(book.Id, loaded.Audiobook!.Id);
            Assert.Equal(Tracks, loaded.Audiobook.Tracks);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task JsonStore_ReturnsNull_ForMissingOrBrokenFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bard-queue-{Guid.NewGuid():N}.json");
        try
        {
            var store = new JsonSavedQueueStore(path);
            Assert.Null(await store.LoadAsync());

            await File.WriteAllTextAsync(path, "{ kaputt");
            Assert.Null(await store.LoadAsync());
        }
        finally
        {
            File.Delete(path);
        }
    }

    // Mit TimeSpan.Zero speichert der Keeper gleich nach dem nächsten Task-Wechsel.
    private async Task WaitForSaveAsync()
    {
        for (var i = 0; i < 100 && _store.Saved is null; i++)
        {
            await Task.Delay(10);
        }
    }

    private static Track NewTrack(string id) =>
        new(id, $"Titel {id}", "Künstler", "Album", TimeSpan.FromMinutes(3), new Uri($"file:///music/{id}.mp3"), TrackSource.Local,
            CoverUri: new Uri($"https://example.org/cover/{id}"), TrackNumber: 1, Year: 2024);

    private sealed class InMemoryQueueStore : ISavedQueueStore
    {
        public SavedQueue? Saved { get; set; }

        public Task<SavedQueue?> LoadAsync() => Task.FromResult(Saved);

        public Task SaveAsync(SavedQueue queue)
        {
            Saved = queue;
            return Task.CompletedTask;
        }
    }

    private sealed class NoAudiobookProgress : IAudiobookProgressStore
    {
        public Task<AudiobookProgress?> GetAsync(string bookId) => Task.FromResult<AudiobookProgress?>(null);

        public Task SaveAsync(string bookId, string trackId, TimeSpan position) => Task.CompletedTask;

        public Task<IReadOnlyList<AudiobookProgress>> GetRecentAsync(int limit = 10) =>
            Task.FromResult<IReadOnlyList<AudiobookProgress>>([]);
    }
}
