using System.Collections.Concurrent;
using Bard.Core.Lyrics;
using Bard.Core.Models;
using Bard.Core.Subsonic;

namespace Bard.Core.Downloads;

/// <summary>
/// Wartet darauf, dass ein anderer Download fertig wird (oder läuft schon unter derselben ID).
/// </summary>
public sealed record DownloadQueued;

public sealed record DownloadRunning;

public sealed record DownloadCompleted;

public sealed record DownloadCancelled;

/// <param name="Error">Fehlermeldung für die Anzeige.</param>
public sealed record DownloadFailed(string Error);

/// <summary>
/// Stand eines Downloads. Als Union statt Enum, damit es die Fehlermeldung nur im Fehlerfall gibt
/// und der Compiler bei <c>switch</c>-Ausdrücken prüft, dass jede Phase behandelt ist.
/// </summary>
public union DownloadPhase(DownloadQueued, DownloadRunning, DownloadCompleted, DownloadCancelled, DownloadFailed);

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
    long BytesDone = 0,
    long BytesTotal = 0,
    string? AlbumId = null)
{
    public bool IsSongJob => Id.StartsWith(SongJobPrefix, StringComparison.Ordinal);

    internal const string SongJobPrefix = "song:";

    public bool IsActive => Phase is DownloadQueued or DownloadRunning;

    /// <summary>
    /// 0 bis 1 für einen Fortschrittsbalken: nach Bytes, wenn der Server Größen liefert, sonst nach Titeln.
    /// </summary>
    public double Fraction => BytesTotal > 0
        ? Math.Clamp((double)BytesDone / BytesTotal, 0, 1)
        : Total > 0 ? (double)Done / Total : 0;
}

/// <param name="Embedded">Dateien, die ein Cover bekommen haben.</param>
/// <param name="Denied">Dateien ohne Cover, die die App nicht ändern durfte.</param>
public sealed record CoverRepairResult(int Embedded, int Denied);

/// <summary>
/// Ein Album in der Download-Übersicht (auch wenn nur einzelne Titel daraus heruntergeladen sind).
/// </summary>
public sealed record DownloadedAlbum(string AlbumId, string Name, string? Artist, IReadOnlyList<DownloadedTrack> Tracks)
{
    public long SizeBytes => Tracks.Sum(t => t.SizeBytes);
}

/// <summary>
/// Lädt Subsonic-Alben und -Titel nach Music/Narrimo/&lt;Interpret&gt;/&lt;Album&gt;/ und merkt sich, wo sie liegen,
/// damit sie danach offline abgespielt werden. Downloads laufen nacheinander und können abgebrochen werden.
/// Mit <paramref name="lyrics"/> wird der Songtext vom Server gleich mitgespeichert.
/// Fehlt in einer Datei das Cover, wird das vom Server eingebettet.
/// </summary>
/// <param name="images">Wandelt WebP-Cover in JPEG um; ohne werden solche Cover nicht eingebettet.</param>
public sealed class DownloadManager(IDownloadStore store, IMediaFileWriter writer, LyricsProvider? lyrics = null, IImageConverter? images = null)
{
    public const string RootFolder = "Music/Narrimo/";

    /// <summary>
    /// Download-Ordner aus der Zeit, als die App noch Bard hieß. Dateien darin zählen weiter als eigene Downloads,
    /// neue landen aber in <see cref="RootFolder"/>.
    /// </summary>
    public const string LegacyRootFolder = "Music/Bard/";

    /// <summary>
    /// Kantenlänge eingebetteter Cover in Pixeln: scharf genug für den Sperrbildschirm, ohne die Dateien aufzublähen.
    /// </summary>
    private const int CoverSize = 1000;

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

    /// <summary>
    /// Heruntergeladene Dateien sind dazugekommen oder gelöscht worden: Wer die lokale Bibliothek zeigt, muss neu laden.
    /// Kommt einmal je Download bzw. Löschvorgang, nicht je Datei.
    /// </summary>
    public event EventHandler? FilesChanged;

    public bool HasActiveDownloads => !_status.IsEmpty;

