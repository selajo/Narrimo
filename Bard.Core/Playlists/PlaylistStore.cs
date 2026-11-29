using SQLite;

namespace Bard.Core.Playlists;

public interface IPlaylistStore
{
    /// <summary>
    /// Alle Playlisten mit Anzahl und Dauer, nach Name sortiert.
    /// </summary>
    Task<IReadOnlyList<PlaylistSummary>> GetAllAsync();

    Task<Playlist?> GetAsync(int playlistId);

    Task<Playlist> CreateAsync(string name);

    Task RenameAsync(int playlistId, string name);

    /// <summary>
    /// Merkt sich, welches Cover die Playlist zeigt (und welche Variante des Titelbilds).
    /// </summary>
    Task SetCoverAsync(int playlistId, PlaylistCoverStyle style, int variant);

    /// <summary>
    /// Löscht die Playlist samt ihren Einträgen.
    /// </summary>
    Task DeleteAsync(int playlistId);

    /// <summary>
    /// Die Titel der Playlist in ihrer Reihenfolge.
    /// </summary>
    Task<IReadOnlyList<PlaylistEntry>> GetEntriesAsync(int playlistId);

    /// <summary>
    /// Hängt Titel ans Ende an. Mit <paramref name="skipDuplicates"/> werden Titel übergangen, die schon drin sind.
    /// Liefert die Anzahl der tatsächlich hinzugefügten Titel.
    /// </summary>
    Task<int> AddAsync(int playlistId, IEnumerable<PlaylistEntry> entries, bool skipDuplicates = true);

    /// <summary>
    /// Ersetzt alle Titel der Playlist durch <paramref name="entries"/> (in dieser Reihenfolge).
    /// </summary>
    Task ReplaceAsync(int playlistId, IEnumerable<PlaylistEntry> entries);

    Task RemoveAsync(int entryId);

    /// <summary>
    /// Legt die Reihenfolge fest: <paramref name="entryIds"/> enthält die Einträge der Playlist, der erste zuerst.
    /// </summary>
    Task ReorderAsync(int playlistId, IReadOnlyList<int> entryIds);
}

public sealed class SqlitePlaylistStore(string databasePath) : IPlaylistStore
{
    private readonly SQLiteAsyncConnection _db = new(databasePath);
    private Task? _init;

    public async Task<IReadOnlyList<PlaylistSummary>> GetAllAsync()
    {
        await EnsureInitializedAsync();
        var playlists = await _db.Table<Playlist>().ToListAsync();
        var entries = (await _db.Table<PlaylistEntry>().ToListAsync()).ToLookup(e => e.PlaylistId);
        return playlists
            .Select(p => new PlaylistSummary(
                p,
                entries[p.Id].Count(),
                TimeSpan.FromMilliseconds(entries[p.Id].Sum(e => e.DurationMs ?? 0))))
            .OrderBy(s => s.Playlist.Name, NaturalStringComparer.Instance)
            .ToList();
    }

    public async Task<Playlist?> GetAsync(int playlistId)
    {
        await EnsureInitializedAsync();
        return await _db.FindAsync<Playlist>(playlistId);
    }

    public async Task<Playlist> CreateAsync(string name)
    {
        await EnsureInitializedAsync();
        var now = DateTime.UtcNow;
        var playlist = new Playlist { Name = name.Trim(), CreatedAtUtc = now, UpdatedAtUtc = now };
        await _db.InsertAsync(playlist);
        return playlist;
    }

    public async Task SetCoverAsync(int playlistId, PlaylistCoverStyle style, int variant)
    {
        await EnsureInitializedAsync();
        await _db.ExecuteAsync(
            $"UPDATE {nameof(Playlist)} SET {nameof(Playlist.CoverStyle)} = ?, {nameof(Playlist.CoverVariant)} = ? WHERE {nameof(Playlist.Id)} = ?",
            (int)style, variant, playlistId);
    }

