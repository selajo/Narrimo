using System.Text.Json;
using System.Text.Json.Serialization;
using Bard.Core.Audiobooks;
using Bard.Core.History;
using Bard.Core.Playlists;
using SQLite;

namespace Bard.Core.Backup;

/// <summary>
/// Inhalt einer Sicherungsdatei: alles, was der Nutzer selbst angesammelt hat und was sich nicht neu laden lässt.
/// Downloads und Songtexte fehlen absichtlich – die kommen wieder vom Server bzw. aus den Dateien.
/// </summary>
public sealed class BackupData
{
    public const string FormatName = "bard-backup";
    public const int CurrentVersion = 1;

    /// <summary>
    /// Immer <see cref="FormatName"/>; daran erkennt <see cref="AppBackup.RestoreAsync(Stream)"/> fremde JSON-Dateien.
    /// </summary>
    public string Format { get; set; } = "";

    public int Version { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public List<PlayRecord> Plays { get; set; } = [];

    public List<BackupPlaylist> Playlists { get; set; } = [];

    public List<AudiobookProgress> AudiobookProgress { get; set; } = [];
}

public sealed class BackupPlaylist
{
    public Playlist Playlist { get; set; } = new();

    public List<PlaylistEntry> Entries { get; set; } = [];
}

/// <summary>
/// Was beim Wiederherstellen tatsächlich dazugekommen ist (schon Vorhandenes zählt nicht).
/// </summary>
public sealed record BackupRestoreResult(int Plays, int Playlists, int AudiobookProgress)
{
    public bool IsEmpty => Plays == 0 && Playlists == 0 && AudiobookProgress == 0;
}

/// <summary>
/// Die Datei ist kein (lesbares) JSON oder keine Bard-Sicherung.
/// </summary>
public sealed record NotABackup;

/// <summary>
/// Die Sicherung stammt aus einer neueren App-Version, deren Format diese Version noch nicht kennt.
/// </summary>
public sealed record BackupFromNewerVersion(int Version);

/// <summary>
/// Ausgang von <see cref="AppBackup.RestoreAsync(Stream)"/>: entweder eingespielt oder einer der Gründe, warum nicht.
/// Kein Fehlerfall als Exception, damit der Aufrufer per <c>switch</c> jeden Ausgang behandeln muss.
/// </summary>
public union BackupRestoreOutcome(BackupRestoreResult, NotABackup, BackupFromNewerVersion);

/// <summary>
/// Sichert Hörverlauf (für den Jahresrückblick), Playlisten und Hörbuch-Fortschritt als JSON und liest sie wieder ein.
/// Beim Einlesen wird zusammengeführt statt überschrieben, damit man eine Sicherung auch mehrfach einspielen kann.
/// </summary>
public sealed class AppBackup(string databasePath)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        // Berechnete Eigenschaften wie PlayRecord.Listened oder PlaylistEntry.LocalPath nicht mitschreiben.
        IgnoreReadOnlyProperties = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly SQLiteAsyncConnection _db = new(databasePath);
    private Task? _init;

    public async Task<BackupData> CreateAsync()
    {
        await EnsureInitializedAsync();
        var entries = (await _db.Table<PlaylistEntry>().ToListAsync()).ToLookup(e => e.PlaylistId);
        return new BackupData
        {
            Format = BackupData.FormatName,
            Version = BackupData.CurrentVersion,
            CreatedAtUtc = DateTime.UtcNow,
            Plays = await _db.Table<PlayRecord>().OrderBy(r => r.PlayedAtUtc).ToListAsync(),
            Playlists = (await _db.Table<Playlist>().ToListAsync())
                .Select(p => new BackupPlaylist { Playlist = p, Entries = entries[p.Id].OrderBy(e => e.Position).ToList() })
                .ToList(),
            AudiobookProgress = await _db.Table<AudiobookProgress>().ToListAsync(),
        };
    }

    public async Task WriteAsync(Stream stream) =>
        await JsonSerializer.SerializeAsync(stream, await CreateAsync(), JsonOptions);

    public async Task<BackupRestoreOutcome> RestoreAsync(Stream stream)
    {
        BackupData? data;
        try
        {
            data = await JsonSerializer.DeserializeAsync<BackupData>(stream, JsonOptions);
        }
        catch (JsonException)
        {
            return new NotABackup();
        }

        if (data?.Format != BackupData.FormatName)
        {
            return new NotABackup();
        }

        if (data.Version > BackupData.CurrentVersion)
        {
            return new BackupFromNewerVersion(data.Version);
        }

        return await RestoreAsync(data);
    }

    /// <summary>
    /// Wiedergaben gelten als vorhanden, wenn Titel und Startzeit übereinstimmen; Playlisten, wenn sie zur selben Zeit
    /// angelegt wurden (auch wenn sie inzwischen umbenannt sind) – beides bleibt dann unverändert.
    /// Beim Hörbuch-Fortschritt gewinnt der neuere Stand.
    /// </summary>
    public async Task<BackupRestoreResult> RestoreAsync(BackupData data)
    {
        await EnsureInitializedAsync();
        var plays = 0;
        var playlists = 0;
        var progress = 0;
        await _db.RunInTransactionAsync(db =>
        {
            var knownPlays = db.Table<PlayRecord>().ToList().Select(r => (r.TrackId, r.PlayedAtUtc.Ticks)).ToHashSet();
            foreach (var play in data.Plays ?? [])
            {
                if (knownPlays.Add((play.TrackId, play.PlayedAtUtc.Ticks)))
                {
                    play.Id = 0;
                    db.Insert(play);
                    plays++;
                }
            }

            var knownPlaylists = db.Table<Playlist>().ToList().Select(p => p.CreatedAtUtc.Ticks).ToHashSet();
            foreach (var backup in data.Playlists ?? [])
            {
                if (!knownPlaylists.Add(backup.Playlist.CreatedAtUtc.Ticks))
                {
                    continue;
                }

                backup.Playlist.Id = 0;
                db.Insert(backup.Playlist);
                var entries = (backup.Entries ?? []).OrderBy(e => e.Position).ToList();
                for (var i = 0; i < entries.Count; i++)
                {
                    entries[i].Id = 0;
                    entries[i].PlaylistId = backup.Playlist.Id;
                    entries[i].Position = i;
                }

                db.InsertAll(entries, runInTransaction: false);
                playlists++;
            }

            foreach (var book in data.AudiobookProgress ?? [])
            {
                if (db.Find<AudiobookProgress>(book.BookId) is not { } current || current.UpdatedAtUtc < book.UpdatedAtUtc)
                {
                    db.InsertOrReplace(book);
                    progress++;
                }
            }
        });

        return new BackupRestoreResult(plays, playlists, progress);
    }

    /// <summary>
    /// Die Tabellen gehören den einzelnen Stores; hier nur anlegen, falls die App sie noch nie gebraucht hat.
    /// </summary>
    private Task EnsureInitializedAsync() =>
        _init ??= _db.CreateTablesAsync<PlayRecord, Playlist, PlaylistEntry, AudiobookProgress>();
}
