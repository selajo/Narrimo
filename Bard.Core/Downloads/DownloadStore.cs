using SQLite;

namespace Bard.Core.Downloads;

/// <summary>
/// Ein heruntergeladener Titel. Titel/Album werden mitgespeichert, damit die Download-Übersicht
/// ohne Server auskommt (bei Einträgen aus älteren Versionen fehlen sie).
/// </summary>
public sealed class DownloadedTrack
{
    [PrimaryKey]
    public string TrackId { get; set; } = "";

    public string LocalUri { get; set; } = "";

    public string? Title { get; set; }

    public string? Artist { get; set; }

    [Indexed]
    public string? AlbumId { get; set; }

    public string? AlbumName { get; set; }

    public int? TrackNumber { get; set; }

    public int? DiscNumber { get; set; }

    public int? DurationSeconds { get; set; }

    public string? Genre { get; set; }

    public int? Year { get; set; }

    public long SizeBytes { get; set; }

    public DateTime DownloadedAtUtc { get; set; }
}

public interface IDownloadStore
{
    Task<DownloadedTrack?> GetAsync(string trackId);

    Task<IReadOnlyList<DownloadedTrack>> GetAllAsync();

    Task SaveAsync(DownloadedTrack track);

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

    public async Task<IReadOnlyList<DownloadedTrack>> GetAllAsync()
    {
        await EnsureInitializedAsync();
        return await _db.Table<DownloadedTrack>().ToListAsync();
    }

    public async Task SaveAsync(DownloadedTrack track)
    {
        await EnsureInitializedAsync();
        await _db.InsertOrReplaceAsync(track);
    }

    public async Task DeleteAsync(string trackId)
    {
        await EnsureInitializedAsync();
        await _db.DeleteAsync<DownloadedTrack>(trackId);
    }

    // CreateTable ergänzt neue Spalten in bestehenden Datenbanken automatisch.
    private Task EnsureInitializedAsync() => _init ??= _db.CreateTableAsync<DownloadedTrack>();
}
