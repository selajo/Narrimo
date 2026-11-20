using System.Collections.Concurrent;
using Bard.Core.Models;
using Bard.Core.Subsonic;

namespace Bard.Core.Downloads;

public enum DownloadPhase
{
    Queued,
    Running,
    Completed,
    Failed,
    Cancelled,
}

/// <param name="Id">Album-ID bzw. <see cref="DownloadManager.SongJobId"/> bei einzelnen Titeln.</param>
/// <param name="Name">Album- bzw. Titelname für die Anzeige.</param>
/// <param name="BytesTotal">Größe aller Titel laut Server; 0, wenn der Server keine Größen liefert.</param>
/// <param name="AlbumId">Album, zu dem der Download gehört – auch bei einzelnen Titeln.</param>
public sealed record DownloadStatus(
    string Id,
    string Name,
    int Done,
    int Total,
    DownloadPhase Phase,
    string? Error = null,
    long BytesDone = 0,
    long BytesTotal = 0,
    string? AlbumId = null)
{
    public bool IsSongJob => Id.StartsWith(SongJobPrefix, StringComparison.Ordinal);

    internal const string SongJobPrefix = "song:";

    public bool IsActive => Phase is DownloadPhase.Queued or DownloadPhase.Running;

    /// <summary>
    /// 0 bis 1 für einen Fortschrittsbalken: nach Bytes, wenn der Server Größen liefert, sonst nach Titeln.
    /// </summary>
    public double Fraction => BytesTotal > 0
        ? Math.Clamp((double)BytesDone / BytesTotal, 0, 1)
        : Total > 0 ? (double)Done / Total : 0;
}

/// <summary>
/// Ein Album in der Download-Übersicht (auch wenn nur einzelne Titel daraus heruntergeladen sind).
/// </summary>
public sealed record DownloadedAlbum(string AlbumId, string Name, string? Artist, IReadOnlyList<DownloadedTrack> Tracks)
{
    public long SizeBytes => Tracks.Sum(t => t.SizeBytes);
}

/// <summary>
/// Lädt Subsonic-Alben und -Titel nach Music/Bard/&lt;Interpret&gt;/&lt;Album&gt;/ und merkt sich, wo sie liegen,
/// damit sie danach offline abgespielt werden. Downloads laufen nacheinander und können abgebrochen werden.
/// </summary>
public sealed class DownloadManager(IDownloadStore store, IMediaFileWriter writer)
{
    public const string RootFolder = "Music/Bard/";

    // Byte-Fortschritt höchstens alle 250 ms melden, sonst kommen pro Sekunde hunderte Ereignisse.
    private static readonly TimeSpan ByteProgressInterval = TimeSpan.FromMilliseconds(250);

    private readonly SemaphoreSlim _queue = new(1, 1);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _cancellation = new();
    private readonly ConcurrentDictionary<string, DownloadStatus> _status = new();

    // Reihenfolge, in der die Downloads angestoßen wurden; in dieser Reihenfolge arbeitet sie auch die Warteschlange ab.
    private readonly ConcurrentDictionary<string, long> _order = new();
    private long _nextOrder;

    /// <summary>
    /// Jede Änderung an einem Download (Warteschlange, Fortschritt, Ende).
    /// </summary>
    public event EventHandler<DownloadStatus>? StatusChanged;

    public bool HasActiveDownloads => !_status.IsEmpty;

    /// <summary>
    /// Alle laufenden und wartenden Downloads, der laufende zuerst, danach in der Reihenfolge, in der sie drankommen.
    /// </summary>
    public IReadOnlyList<DownloadStatus> ActiveDownloads =>
        _status.Values
            .OrderBy(s => s.Phase == DownloadPhase.Running ? 0 : 1)
            .ThenBy(s => _order.GetValueOrDefault(s.Id, long.MaxValue))
            .ToList();

