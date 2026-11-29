using Bard.Core.Models;
using Bard.Core.Playlists;

namespace Bard.Core.Tests;

[Collection(SqliteCollection.Name)]
public sealed class PlaylistStoreTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"bard-test-{Guid.NewGuid()}.db");

    [Fact]
    public async Task CreateAndAdd_ListsPlaylistWithCountAndDuration()
    {
        var store = new SqlitePlaylistStore(_dbPath);
        var playlist = await store.CreateAsync("  Sommer  ");

        var added = await store.AddAsync(playlist.Id, [Entry("local:a.mp3", 60), Entry("subsonic:1", 120)]);

        Assert.Equal(2, added);
        var summary = Assert.Single(await store.GetAllAsync());
        Assert.Equal("Sommer", summary.Playlist.Name);
        Assert.Equal(2, summary.TrackCount);
        Assert.Equal(TimeSpan.FromMinutes(3), summary.Duration);
    }

    [Fact]
    public async Task AddAsync_SkipsTracksAlreadyInPlaylist_AndAppendsAtEnd()
    {
        var store = new SqlitePlaylistStore(_dbPath);
        var playlist = await store.CreateAsync("Mix");
        await store.AddAsync(playlist.Id, [Entry("local:a.mp3"), Entry("local:b.mp3")]);

        var added = await store.AddAsync(playlist.Id, [Entry("local:b.mp3"), Entry("local:c.mp3")]);

        Assert.Equal(1, added);
        Assert.Equal(["local:a.mp3", "local:b.mp3", "local:c.mp3"], (await store.GetEntriesAsync(playlist.Id)).Select(e => e.TrackId));
    }

    [Fact]
    public async Task ReorderAndRemove_KeepOrder()
    {
        var store = new SqlitePlaylistStore(_dbPath);
        var playlist = await store.CreateAsync("Mix");
        await store.AddAsync(playlist.Id, [Entry("local:a.mp3"), Entry("local:b.mp3"), Entry("local:c.mp3")]);
        var entries = await store.GetEntriesAsync(playlist.Id);

        await store.ReorderAsync(playlist.Id, [entries[2].Id, entries[0].Id, entries[1].Id]);
        await store.RemoveAsync(entries[0].Id);

        Assert.Equal(["local:c.mp3", "local:b.mp3"], (await store.GetEntriesAsync(playlist.Id)).Select(e => e.TrackId));
    }

    [Fact]
    public async Task ReplaceAsync_ReplacesAllEntries_OnlyInThatPlaylist()
    {
        var store = new SqlitePlaylistStore(_dbPath);
        var playlist = await store.CreateAsync("Top 50 2026");
        var other = await store.CreateAsync("Mix");
        await store.AddAsync(playlist.Id, [Entry("local:a.mp3"), Entry("local:b.mp3")]);
        await store.AddAsync(other.Id, [Entry("local:a.mp3")]);

        await store.ReplaceAsync(playlist.Id, [Entry("local:c.mp3"), Entry("local:a.mp3")]);

        var entries = await store.GetEntriesAsync(playlist.Id);
        Assert.Equal(["local:c.mp3", "local:a.mp3"], entries.Select(e => e.TrackId));
        Assert.Equal([0, 1], entries.Select(e => e.Position));
        Assert.Single(await store.GetEntriesAsync(other.Id));
    }

    [Fact]
    public async Task RenameAndDelete()
    {
        var store = new SqlitePlaylistStore(_dbPath);
        var keep = await store.CreateAsync("B");
        var gone = await store.CreateAsync("A");
        await store.AddAsync(gone.Id, [Entry("local:a.mp3")]);

        await store.RenameAsync(keep.Id, "C");
        await store.DeleteAsync(gone.Id);

        Assert.Equal("C", Assert.Single(await store.GetAllAsync()).Playlist.Name);
        Assert.Empty(await store.GetEntriesAsync(gone.Id));
    }

    [Fact]
    public async Task SetCoverAsync_IsStored()
    {
        var store = new SqlitePlaylistStore(_dbPath);
        var playlist = await store.CreateAsync("Mix");
        Assert.Equal(PlaylistCoverStyle.Mosaic, playlist.CoverStyle);

        await store.SetCoverAsync(playlist.Id, PlaylistCoverStyle.Generated, 3);

        var loaded = await store.GetAsync(playlist.Id);
        Assert.Equal(PlaylistCoverStyle.Generated, loaded!.CoverStyle);
        Assert.Equal(3, loaded.CoverVariant);
    }

    [Fact]
    public void FromTrack_StoresDownloadedTrackAsSubsonic_WithoutCredentials()
    {
        var track = new Track("subsonic:42", "Song", "Artist", "Album", TimeSpan.FromSeconds(90),
            new Uri("content://media/external/audio/media/7"), TrackSource.Downloaded,
            CoverUri: new Uri("https://music.example/rest/getCoverArt?id=al-9&size=512&u=me&t=secret"));

        var entry = PlaylistEntry.FromTrack(track);

        Assert.Equal(TrackSource.Subsonic, entry.Source);
        Assert.Equal("42", entry.SubsonicSongId);
        Assert.Equal("al-9", entry.CoverArtId);
        Assert.Equal(90_000, entry.DurationMs);
    }

    internal static PlaylistEntry Entry(string trackId, int seconds = 60) => new()
    {
        TrackId = trackId,
        Title = trackId,
        DurationMs = seconds * 1000,
        Source = trackId.StartsWith("subsonic:") ? TrackSource.Subsonic : TrackSource.Local,
    };

    public void Dispose()
    {
        SQLite.SQLiteAsyncConnection.ResetPool();
        File.Delete(_dbPath);
    }
}
