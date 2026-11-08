using SQLite;

namespace Bard.Core.Downloads;

public sealed class DownloadedTrack
{
    [PrimaryKey]
    public string TrackId { get; set; } = "";

    public string LocalUri { get; set; } = "";

    public DateTime DownloadedAtUtc { get; set; }
}

public interface IDownloadStore
{
    Task<DownloadedTrack?> GetAsync(string trackId);

    Task SaveAsync(string trackId, Uri localUri);

    Task DeleteAsync(string trackId);
}

public sealed class SqliteDownloadStore(string databasePath) : IDownloadStore
{
    private readonly SQLiteAsyncConnection _db = new(databasePath);
    private Task? _init;

    public async Task<DownloadedTrack?> GetAsync(string trackId)
    {
        await EnsureInitializedAsync();
        return await _db.FindAsync<DownloadedTrack>(trackId);
    }

    public async Task SaveAsync(string trackId, Uri localUri)
    {
        await EnsureInitializedAsync();
        await _db.InsertOrReplaceAsync(new DownloadedTrack
        {
            TrackId = trackId,
            LocalUri = localUri.ToString(),
            DownloadedAtUtc = DateTime.UtcNow,
        });
    }

    public async Task DeleteAsync(string trackId)
    {
        await EnsureInitializedAsync();
        await _db.DeleteAsync<DownloadedTrack>(trackId);
    }

    private Task EnsureInitializedAsync() => _init ??= _db.CreateTableAsync<DownloadedTrack>();
}