    /// <summary>
    /// Kennung, unter der der Download eines einzelnen Titels läuft (für Status und Abbrechen).
    /// </summary>
    public static string SongJobId(string songId) => $"{DownloadStatus.SongJobPrefix}{songId}";

    /// <summary>
    /// Status eines laufenden oder wartenden Downloads, sonst null.
    /// </summary>
    public DownloadStatus? GetStatus(string id) => _status.GetValueOrDefault(id);

    public void Cancel(string id)
    {
        if (_cancellation.TryGetValue(id, out var cts))
        {
            cts.Cancel();
        }
    }

    /// <summary>
    /// Ersetzt den Stream durch die lokale Datei, falls der Titel heruntergeladen ist.
    /// </summary>
    public async Task<Track> ResolveAsync(Track track) =>
        await GetLocalUriAsync(track.Id) is { } localUri
            ? track with { StreamUri = localUri, Source = TrackSource.Downloaded }
            : track;

    public async Task<bool> IsDownloadedAsync(string trackId) => await GetLocalUriAsync(trackId) is not null;

    /// <summary>
    /// Alle heruntergeladenen Titel, nach Album gruppiert. Einträge, deren Datei außerhalb der App
    /// gelöscht wurde, werden dabei entfernt.
    /// </summary>
    public async Task<IReadOnlyList<DownloadedAlbum>> GetDownloadedAlbumsAsync()
    {
        var existing = new List<DownloadedTrack>();
        foreach (var track in await store.GetAllAsync())
        {
            if (writer.Exists(new Uri(track.LocalUri)))
            {
                existing.Add(track);
            }
            else
            {
                await store.DeleteAsync(track.TrackId);
            }
        }

        return existing
            .GroupBy(t => t.AlbumId ?? "")
            .Select(g => new DownloadedAlbum(
                g.Key,
                g.First().AlbumName ?? Library.LibraryGrouper.UnknownAlbum,
                g.First().Artist,
                g.OrderBy(t => t.DiscNumber ?? 1)
                    .ThenBy(t => t.TrackNumber ?? int.MaxValue)
                    .ThenBy(t => t.Title, NaturalStringComparer.Instance)
                    .ToList()))
            .OrderBy(a => a.Artist, NaturalStringComparer.Instance)
            .ThenBy(a => a.Name, NaturalStringComparer.Instance)
            .ToList();
    }

    /// <summary>
    /// Ergänzt Titel/Album bei Downloads aus älteren Versionen, die das noch nicht gespeichert haben.
    /// </summary>
    public async Task FillMissingMetadataAsync(SubsonicAlbum album, IReadOnlyList<SubsonicSong> songs)
    {
        foreach (var song in songs)
        {
            if (await store.GetAsync(SubsonicClient.TrackId(song.Id)) is { AlbumId: null } track)
            {
                track.Title = song.Title;
                track.Artist = album.Artist ?? song.Artist;
                track.AlbumId = album.Id;
                track.AlbumName = album.Name;
                track.TrackNumber = song.Track;
                track.DiscNumber = song.DiscNumber;
                track.DurationSeconds = song.Duration;
                track.SizeBytes = song.Size ?? 0;
                await store.SaveAsync(track);
            }
        }
    }

    /// <summary>
    /// Macht aus einem Download einen abspielbaren Titel – ohne Server, direkt aus der lokalen Datei.
    /// </summary>
    public static Track ToTrack(DownloadedTrack track) => new(
        Id: track.TrackId,
        Title: track.Title ?? "Unbekannt",
        Artist: track.Artist,
        Album: track.AlbumName,
        Duration: track.DurationSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : null,
        StreamUri: new Uri(track.LocalUri),
        Source: TrackSource.Downloaded,
        Genre: track.Genre,
        Year: track.Year);

