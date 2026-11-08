using SQLite;

namespace Bard.Core.Audiobooks;

public sealed class SqliteAudiobookProgressStore(string databasePath) : IAudiobookProgressStore
{
    private readonly SQLiteAsyncConnection _db = new(databasePath);
    private Task? _init;

    public async Task<AudiobookProgress?> GetAsync(string bookId)
    {
        await EnsureInitializedAsync();
        return await _db.FindAsync<AudiobookProgress>(bookId);
    }

    public async Task SaveAsync(string bookId, string trackId, TimeSpan position)
    {
        await EnsureInitializedAsync();
        await _db.InsertOrReplaceAsync(new AudiobookProgress
        {
            BookId = bookId,
            TrackId = trackId,
            PositionMs = (long)position.TotalMilliseconds,
            UpdatedAtUtc = DateTime.UtcNow,
        });
    }

    public async Task<IReadOnlyList<AudiobookProgress>> GetRecentAsync(int limit = 10)
    {
        await EnsureInitializedAsync();
        return await _db.Table<AudiobookProgress>()
            .OrderByDescending(p => p.UpdatedAtUtc)
            .Take(limit)
            .ToListAsync();
    }

    private Task EnsureInitializedAsync() => _init ??= _db.CreateTableAsync<AudiobookProgress>();
}
