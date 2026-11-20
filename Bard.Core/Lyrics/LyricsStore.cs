using SQLite;

namespace Bard.Core.Lyrics;

/// <summary>
/// Vom Server geholter Songtext, damit er auch ohne Verbindung da ist (vor allem bei Downloads).
/// <see cref="Text"/> ist LRC oder reiner Text, siehe <see cref="SongLyrics.ToText"/>.
/// </summary>
public sealed class CachedLyrics
{
    [PrimaryKey]
    public string TrackId { get; set; } = "";

    public string Text { get; set; } = "";

    public DateTime FetchedAtUtc { get; set; }
}

public interface ILyricsStore
{
    Task<CachedLyrics?> GetAsync(string trackId);

    Task SaveAsync(CachedLyrics lyrics);

    Task DeleteAsync(string trackId);
}

public sealed class SqliteLyricsStore(string databasePath) : ILyricsStore
{
    private readonly SQLiteAsyncConnection _db = new(databasePath);
    private Task? _init;

    public async Task<CachedLyrics?> GetAsync(string trackId)
    {
        await EnsureInitializedAsync();
        return await _db.FindAsync<CachedLyrics>(trackId);
    }

    public async Task SaveAsync(CachedLyrics lyrics)
    {
        await EnsureInitializedAsync();
        await _db.InsertOrReplaceAsync(lyrics);
    }

    public async Task DeleteAsync(string trackId)
    {
        await EnsureInitializedAsync();
        await _db.DeleteAsync<CachedLyrics>(trackId);
    }

    private Task EnsureInitializedAsync() => _init ??= _db.CreateTableAsync<CachedLyrics>();
}
