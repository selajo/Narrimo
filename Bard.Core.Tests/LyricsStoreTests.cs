using Bard.Core.Lyrics;
using Bard.Core.Playlists;
using SQLite;

namespace Bard.Core.Tests;

[Collection(SqliteCollection.Name)]
public sealed class LyricsStoreTests : IDisposable
{
    private readonly string _legacyPath = Path.Combine(Path.GetTempPath(), $"bard-test-{Guid.NewGuid()}.db");
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"bard-test-{Guid.NewGuid()}.db");

    [Fact]
    public async Task MovesCachedLyricsOutOfLegacyDatabase_AndLeavesOtherTablesAlone()
    {
        await new SqliteLyricsStore(_legacyPath).SaveAsync(new CachedLyrics { TrackId = "subsonic:1", Text = "La la la", FetchedAtUtc = DateTime.UtcNow });
        await new SqlitePlaylistStore(_legacyPath).CreateAsync("Sommer");

        var store = new SqliteLyricsStore(_dbPath, _legacyPath);

        Assert.Equal("La la la", (await store.GetAsync("subsonic:1"))!.Text);
        var legacy = new SQLiteAsyncConnection(_legacyPath);
        Assert.Equal(0, await legacy.ExecuteScalarAsync<int>("SELECT count(*) FROM sqlite_master WHERE name = 'CachedLyrics'"));
        Assert.Single(await new SqlitePlaylistStore(_legacyPath).GetAllAsync());
    }

    [Fact]
    public async Task WorksWithoutLegacyDatabase()
    {
        var store = new SqliteLyricsStore(_dbPath, _legacyPath);

        await store.SaveAsync(new CachedLyrics { TrackId = "subsonic:1", Text = "Hallo" });

        Assert.Equal("Hallo", (await store.GetAsync("subsonic:1"))!.Text);
    }

    public void Dispose()
    {
        SQLiteAsyncConnection.ResetPool();
        File.Delete(_legacyPath);
        File.Delete(_dbPath);
    }
}
