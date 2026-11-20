using Bard.Core.Audiobooks;

namespace Bard.Core.Tests;

[Collection(SqliteCollection.Name)]
public sealed class AudiobookProgressStoreTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"bard-test-{Guid.NewGuid()}.db");

    [Fact]
    public async Task SaveAsync_ThenGetAsync_ReturnsLatestPosition()
    {
        var store = new SqliteAudiobookProgressStore(_dbPath);

        await store.SaveAsync("book-1", "chapter-3", TimeSpan.FromMinutes(12));
        await store.SaveAsync("book-1", "chapter-4", TimeSpan.FromSeconds(42));

        var progress = await store.GetAsync("book-1");

        Assert.NotNull(progress);
        Assert.Equal("chapter-4", progress.TrackId);
        Assert.Equal(TimeSpan.FromSeconds(42), progress.Position);
    }

    [Fact]
    public async Task GetAsync_ReturnsNull_ForUnknownBook()
    {
        var store = new SqliteAudiobookProgressStore(_dbPath);

        Assert.Null(await store.GetAsync("unknown"));
    }

    public void Dispose()
    {
        SQLite.SQLiteAsyncConnection.ResetPool();
        File.Delete(_dbPath);
    }
}
