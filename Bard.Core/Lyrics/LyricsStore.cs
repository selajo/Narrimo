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

/// <summary>
/// Liegt in einer eigenen Datenbank, damit der Cache nicht in die Android-Sicherung von bard.db wandert.
/// Früher stand er in bard.db; <paramref name="legacyDatabasePath"/> wird beim ersten Zugriff hierher umgezogen.
/// </summary>
public sealed class SqliteLyricsStore(string databasePath, string? legacyDatabasePath = null) : ILyricsStore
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

    private Task EnsureInitializedAsync() => _init ??= InitializeAsync();

    private async Task InitializeAsync()
    {
        await _db.CreateTableAsync<CachedLyrics>();
        if (legacyDatabasePath is null || !File.Exists(legacyDatabasePath))
        {
            return;
        }

        try
        {
            await Task.Run(MoveFromLegacyDatabase);
        }
        catch (SQLiteException)
        {
            // Nur ein Cache: Klappt der Umzug nicht (z. B. bard.db gerade gesperrt), beim nächsten Start noch mal.
        }
    }

    /// <summary>
    /// ATTACH geht nicht innerhalb einer Transaktion, deshalb eine eigene Verbindung nur für den Umzug.
    /// </summary>
    private void MoveFromLegacyDatabase()
    {
        using var db = new SQLiteConnection(databasePath);
        db.Execute("ATTACH DATABASE ? AS legacy", legacyDatabasePath!);
        try
        {
            if (db.ExecuteScalar<int>($"SELECT count(*) FROM legacy.sqlite_master WHERE type = 'table' AND name = '{nameof(CachedLyrics)}'") > 0)
            {
                const string columns = $"{nameof(CachedLyrics.TrackId)}, {nameof(CachedLyrics.Text)}, {nameof(CachedLyrics.FetchedAtUtc)}";
                db.RunInTransaction(() =>
                {
                    db.Execute($"INSERT OR IGNORE INTO {nameof(CachedLyrics)} ({columns}) SELECT {columns} FROM legacy.{nameof(CachedLyrics)}");
                    db.Execute($"DROP TABLE legacy.{nameof(CachedLyrics)}");
                });
                // DROP TABLE gibt den Platz nicht frei; für die Android-Sicherung zählt aber die Dateigröße.
                db.Execute("VACUUM legacy");
            }
        }
        finally
        {
            db.Execute("DETACH DATABASE legacy");
        }
    }
}