    /// <summary>
    /// Löscht eine heruntergeladene Datei anhand ihrer MediaStore-Adresse (z. B. aus der lokalen Bibliothek).
    /// Die Adressen können sich im Speicher-Namen unterscheiden ("external" vs. "external_primary"),
    /// deshalb wird über die Datei-ID am Ende verglichen.
    /// </summary>
    public async Task DeleteLocalFileAsync(Uri localUri)
    {
        var mediaId = localUri.Segments.LastOrDefault();
        var entry = (await store.GetAllAsync()).FirstOrDefault(t => new Uri(t.LocalUri).Segments.LastOrDefault() == mediaId);

        await writer.DeleteAsync(localUri);
        if (entry is not null)
        {
            await store.DeleteAsync(entry.TrackId);
        }
    }

    /// <summary>
    /// True für Dateien, die Bard selbst heruntergeladen hat (Ordner Music/Bard/).
    /// </summary>
    public static bool IsBardDownloadFolder(string relativeFolder) =>
        relativeFolder.StartsWith(RootFolder, StringComparison.OrdinalIgnoreCase);

    public async Task DeleteTrackAsync(string trackId)
    {
        if (await store.GetAsync(trackId) is { } track)
        {
            await writer.DeleteAsync(new Uri(track.LocalUri));
            await store.DeleteAsync(trackId);
        }
    }

    /// <summary>
    /// Löscht alle heruntergeladenen Titel des Albums.
    /// </summary>
    public async Task DeleteAlbumAsync(string albumId)
    {
        foreach (var track in (await store.GetAllAsync()).Where(t => t.AlbumId == albumId))
        {
            await writer.DeleteAsync(new Uri(track.LocalUri));
            await store.DeleteAsync(track.TrackId);
        }
    }

    /// <summary>
    /// Lädt alle noch fehlenden Titel des Albums. Wirft nicht, sondern meldet das Ergebnis über
    /// <see cref="StatusChanged"/> und den Rückgabewert.
    /// </summary>
    public Task<DownloadPhase> DownloadAlbumAsync(SubsonicClient client, SubsonicAlbum album, IReadOnlyList<SubsonicSong> songs) =>
        RunAsync(client, album.Id, album.Name, album, songs);

    /// <summary>
    /// Lädt einen einzelnen Titel in denselben Ordner, in dem auch das ganze Album landen würde.
    /// </summary>
    public Task<DownloadPhase> DownloadSongAsync(SubsonicClient client, SubsonicAlbum album, SubsonicSong song) =>
        RunAsync(client, SongJobId(song.Id), song.Title, album, [song]);