    /// <summary>
    /// Alle laufenden und wartenden Downloads, der laufende zuerst, danach in der Reihenfolge, in der sie drankommen.
    /// </summary>
    public IReadOnlyList<DownloadStatus> ActiveDownloads =>
        _status.Values
            .OrderBy(s => s.Phase is DownloadRunning ? 0 : 1)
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
        var all = await store.GetAllAsync();
        // Eine gefundene Datei, die inzwischen (z. B. durch einen gleichzeitig fertig gewordenen Download) einem Titel zugeordnet ist, nicht doppelt zeigen.
        var linked = all.Where(t => !t.TrackId.StartsWith(FoundFilePrefix, StringComparison.Ordinal)).Select(t => MediaId(t.LocalUri)).ToHashSet();
        var existing = new List<DownloadedTrack>();
        foreach (var track in all)
        {
            if (track.TrackId.StartsWith(FoundFilePrefix, StringComparison.Ordinal) && linked.Contains(MediaId(track.LocalUri)))
            {
                await store.DeleteAsync(track.TrackId);
            }
            else if (writer.Exists(new Uri(track.LocalUri)))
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
    /// Kennung für eine Datei aus Music/Bard/, die die App nicht selbst eingetragen hat, z. B. "file:Music/Bard/Spiritbox/Tsunami Sea/01 - Black Rainbow.mp3".
    /// </summary>
    public const string FoundFilePrefix = "file:";

    /// <summary>
    /// Album-Kennung für solche Dateien: der Ordner, in dem sie liegen.
    /// </summary>
    public const string FolderAlbumPrefix = "folder:";

    /// <summary>
    /// Nimmt Dateien aus Music/Bard/ in die Download-Übersicht auf, die die App nicht (mehr) kennt –
    /// z. B. nach einer Neuinstallation, bei der die Datenbank verloren ging, die Dateien aber blieben.
    /// Sie werden nach Ordner zu Alben gruppiert und später beim Öffnen bzw. Laden des Subsonic-Albums
    /// wieder dem richtigen Titel zugeordnet (<see cref="FillMissingMetadataAsync"/>).
    /// </summary>
    /// <param name="localTracks">Alle Titel der lokalen Bibliothek; nur die aus Music/Bard/ zählen.</param>
    public async Task AdoptLocalFilesAsync(IEnumerable<Track> localTracks)
    {
        var known = (await store.GetAllAsync()).Select(t => MediaId(t.LocalUri)).ToHashSet();
        foreach (var track in localTracks)
        {
            if (track.Folder is not { } folder || !IsBardDownloadFolder(folder) || !known.Add(MediaId(track.StreamUri.ToString())))
            {
                continue;
            }

            await store.SaveAsync(new DownloadedTrack
            {
                TrackId = FoundFileId(folder, FileNameOf(track)),
                LocalUri = track.StreamUri.ToString(),
                Title = track.Title,
                Artist = track.AlbumArtist ?? track.Artist,
                AlbumId = FolderAlbumPrefix + folder,
                AlbumName = track.Album ?? folder.TrimEnd('/').Split('/')[^1],
                TrackNumber = track.TrackNumber,
                DiscNumber = track.DiscNumber,
                DurationSeconds = track.Duration is { } duration ? (int)duration.TotalSeconds : null,
                Genre = track.Genre,
                Year = track.Year,
                SizeBytes = track.SizeBytes ?? 0,
                DownloadedAtUtc = DateTime.UtcNow,
            });
        }
    }

    /// <summary>
    /// Ergänzt Titel/Album bei Downloads aus älteren Versionen, die das noch nicht gespeichert haben, und ordnet
    /// gefundene Dateien (<see cref="AdoptLocalFilesAsync"/>) wieder ihrem Subsonic-Titel zu.
    /// </summary>
    public async Task FillMissingMetadataAsync(SubsonicAlbum album, IReadOnlyList<SubsonicSong> songs)
    {
        foreach (var song in songs)
        {
            await TryRelinkFoundFileAsync(album, song);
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
    /// Ordnet gefundene Dateien (<see cref="AdoptLocalFilesAsync"/>) ihren Subsonic-Titeln zu, ohne dass man jedes Album
    /// einzeln öffnen muss: Aus dem Ordner "Music/Bard/&lt;Interpret&gt;/&lt;Album&gt;/" wird das Album auf dem Server gesucht
    /// und dann wie in <see cref="FillMissingMetadataAsync"/> über den Dateinamen zugeordnet.
    /// Gibt die Zahl der neu zugeordneten Titel zurück. Netzwerkfehler gehen an den Aufrufer.
    /// </summary>
    public async Task<int> RelinkFoundFilesAsync(SubsonicClient client, CancellationToken cancellationToken = default)
    {
        var folders = (await store.GetAllAsync())
            .Where(t => t.TrackId.StartsWith(FoundFilePrefix, StringComparison.Ordinal) && t.AlbumId?.StartsWith(FolderAlbumPrefix, StringComparison.Ordinal) == true)
            .Select(t => t.AlbumId![FolderAlbumPrefix.Length..])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (folders.Count == 0)
        {
            return 0;
        }

        var artists = (await client.GetArtistIndexAsync(cancellationToken)).SelectMany(i => i.Artists).ToList();
        var albumsByArtist = new Dictionary<string, IReadOnlyList<SubsonicAlbum>>();
        var relinked = 0;

        foreach (var folder in folders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // "Music/Narrimo/Spiritbox/Tsunami Sea/" → "Spiritbox"
            if (OwnRootOf(folder) is not { } root)
            {
                continue;
            }

            var parts = folder[root.Length..].TrimEnd('/').Split('/');
            if (parts.Length != 2)
            {
                continue;
            }

            foreach (var artist in artists.Where(a => string.Equals(SanitizeFileName(a.Name), parts[0], StringComparison.OrdinalIgnoreCase)))
            {
                if (!albumsByArtist.TryGetValue(artist.Id, out var albums))
                {
                    albums = albumsByArtist[artist.Id] = await client.GetArtistAlbumsAsync(artist.Id, cancellationToken);
                }

                if (albums.FirstOrDefault(a => string.Equals(AlbumFolder(a, root), folder, StringComparison.OrdinalIgnoreCase)) is not { } album)
                {
                    continue;
                }

                var before = await CountFoundFilesAsync(folder);
                await FillMissingMetadataAsync(album, await client.GetAlbumSongsAsync(album.Id, cancellationToken));
                relinked += before - await CountFoundFilesAsync(folder);
                break;
            }
        }

        return relinked;
    }

    private async Task<int> CountFoundFilesAsync(string folder) =>
        (await store.GetAllAsync()).Count(t => t.TrackId.StartsWith(FoundFilePrefix, StringComparison.Ordinal)
            && string.Equals(t.AlbumId, FolderAlbumPrefix + folder, StringComparison.OrdinalIgnoreCase));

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
        var mediaId = MediaId(localUri.ToString());
        var entry = (await store.GetAllAsync()).FirstOrDefault(t => MediaId(t.LocalUri) == mediaId);

        await writer.DeleteAsync(localUri);
        if (entry is not null)
        {
            await store.DeleteAsync(entry.TrackId);
        }

        FilesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// True für Dateien, die die App selbst heruntergeladen hat (Ordner Music/Narrimo/ oder früher Music/Bard/).
    /// </summary>
    public static bool IsBardDownloadFolder(string relativeFolder) => OwnRootOf(relativeFolder) is not null;

    private static string? OwnRootOf(string relativeFolder) =>
        relativeFolder.StartsWith(RootFolder, StringComparison.OrdinalIgnoreCase) ? RootFolder
        : relativeFolder.StartsWith(LegacyRootFolder, StringComparison.OrdinalIgnoreCase) ? LegacyRootFolder
        : null;

    public async Task DeleteTrackAsync(string trackId)
    {
        if (await store.GetAsync(trackId) is { } track)
        {
            await writer.DeleteAsync(new Uri(track.LocalUri));
            await store.DeleteAsync(trackId);
            FilesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Wie viele Titel des Albums heruntergeladen sind – auch gefundene Dateien im Albumordner, die noch keinem Titel zugeordnet sind.
    /// </summary>
    public static int DownloadedCount(IEnumerable<DownloadedAlbum> downloaded, SubsonicAlbum album)
    {
        var folderIds = FolderAlbumIds(album).ToList();
        return downloaded.Where(a => a.AlbumId == album.Id || folderIds.Contains(a.AlbumId)).Sum(a => a.Tracks.Count);
    }

    /// <summary>
    /// Album-Kennungen, unter denen gefundene Dateien aus dem Ordner dieses Albums stehen: im aktuellen und im alten Download-Ordner.
    /// </summary>
    private static IEnumerable<string> FolderAlbumIds(SubsonicAlbum album) =>
        AlbumFolders(album).Select(folder => FolderAlbumPrefix + folder);

    /// <summary>
    /// Löscht alle heruntergeladenen Titel des Albums, auch gefundene Dateien aus seinem Ordner.
    /// </summary>
    public async Task DeleteAlbumAsync(SubsonicAlbum album)
    {
        var deleted = await DeleteAlbumFilesAsync(album.Id);
        foreach (var folderId in FolderAlbumIds(album))
        {
            deleted |= await DeleteAlbumFilesAsync(folderId);
        }

        if (deleted)
        {
            FilesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Löscht alle heruntergeladenen Titel des Albums.
    /// </summary>
    public async Task DeleteAlbumAsync(string albumId)
    {
        if (await DeleteAlbumFilesAsync(albumId))
        {
            FilesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task<bool> DeleteAlbumFilesAsync(string albumId)
    {
        var deleted = false;
        foreach (var track in (await store.GetAllAsync()).Where(t => t.AlbumId == albumId))
        {
            await writer.DeleteAsync(new Uri(track.LocalUri));
            await store.DeleteAsync(track.TrackId);
            deleted = true;
        }

        return deleted;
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
            return new DownloadQueued(); // läuft schon
        }

        _order[id] = Interlocked.Increment(ref _nextOrder);
        var bytesTotal = songs.Sum(s => s.Size ?? 0);
        var status = Report(new DownloadStatus(id, name, 0, songs.Count, new DownloadQueued(), BytesTotal: bytesTotal, AlbumId: album.Id));
        var wroteFiles = false;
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
                    // Liegt die Datei schon im Ordner (z. B. aus einer früheren Installation), nicht doppelt laden.
                    await TryRelinkFoundFileAsync(album, song);
                    if (await IsDownloadedAsync(SubsonicClient.TrackId(song.Id)))
                    {
                        status = status with { Done = status.Done + 1, BytesDone = status.BytesDone + (song.Size ?? 0) };
                    }
                    else
                    {
                        missing.Add(song);
                    }
                }

                status = Report(status with { Phase = new DownloadRunning() });
                var folder = AlbumFolder(album);
                var covers = new Dictionary<string, CoverImage?>();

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
                        var fileName = FileName(song);

                        // Erst in eine temporäre Datei, weil das Cover nur in eine suchbare Datei eingebettet werden kann.
                        await using var file = new FileStream(
                            Path.Combine(Path.GetTempPath(), $"bard-{Guid.NewGuid():N}{Path.GetExtension(fileName)}"),
                            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
                        await using (var content = new ProgressStream(await client.DownloadAsync(song.Id, cts.Token), read =>
                        {
                            if (DateTime.UtcNow - lastReport >= ByteProgressInterval)
                            {
                                lastReport = DateTime.UtcNow;
                                status = Report(status with { BytesDone = bytesBefore + read });
                            }
                        }))
                        {
                            await content.CopyToAsync(file, cts.Token);
                            songBytes = song.Size ?? content.BytesRead;
                        }

                        await TryEmbedCoverAsync(client, song.CoverArt ?? album.CoverArt, file, covers, cts.Token);
                        file.Position = 0;
                        var localUri = await writer.SaveAsync(file, folder, fileName, MimeType(song), cts.Token);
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
                        wroteFiles = true;
                        if (lyrics is not null)
                        {
                            await lyrics.CacheFromServerAsync(client, song, cts.Token);
                        }

                        status = status with { BytesDone = bytesBefore };
                    }

                    status = Report(status with { Done = status.Done + 1, BytesDone = status.BytesDone + songBytes });
                }
            }
            finally
            {
                _queue.Release();
            }

            status = status with { Phase = new DownloadCompleted() };
        }
        // Beim Abbrechen wirft Android oft keine OperationCanceledException, sondern z. B. eine
        // IOException ("Socket closed"), weil die Verbindung gekappt wird. Das ist trotzdem ein Abbruch.
        catch (Exception ex) when (ex is OperationCanceledException || cts.IsCancellationRequested)
        {
            status = status with { Phase = new DownloadCancelled() };
        }
        catch (Exception ex)
        {
            status = status with { Phase = new DownloadFailed(ex.Message) };
        }
        finally
        {
            _cancellation.TryRemove(id, out _);
            _status.TryRemove(id, out _);
            _order.TryRemove(id, out _);
        }

        // Erst nach dem Aufräumen melden, damit HasActiveDownloads beim Empfänger schon stimmt.
        StatusChanged?.Invoke(this, status);
        // Auch nach Abbruch oder Fehler: Bis dahin fertige Titel liegen schon im Speicher.
        if (wroteFiles)
        {
            FilesChanged?.Invoke(this, EventArgs.Empty);
        }

        return status.Phase;
    }

    /// <summary>
    /// Ordner, in dem die Titel des Albums landen, z. B. "Music/Narrimo/Spiritbox/Tsunami Sea/".
    /// </summary>
    public static string AlbumFolder(SubsonicAlbum album) => AlbumFolder(album, RootFolder);

    /// <summary>
    /// Wo gefundene Dateien des Albums liegen können: im aktuellen und im alten Download-Ordner.
    /// </summary>
    private static IEnumerable<string> AlbumFolders(SubsonicAlbum album) =>
        [AlbumFolder(album, RootFolder), AlbumFolder(album, LegacyRootFolder)];

    private static string AlbumFolder(SubsonicAlbum album, string root) =>
        $"{root}{SanitizeFileName(album.Artist ?? "Unbekannt")}/{SanitizeFileName(album.Name)}/";

    private static string FoundFileId(string folder, string fileName) => $"{FoundFilePrefix}{folder}{fileName}";

    // Die lokale Bibliothek baut die ID als "local:<Ordner><Datei>".
    private static string FileNameOf(Track track) =>
        track.Folder is { } folder && track.Id.StartsWith($"local:{folder}", StringComparison.Ordinal)
            ? track.Id[$"local:{folder}".Length..]
            : track.Id;

    /// <summary>
    /// Die Adressen können sich im Speicher-Namen unterscheiden ("external" vs. "external_primary"),
    /// deshalb wird über die Datei-ID am Ende verglichen.
    /// </summary>
    internal static string? MediaId(string uri) => new Uri(uri).Segments.LastOrDefault();

    /// <summary>
    /// Macht aus einer gefundenen Datei, die genau so heißt, wie der Download des Titels heißen würde, wieder einen Download dieses Titels.
    /// </summary>
    private async Task TryRelinkFoundFileAsync(SubsonicAlbum album, SubsonicSong song)
    {
        DownloadedTrack? found = null;
        foreach (var folder in AlbumFolders(album))
        {
            found ??= await store.GetAsync(FoundFileId(folder, FileName(song)));
        }

        if (found is null)
        {
            return;
        }

        await store.DeleteAsync(found.TrackId);
        var trackId = SubsonicClient.TrackId(song.Id);
        if (!writer.Exists(new Uri(found.LocalUri)) || await IsDownloadedAsync(trackId))
        {
            return;
        }

        await store.SaveAsync(new DownloadedTrack
        {
            TrackId = trackId,
            LocalUri = found.LocalUri,
            Title = song.Title,
            Artist = album.Artist ?? song.Artist,
            AlbumId = album.Id,
            AlbumName = album.Name,
            TrackNumber = song.Track,
            DiscNumber = song.DiscNumber,
            DurationSeconds = song.Duration,
            Genre = song.Genre,
            Year = song.Year is > 0 ? song.Year : null,
            SizeBytes = song.Size ?? found.SizeBytes,
            DownloadedAtUtc = found.DownloadedAtUtc,
        });
    }

    /// <summary>
    /// Trägt bei schon heruntergeladenen Titeln das Cover vom Server nach, wo es in der Datei fehlt
    /// (Downloads aus älteren Versionen). Darf die App einige davon nicht ändern (Dateien aus einer früheren
    /// Installation), wird einmal für alle zusammen um Erlaubnis gefragt.
    /// </summary>
    public async Task<CoverRepairResult> EmbedMissingCoversAsync(SubsonicClient client, CancellationToken cancellationToken = default)
    {
        var missing = await FindTracksWithoutCoverAsync(client, cancellationToken);
        var covers = new Dictionary<string, CoverImage?>();
        var embedded = 0;
        var denied = new List<(Uri Uri, string CoverArtId)>();
        foreach (var (uri, coverArtId) in missing)
        {
            switch (await TryEmbedCoverIntoFileAsync(client, uri, coverArtId, covers, cancellationToken))
            {
                case true:
                    embedded++;
                    break;
                case null:
                    denied.Add((uri, coverArtId));
                    break;
            }
        }

        if (denied.Count > 0 && await writer.RequestWriteAccessAsync([.. denied.Select(d => d.Uri)]))
        {
            foreach (var (uri, coverArtId) in denied.ToList())
            {
                if (await TryEmbedCoverIntoFileAsync(client, uri, coverArtId, covers, cancellationToken) is not null)
                {
                    denied.Remove((uri, coverArtId));
                    embedded++;
                }
            }
        }

        return new CoverRepairResult(embedded, denied.Count);
    }

    /// <returns>True, wenn ein Cover eingebettet wurde; null, wenn die App die Datei nicht ändern darf.</returns>
    private async Task<bool?> TryEmbedCoverIntoFileAsync(
        SubsonicClient client,
        Uri uri,
        string coverArtId,
        Dictionary<string, CoverImage?> covers,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var audio = writer.OpenReadWrite(uri);
            return await TryEmbedCoverAsync(client, coverArtId, audio, covers, cancellationToken);
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// Heruntergeladene Titel ohne (anzeigbares) Cover, für die der Server eins hat. Prüft nur lesend,
    /// damit später nur für diese Dateien um Schreib-Erlaubnis gefragt wird.
    /// </summary>
    private async Task<List<(Uri Uri, string CoverArtId)>> FindTracksWithoutCoverAsync(SubsonicClient client, CancellationToken cancellationToken)
    {
        var missing = new List<(Uri Uri, string CoverArtId)>();
        foreach (var album in await GetDownloadedAlbumsAsync())
        {
            IReadOnlyList<SubsonicSong> songs;
            try
            {
                songs = album.AlbumId.Length == 0 ? [] : await client.GetAlbumSongsAsync(album.AlbumId, cancellationToken);
            }
            catch (SubsonicException)
            {
                // Album gibt es auf dem Server nicht mehr.
                continue;
            }

            // Findet sich der Titel nicht mehr (der Server hat ihm z. B. nach einem Neu-Einlesen eine andere ID gegeben),
            // passt das Cover eines anderen Titels aus dem Album genauso.
            var albumCoverArt = songs.Select(s => s.CoverArt).FirstOrDefault(c => c is not null);
            foreach (var track in album.Tracks)
            {
                var coverArtId = songs.FirstOrDefault(s => SubsonicClient.TrackId(s.Id) == track.TrackId)?.CoverArt ?? albumCoverArt;
                if (coverArtId is null)
                {
                    continue;
                }

                var uri = new Uri(track.LocalUri);
                try
                {
                    await using var audio = writer.OpenRead(uri);
                    if (!CoverEmbedder.HasCover(audio))
                    {
                        missing.Add((uri, coverArtId));
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Nicht lesbar oder Format unbekannt: dann auch nicht ändern.
                }
            }
        }

        return missing;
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

    /// <summary>
    /// Bettet das Cover ein, falls die Datei noch keins hat. Jedes Cover wird nur einmal vom Server geholt.
    /// Klappt das nicht (kein Cover, Format unbekannt), bleibt die Datei, wie sie ist.
    /// </summary>
    /// <returns>True, wenn ein Cover eingebettet wurde.</returns>
    private async Task<bool> TryEmbedCoverAsync(
        SubsonicClient client,
        string? coverArtId,
        Stream audio,
        Dictionary<string, CoverImage?> covers,
        CancellationToken cancellationToken)
    {
        if (coverArtId is null)
        {
            return false;
        }

        try
        {
            if (CoverEmbedder.HasCover(audio))
            {
                return false;
            }

            if (!covers.TryGetValue(coverArtId, out var cover))
            {
                covers[coverArtId] = cover = ToEmbeddable(await client.GetCoverArtAsync(coverArtId, CoverSize, cancellationToken));
            }

            return cover is not null && CoverEmbedder.Embed(audio, cover);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// JPEG und PNG bleiben, wie sie sind; alles andere wird in JPEG umgewandelt.
    /// </summary>
    private CoverImage? ToEmbeddable(CoverImage? cover)
    {
        if (cover is null)
        {
            return null;
        }

        if (CoverImage.EmbeddableMimeType(cover.Data) is { } mimeType)
        {
            return cover with { MimeType = mimeType };
        }

        return images?.ToJpeg(cover.Data) is { } jpeg ? new CoverImage(jpeg, "image/jpeg") : null;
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
