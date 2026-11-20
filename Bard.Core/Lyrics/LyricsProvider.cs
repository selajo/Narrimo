using System.Collections.Concurrent;
using Bard.Core.Downloads;
using Bard.Core.Models;
using Bard.Core.Subsonic;

namespace Bard.Core.Lyrics;

/// <summary>
/// Öffnet eine Datei auf dem Gerät zum Lesen (Android: content://-Adresse aus dem MediaStore).
/// Null, wenn sie nicht (mehr) da ist.
/// </summary>
public interface IAudioFileOpener
{
    Stream? Open(Uri uri);
}

/// <summary>
/// Stand beim Nachtragen: <see cref="Done"/> von <see cref="Total"/> Titeln geprüft, davon <see cref="Found"/> mit Text.
/// Ist am Ende <see cref="Done"/> kleiner als <see cref="Total"/>, wurde wegen eines Verbindungsfehlers abgebrochen.
/// </summary>
public sealed record LyricsCacheResult(int Done, int Found, int Total)
{
    public bool IsComplete => Done == Total;
}

/// <summary>
/// Sucht den Songtext zu einem Titel:
/// 1. in der Datei selbst (lokale Titel und Downloads – geht offline),
/// 2. im Zwischenspeicher (früher vom Server geholt, z. B. beim Download),
/// 3. beim Subsonic-Server, und speichert ihn dann zwischen.
/// Ein synchronisierter Text gewinnt gegen reinen Text. Ein heruntergeladener Titel, der aus der lokalen
/// Bibliothek gestartet wurde, wird über <paramref name="downloads"/> seinem Subsonic-Titel zugeordnet.
/// </summary>
public sealed class LyricsProvider(ILyricsStore store, IDownloadStore downloads, IAudioFileOpener files, Func<Task<SubsonicClient?>> getClient)
{
    /// <summary>
    /// So lange gilt "Server hat keinen Text" beim Nachtragen (<see cref="CacheDownloadsAsync"/>) als geprüft.
    /// </summary>
    public static readonly TimeSpan RecheckMissingAfter = TimeSpan.FromDays(30);

    // Titel ohne Text auf dem Server: in dieser Sitzung nicht noch einmal fragen.
    // Bewusst nur im Speicher, damit später auf dem Server ergänzte Texte beim Abspielen auftauchen.
    private readonly ConcurrentDictionary<string, bool> _missingOnServer = new();

    public async Task<SongLyrics?> GetAsync(Track track, CancellationToken cancellationToken = default)
    {
        SongLyrics? embedded = null;
        if (track.Source is TrackSource.Local or TrackSource.Downloaded)
        {
            embedded = await Task.Run(() => ReadEmbedded(track.StreamUri), cancellationToken);
            if (embedded?.IsSynced == true)
            {
                return embedded;
            }
        }

        var trackId = await SubsonicTrackIdAsync(track);
        if (trackId is null || SubsonicClient.SongIdFrom(trackId) is not { } songId)
        {
            return embedded;
        }

        // Ein leerer Eintrag heißt nur "beim Nachtragen nichts gefunden" – beim Abspielen trotzdem fragen.
        if (await store.GetAsync(trackId) is { } cached && SongLyrics.Parse(cached.Text) is { } fromCache)
        {
            return fromCache.IsSynced ? fromCache : embedded ?? fromCache;
        }

        // Auch bei reinem Text in der Datei nachfragen: Der Server hat ihn vielleicht synchronisiert (z. B. aus einer .lrc-Datei).
        if (_missingOnServer.ContainsKey(trackId) || await getClient() is not { } client)
        {
            return embedded;
        }

        try
        {
            var fromServer = await client.GetLyricsAsync(songId, track.Artist, track.Title, cancellationToken);
            await SaveAsync(trackId, fromServer);
            if (fromServer is null)
            {
                _missingOnServer[trackId] = true;
                return embedded;
            }

            return fromServer.IsSynced ? fromServer : embedded ?? fromServer;
        }
        catch (Exception ex) when (IsServerFailure(ex) || ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return embedded; // offline oder Server-Fehler
        }
    }

