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

/// <param name="BytesTotal">Größe des ganzen Albums laut Server; 0, wenn der Server keine Größen liefert.</param>
public sealed record DownloadStatus(
    string AlbumId,
    string AlbumName,
    int Done,
    int Total,
    DownloadPhase Phase,
    string? Error = null,
    long BytesDone = 0,
    long BytesTotal = 0)
{
    public bool IsActive => Phase is DownloadPhase.Queued or DownloadPhase.Running;

    /// <summary>
    /// Z. B. "3/12 Titel · 45,3 / 120,8 MB" (ohne MB, wenn der Server keine Größen liefert).
    /// </summary>
    public string ProgressText => BytesTotal > 0
        ? $"{Done}/{Total} Titel · {ToMegabytes(Math.Min(BytesDone, BytesTotal)):0.0} / {ToMegabytes(BytesTotal):0.0} MB"
        : $"{Done}/{Total} Titel";

    private static double ToMegabytes(long bytes) => bytes / 1024d / 1024d;
}

/// <summary>
/// Lädt Subsonic-Alben nach Music/Bard/&lt;Interpret&gt;/&lt;Album&gt;/ und merkt sich, wo die Titel liegen,
/// damit sie danach offline abgespielt werden. Alben werden nacheinander geladen und können abgebrochen werden.
/// </summary>
public sealed class DownloadManager(IDownloadStore store, IMediaFileWriter writer)
{
    public const string RootFolder = "Music/Bard/";

    // Byte-Fortschritt höchstens alle 250 ms melden, sonst kommen pro Sekunde hunderte Ereignisse.
    private static readonly TimeSpan ByteProgressInterval = TimeSpan.FromMilliseconds(250);

    private readonly SemaphoreSlim _queue = new(1, 1);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _cancellation = new();
    private readonly ConcurrentDictionary<string, DownloadStatus> _status = new();

    /// <summary>
    /// Jede Änderung an einem Download (Warteschlange, Fortschritt, Ende).
    /// </summary>
    public event EventHandler<DownloadStatus>? StatusChanged;

    public bool HasActiveDownloads => !_status.IsEmpty;

    /// <summary>
    /// Status eines laufenden oder wartenden Downloads, sonst null.
    /// </summary>
    public DownloadStatus? GetStatus(string albumId) => _status.GetValueOrDefault(albumId);

    public void Cancel(string albumId)
    {
        if (_cancellation.TryGetValue(albumId, out var cts))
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
    /// Lädt alle noch fehlenden Titel des Albums. Wirft nicht, sondern meldet das Ergebnis über
    /// <see cref="StatusChanged"/> und den Rückgabewert.
    /// </summary>
    public async Task<DownloadPhase> DownloadAlbumAsync(SubsonicClient client, SubsonicAlbum album, IReadOnlyList<SubsonicSong> songs)
    {
        using var cts = new CancellationTokenSource();
        if (!_cancellation.TryAdd(album.Id, cts))
        {
            return DownloadPhase.Queued; // läuft schon
        }

        var bytesTotal = songs.Sum(s => s.Size ?? 0);
        var status = Report(new DownloadStatus(album.Id, album.Name, 0, songs.Count, DownloadPhase.Queued, BytesTotal: bytesTotal));
        try
        {
            await _queue.WaitAsync(cts.Token);
            try
            {
                status = Report(status with { Phase = DownloadPhase.Running });
                var folder = $"{RootFolder}{SanitizeFileName(album.Artist ?? "Unbekannt")}/{SanitizeFileName(album.Name)}/";

                foreach (var song in songs)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    var trackId = SubsonicClient.TrackId(song.Id);

                    var songBytes = song.Size ?? 0;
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
                        await store.SaveAsync(trackId, localUri);
                        songBytes = song.Size ?? content.BytesRead;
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
            _cancellation.TryRemove(album.Id, out _);
            _status.TryRemove(album.Id, out _);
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
        _status[status.AlbumId] = status;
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
