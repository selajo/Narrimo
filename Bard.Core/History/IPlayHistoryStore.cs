using SQLite;

namespace Bard.Core.History;

public interface IPlayHistoryStore
{
    /// <summary>
    /// Neue Wiedergabe speichern oder eine schon gespeicherte (Id &gt; 0) aktualisieren.
    /// </summary>
    Task SaveAsync(PlayRecord record);

    /// <summary>
    /// Alle Wiedergaben (auch übersprungene), die im Zeitraum [<paramref name="fromUtc"/>, <paramref name="toUtc"/>) begonnen haben.
    /// </summary>
    Task<IReadOnlyList<PlayRecord>> GetBetweenAsync(DateTime fromUtc, DateTime toUtc);

    /// <summary>
    /// Beginn der ältesten (nicht übersprungenen) Wiedergabe; null, wenn noch nichts gehört wurde.
    /// </summary>
    Task<DateTime?> GetFirstPlayedAtAsync();
}

public sealed class SqlitePlayHistoryStore(string databasePath) : IPlayHistoryStore
{
    private readonly SQLiteAsyncConnection _db = new(databasePath);
    private Task? _init;

    public async Task SaveAsync(PlayRecord record)
    {
        await EnsureInitializedAsync();
        if (record.Id == 0)
        {
            await _db.InsertAsync(record);
        }
        else
        {
            await _db.UpdateAsync(record);
        }
    }

    public async Task<IReadOnlyList<PlayRecord>> GetBetweenAsync(DateTime fromUtc, DateTime toUtc)
    {
        await EnsureInitializedAsync();
        return await _db.Table<PlayRecord>()
            .Where(r => r.PlayedAtUtc >= fromUtc && r.PlayedAtUtc < toUtc)
            .ToListAsync();
    }

    public async Task<DateTime?> GetFirstPlayedAtAsync()
    {
        await EnsureInitializedAsync();
        var first = await _db.Table<PlayRecord>().Where(r => !r.Skipped).OrderBy(r => r.PlayedAtUtc).FirstOrDefaultAsync();
        return first?.PlayedAtUtc;
    }

    private Task EnsureInitializedAsync() => _init ??= _db.CreateTableAsync<PlayRecord>();
}