    /// <summary>
    /// Holt den Text beim Herunterladen gleich mit, damit er offline da ist. Fehler werden ignoriert.
    /// </summary>
    public async Task CacheFromServerAsync(SubsonicClient client, SubsonicSong song, CancellationToken cancellationToken = default)
    {
        try
        {
            await SaveAsync(SubsonicClient.TrackId(song.Id), await client.GetLyricsAsync(song.Id, song.Artist, song.Title, cancellationToken));
        }
        catch (Exception ex) when (IsServerFailure(ex) || ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// Trägt die Songtexte für Downloads nach, die noch keinen gespeicherten haben (z. B. aus der Zeit vor dieser Funktion).
    /// Titel, für die der Server keinen Text hat, werden erst nach <see cref="RecheckMissingAfter"/> wieder gefragt.
    /// Bricht beim ersten Verbindungsfehler ab (offline). <paramref name="progress"/> erfährt vorab, wie viele Titel
    /// zu prüfen sind (Done = 0), und danach jeden geprüften – aber nur, wenn es überhaupt etwas zu tun gibt.
    /// </summary>
    public async Task<LyricsCacheResult> CacheDownloadsAsync(
        SubsonicClient client, IProgress<LyricsCacheResult>? progress = null, CancellationToken cancellationToken = default)
    {
        var pending = new List<(DownloadedTrack Download, string SongId)>();
        foreach (var download in await downloads.GetAllAsync())
        {
            if (SubsonicClient.SongIdFrom(download.TrackId) is { } songId
                && (await store.GetAsync(download.TrackId) is not { } cached
                    || cached.Text.Length == 0 && DateTime.UtcNow - cached.FetchedAtUtc >= RecheckMissingAfter))
            {
                pending.Add((download, songId));
            }
        }

        var result = new LyricsCacheResult(0, 0, pending.Count);
        if (pending.Count == 0)
        {
            return result;
        }

        progress?.Report(result);
        foreach (var (download, songId) in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SongLyrics? lyrics;
            try
            {
                lyrics = await client.GetLyricsAsync(songId, download.Artist, download.Title ?? "", cancellationToken);
            }
            catch (Exception ex) when (IsServerFailure(ex) || ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                break;
            }

            await SaveAsync(download.TrackId, lyrics);
            result = result with { Done = result.Done + 1, Found = result.Found + (lyrics is null ? 0 : 1) };
            progress?.Report(result);
        }

        return result;
    }

    private static bool IsServerFailure(Exception ex) =>
        ex is HttpRequestException or SubsonicException or System.Text.Json.JsonException;

    /// <summary>
    /// Die Subsonic-ID des Titels – bei einem Download aus der lokalen Bibliothek ("local:…") über die gemeinsame Datei.
    /// </summary>
    private async Task<string?> SubsonicTrackIdAsync(Track track)
    {
        if (SubsonicClient.SongIdFrom(track.Id) is not null)
        {
            return track.Id;
        }

        if (track.Source != TrackSource.Local || track.Folder is not { } folder || !DownloadManager.IsBardDownloadFolder(folder))
        {
            return null;
        }

        var mediaId = DownloadManager.MediaId(track.StreamUri.ToString());
        return (await downloads.GetAllAsync())
            .FirstOrDefault(d => SubsonicClient.SongIdFrom(d.TrackId) is not null && DownloadManager.MediaId(d.LocalUri) == mediaId)
            ?.TrackId;
    }

    /// <summary>
    /// Speichert den Text; ohne Text einen leeren Eintrag als "geprüft, nichts da".
    /// </summary>
    private Task SaveAsync(string trackId, SongLyrics? lyrics) =>
        store.SaveAsync(new CachedLyrics { TrackId = trackId, Text = lyrics?.ToText() ?? "", FetchedAtUtc = DateTime.UtcNow });

    private SongLyrics? ReadEmbedded(Uri uri)
    {
        try
        {
            using var stream = files.Open(uri);
            return stream is null ? null : EmbeddedLyricsReader.Read(stream);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