    public async Task RenameAsync(int playlistId, string name)
    {
        await EnsureInitializedAsync();
        if (await _db.FindAsync<Playlist>(playlistId) is { } playlist)
        {
            playlist.Name = name.Trim();
            playlist.UpdatedAtUtc = DateTime.UtcNow;
            await _db.UpdateAsync(playlist);
        }
    }

    public async Task DeleteAsync(int playlistId)
    {
        await EnsureInitializedAsync();
        await _db.RunInTransactionAsync(db =>
        {
            db.Execute($"DELETE FROM {nameof(PlaylistEntry)} WHERE {nameof(PlaylistEntry.PlaylistId)} = ?", playlistId);
            db.Delete<Playlist>(playlistId);
        });
    }

    public async Task<IReadOnlyList<PlaylistEntry>> GetEntriesAsync(int playlistId)
    {
        await EnsureInitializedAsync();
        return await _db.Table<PlaylistEntry>()
            .Where(e => e.PlaylistId == playlistId)
            .OrderBy(e => e.Position)
            .ToListAsync();
    }

    public async Task<int> AddAsync(int playlistId, IEnumerable<PlaylistEntry> entries, bool skipDuplicates = true)
    {
        await EnsureInitializedAsync();
        var existing = await GetEntriesAsync(playlistId);
        var known = existing.Select(e => e.TrackId).ToHashSet(StringComparer.Ordinal);
        var position = existing.Count == 0 ? 0 : existing[^1].Position + 1;

        var added = new List<PlaylistEntry>();
        foreach (var entry in entries)
        {
            if (skipDuplicates && !known.Add(entry.TrackId))
            {
                continue;
            }

            entry.Id = 0;
            entry.PlaylistId = playlistId;
            entry.Position = position++;
            added.Add(entry);
        }

        if (added.Count > 0)
        {
            await _db.RunInTransactionAsync(db =>
            {
                db.InsertAll(added, runInTransaction: false);
                Touch(db, playlistId);
            });
        }

        return added.Count;
    }

    public async Task ReplaceAsync(int playlistId, IEnumerable<PlaylistEntry> entries)
    {
        await EnsureInitializedAsync();
        var replacement = entries.Select((entry, i) =>
        {
            entry.Id = 0;
            entry.PlaylistId = playlistId;
            entry.Position = i;
            return entry;
        }).ToList();

        await _db.RunInTransactionAsync(db =>
        {
            db.Execute($"DELETE FROM {nameof(PlaylistEntry)} WHERE {nameof(PlaylistEntry.PlaylistId)} = ?", playlistId);
            db.InsertAll(replacement, runInTransaction: false);
            Touch(db, playlistId);
        });
    }

    public async Task RemoveAsync(int entryId)
    {
        await EnsureInitializedAsync();
        if (await _db.FindAsync<PlaylistEntry>(entryId) is { } entry)
        {
            await _db.RunInTransactionAsync(db =>
            {
                db.Delete<PlaylistEntry>(entryId);
                Touch(db, entry.PlaylistId);
            });
        }
    }

    public async Task ReorderAsync(int playlistId, IReadOnlyList<int> entryIds)
    {
        await EnsureInitializedAsync();
        await _db.RunInTransactionAsync(db =>
        {
            for (var i = 0; i < entryIds.Count; i++)
            {
                db.Execute(
                    $"UPDATE {nameof(PlaylistEntry)} SET {nameof(PlaylistEntry.Position)} = ? WHERE {nameof(PlaylistEntry.Id)} = ? AND {nameof(PlaylistEntry.PlaylistId)} = ?",
                    i, entryIds[i], playlistId);
            }

            Touch(db, playlistId);
        });
    }

    private static void Touch(SQLiteConnection db, int playlistId) =>
        db.Execute($"UPDATE {nameof(Playlist)} SET {nameof(Playlist.UpdatedAtUtc)} = ? WHERE {nameof(Playlist.Id)} = ?", DateTime.UtcNow.Ticks, playlistId);

    private Task EnsureInitializedAsync() => _init ??= _db.CreateTablesAsync<Playlist, PlaylistEntry>();
}