    private async Task<DownloadPhase> RunAsync(SubsonicClient client, string id, string name, SubsonicAlbum album, IReadOnlyList<SubsonicSong> songs)
    {
        using var cts = new CancellationTokenSource();
        if (!_cancellation.TryAdd(id, cts))
        {
            return DownloadPhase.Queued; // läuft schon
        }

        _order[id] = Interlocked.Increment(ref _nextOrder);
        var bytesTotal = songs.Sum(s => s.Size ?? 0);
        var status = Report(new DownloadStatus(id, name, 0, songs.Count, DownloadPhase.Queued, BytesTotal: bytesTotal, AlbumId: album.Id));
        try
        {
            await _queue.WaitAsync(cts.Token);
            try
            {
                // Vorhandene Titel gleich als erledigt zählen, damit der Fortschritt zum Stand
                // auf der Albumseite passt (z. B. "10/11" statt "8/11", wenn Titel 9 fehlt).
                var missing = new List<SubsonicSong>();
                foreach (var song in songs)
                {
                    if (await IsDownloadedAsync(SubsonicClient.TrackId(song.Id)))
                    {
                        status = status with { Done = status.Done + 1, BytesDone = status.BytesDone + (song.Size ?? 0) };
                    }
                    else
                    {
                        missing.Add(song);
                    }
                }

                status = Report(status with { Phase = DownloadPhase.Running });
                var folder = $"{RootFolder}{SanitizeFileName(album.Artist ?? "Unbekannt")}/{SanitizeFileName(album.Name)}/";

                foreach (var song in missing)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    var trackId = SubsonicClient.TrackId(song.Id);

                    var songBytes = song.Size ?? 0;
                    // Kann inzwischen über einen Einzel-Download dazugekommen sein.
                    if (!await IsDownloadedAsync(trackId))
                    {
                        var bytesBefore = status.BytesDone;
                        var lastReport = DateTime.UtcNow;
                        await using var content = new ProgressStream(await client.DownloadAsync(song.Id, cts.Token), read =>
                        {
                            if (DateTime.UtcNow - lastReport >= ByteProgressInterval)
                            {
                                lastReport = DateTime.UtcNow;
                                status = Report(status with { BytesDone = bytesBefore + read });
                            }
                        });
                        var localUri = await writer.SaveAsync(content, folder, FileName(song), MimeType(song), cts.Token);
                        songBytes = song.Size ?? content.BytesRead;
                        await store.SaveAsync(new DownloadedTrack
                        {
                            TrackId = trackId,
                            LocalUri = localUri.ToString(),
                            Title = song.Title,
                            Artist = album.Artist ?? song.Artist,
                            AlbumId = album.Id,
                            AlbumName = album.Name,
                            TrackNumber = song.Track,
                            DiscNumber = song.DiscNumber,
                            DurationSeconds = song.Duration,
                            Genre = song.Genre,
                            Year = song.Year is > 0 ? song.Year : null,
                            SizeBytes = songBytes,
                            DownloadedAtUtc = DateTime.UtcNow,
                        });
                        status = status with { BytesDone = bytesBefore };
                    }

                    status = Report(status with { Done = status.Done + 1, BytesDone = status.BytesDone + songBytes });
                }
            }
            finally
            {
                _queue.Release();
            }

            status = status with { Phase = DownloadPhase.Completed };
        }
        // Beim Abbrechen wirft Android oft keine OperationCanceledException, sondern z. B. eine
        // IOException ("Socket closed"), weil die Verbindung gekappt wird. Das ist trotzdem ein Abbruch.
        catch (Exception ex) when (ex is OperationCanceledException || cts.IsCancellationRequested)
        {
            status = status with { Phase = DownloadPhase.Cancelled };
        }
        catch (Exception ex)
        {
            status = status with { Phase = DownloadPhase.Failed, Error = ex.Message };
        }
        finally
        {
            _cancellation.TryRemove(id, out _);
            _status.TryRemove(id, out _);
            _order.TryRemove(id, out _);
        }

        // Erst nach dem Aufräumen melden, damit HasActiveDownloads beim Empfänger schon stimmt.
        StatusChanged?.Invoke(this, status);
        return status.Phase;
    }

    public static string FileName(SubsonicSong song)
    {
        var number = song.Track is { } track ? $"{track:00} - " : "";
        if (song.DiscNumber is > 1 && song.Track is not null)
        {
            number = $"{song.DiscNumber}-{number}";
        }

        return SanitizeFileName($"{number}{song.Title}.{song.Suffix ?? "mp3"}");
    }

    public static string SanitizeFileName(string name)
    {
        var invalid = "\\/:*?\"<>|".ToCharArray();
        var cleaned = string.Concat(name.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c)).Trim().TrimEnd('.');
        return cleaned.Length == 0 ? "_" : cleaned;
    }

    private DownloadStatus Report(DownloadStatus status)
    {
        _status[status.Id] = status;
        StatusChanged?.Invoke(this, status);
        return status;
    }

    private static string MimeType(SubsonicSong song) =>
        song.ContentType ?? $"audio/{song.Suffix ?? "mpeg"}";

    private async Task<Uri?> GetLocalUriAsync(string trackId)
    {
        if (await store.GetAsync(trackId) is not { } downloaded)
        {
            return null;
        }

        var uri = new Uri(downloaded.LocalUri);
        if (writer.Exists(uri))
        {
            return uri;
        }

        // Datei wurde außerhalb der App gelöscht.
        await store.DeleteAsync(trackId);
        return null;
    }
}
