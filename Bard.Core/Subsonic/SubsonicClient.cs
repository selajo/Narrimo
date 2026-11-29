using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bard.Core.Downloads;
using Bard.Core.Lyrics;
using Bard.Core.Models;

namespace Bard.Core.Subsonic;

/// <summary>
/// Minimaler Client für die Subsonic-REST-API (kompatibel mit Navidrome, Airsonic, Gonic …).
/// Authentifizierung per Token: t = md5(passwort + salt), s = salt.
/// </summary>
public sealed class SubsonicClient
{
    public const string ApiVersion = "1.16.1";
    public const string ClientName = "narrimo";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly SubsonicCredentials _credentials;
    private readonly string _salt;
    private readonly string _token;

    /// <param name="saltFactory">Nur für Tests. Das Salt wird einmal pro Client erzeugt, damit
    /// Cover-URLs gleich bleiben und der Bild-Cache greift.</param>
    public SubsonicClient(HttpClient http, SubsonicCredentials credentials, Func<string>? saltFactory = null)
    {
        _http = http;
        _credentials = credentials;
        _salt = saltFactory?.Invoke() ?? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        _token = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(credentials.Password + _salt)));
    }

    public async Task PingAsync(CancellationToken cancellationToken = default)
    {
        using var _ = await GetAsync("ping", cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Alle Künstler, nach Anfangsbuchstaben gruppiert und alphabetisch (so wie der Server sie in seinem Index sortiert).
    /// </summary>
    public async Task<IReadOnlyList<SubsonicArtistIndex>> GetArtistIndexAsync(CancellationToken cancellationToken = default)
    {
        var response = await GetAsync<ArtistsResponse>("getArtists", "artists", cancellationToken: cancellationToken);
        return response?.Index?
            .Where(i => i.Artist is { Count: > 0 })
            .Select(i => new SubsonicArtistIndex(i.Name ?? "#", i.Artist!))
            .ToList() ?? [];
    }

    public async Task<IReadOnlyList<SubsonicAlbum>> GetArtistAlbumsAsync(string artistId, CancellationToken cancellationToken = default)
    {
        var response = await GetAsync<ArtistResponse>("getArtist", "artist", [new("id", artistId)], cancellationToken);
        return response?.Album ?? [];
    }

    public async Task<IReadOnlyList<SubsonicSong>> GetAlbumSongsAsync(string albumId, CancellationToken cancellationToken = default)
    {
        var response = await GetAsync<AlbumResponse>("getAlbum", "album", [new("id", albumId)], cancellationToken);
        return response?.Song ?? [];
    }

    public static string TrackId(string songId) => $"subsonic:{songId}";

    /// <summary>
    /// Gegenstück zu <see cref="TrackId"/>; null bei Titeln, die nicht vom Server kommen.
    /// </summary>
    public static string? SongIdFrom(string trackId) =>
        trackId.StartsWith("subsonic:", StringComparison.Ordinal) ? trackId["subsonic:".Length..] : null;

    /// <summary>
    /// Songtext vom Server; null, wenn er keinen hat. Synchronisierte Texte gibt es nur bei Servern mit der
    /// OpenSubsonic-Erweiterung "songLyrics" (z. B. Navidrome); sonst fragt das klassische getLyrics nach Künstler und Titel.
    /// </summary>
    public async Task<SongLyrics?> GetLyricsAsync(string songId, string? artist, string title, CancellationToken cancellationToken = default)
    {
        if (await SupportsSongLyricsAsync(cancellationToken))
        {
            var list = await GetAsync<LyricsListResponse>("getLyricsBySongId", "lyricsList", [new("id", songId)], cancellationToken);
            var variants = list?.StructuredLyrics ?? [];
            // Synchronisiert vor reinem Text; bei mehreren Sprachen die erste.
            if (variants.OrderByDescending(v => v.Synced).Select(ToLyrics).FirstOrDefault(l => l is not null) is { } lyrics)
            {
                return lyrics;
            }
        }

        if (string.IsNullOrWhiteSpace(artist))
        {
            return null;
        }

        var response = await GetAsync<LyricsResponse>("getLyrics", "lyrics", [new("artist", artist), new("title", title)], cancellationToken);
        return SongLyrics.Parse(response?.Value);
    }

    private static SongLyrics? ToLyrics(StructuredLyrics variant)
    {
        var lines = variant.Line ?? [];
        if (lines.Count == 0 || lines.All(l => string.IsNullOrWhiteSpace(l.Value)))
        {
            return null;
        }

        // Positiver Offset heißt: Text kommt früher (wie im LRC-Format).
        var offset = variant.Offset ?? 0;
        return variant.Synced && lines.All(l => l.Start is not null)
            ? new SongLyrics(lines
                .Select(l => new LyricsLine(TimeSpan.FromMilliseconds(Math.Max(0, l.Start!.Value - offset)), l.Value?.Trim() ?? ""))
                .OrderBy(l => l.Start)
                .ToList())
            : new SongLyrics(lines.Select(l => new LyricsLine(null, l.Value?.TrimEnd() ?? "")).ToList());
    }

    private Task<bool>? _supportsSongLyrics;

    /// <summary>
    /// Fragt einmal je Client, ob der Server getLyricsBySongId kennt. Klassische Subsonic-Server kennen
    /// schon getOpenSubsonicExtensions nicht und melden einen Fehler – dann eben nicht.
    /// </summary>
    private Task<bool> SupportsSongLyricsAsync(CancellationToken cancellationToken)
    {
        var task = _supportsSongLyrics ??= Check();
        // Ein Netzwerkfehler soll nicht für immer "nein" heißen.
        if (task.IsFaulted || task.IsCanceled)
        {
            _supportsSongLyrics = null;
        }

        return task;

        async Task<bool> Check()
        {
            try
            {
                var extensions = await GetAsync<List<OpenSubsonicExtension>>("getOpenSubsonicExtensions", "openSubsonicExtensions", cancellationToken: cancellationToken);
                return extensions?.Any(e => e.Name == "songLyrics") == true;
            }
            catch (SubsonicException)
            {
                return false;
            }
            catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.NotFound)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Öffnet die Originaldatei zum Herunterladen.
    /// </summary>
    public async Task<Stream> DownloadAsync(string songId, CancellationToken cancellationToken = default)
    {
        var response = await _http.GetAsync(GetDownloadUri(songId), HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        // Fehler meldet Subsonic als JSON mit Status 200 statt als Datei.
        if (response.Content.Headers.ContentType?.MediaType is "application/json" or "text/xml")
        {
            using (response)
            {
                using var _ = await ParseResponseAsync(response, cancellationToken);
                throw new SubsonicException(0, "Server hat statt der Datei eine Antwort geschickt.");
            }
        }

        return await response.Content.ReadAsStreamAsync(cancellationToken);
    }

    /// <summary>
    /// Lädt ein Cover-Bild; null, wenn der Server statt eines Bildes einen Fehler schickt.
    /// </summary>
    public async Task<CoverImage?> GetCoverArtAsync(string coverArtId, int? size = null, CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(GetCoverArtUri(coverArtId, size), cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentType?.MediaType is not { } mediaType || !mediaType.StartsWith("image/", StringComparison.Ordinal))
        {
            return null;
        }

        return new CoverImage(await response.Content.ReadAsByteArrayAsync(cancellationToken), mediaType);
    }

    public Track ToTrack(SubsonicSong song) => new(
        Id: TrackId(song.Id),
        Title: song.Title,
        Artist: song.Artist,
        Album: song.Album,
        Duration: song.Duration is { } seconds ? TimeSpan.FromSeconds(seconds) : null,
        StreamUri: GetStreamUri(song.Id),
        Source: TrackSource.Subsonic,
        CoverUri: song.CoverArt is { } coverArt ? GetCoverArtUri(coverArt, 512) : null,
        Genre: song.Genre,
        Year: song.Year is > 0 ? song.Year : null);

    /// <summary>
    /// Liest die Cover-ID aus einer Adresse von <see cref="GetCoverArtUri"/> – ohne die Zugangsdaten,
    /// die ebenfalls darin stecken. So lässt sich die ID speichern und später eine frische Adresse bauen.
    /// </summary>
    public static string? CoverArtIdFrom(Uri coverUri) =>
        coverUri.AbsolutePath.EndsWith("/getCoverArt", StringComparison.OrdinalIgnoreCase)
            ? coverUri.Query.TrimStart('?').Split('&')
                .Select(p => p.Split('=', 2))
                .Where(p => p.Length == 2 && p[0] == "id")
                .Select(p => Uri.UnescapeDataString(p[1]))
                .FirstOrDefault()
            : null;

    public Uri GetStreamUri(string songId) => BuildUri("stream", [new("id", songId)]);

    public Uri GetDownloadUri(string songId) => BuildUri("download", [new("id", songId)]);

    public Uri GetCoverArtUri(string coverArtId, int? size = null)
    {
        List<KeyValuePair<string, string>> parameters = [new("id", coverArtId)];
        if (size is not null)
        {
            parameters.Add(new("size", size.Value.ToString()));
        }

        return BuildUri("getCoverArt", parameters);
    }

    public Uri BuildUri(string endpoint, IEnumerable<KeyValuePair<string, string>>? parameters = null)
    {
        var query = new StringBuilder();
        void Add(string key, string value)
        {
            query.Append(query.Length == 0 ? '?' : '&')
                .Append(Uri.EscapeDataString(key))
                .Append('=')
                .Append(Uri.EscapeDataString(value));
        }

        Add("u", _credentials.Username);
        Add("t", _token);
        Add("s", _salt);
        Add("v", ApiVersion);
        Add("c", ClientName);
        Add("f", "json");
        foreach (var (key, value) in parameters ?? [])
        {
            Add(key, value);
        }

        var baseUrl = _credentials.ServerUrl.ToString().TrimEnd('/');
        return new Uri($"{baseUrl}/rest/{endpoint}{query}");
    }

    /// <summary>
    /// Ruft einen Endpunkt auf und liest das Element <paramref name="property"/> aus der Antwort.
    /// </summary>
    private async Task<T?> GetAsync<T>(
        string endpoint,
        string property,
        IEnumerable<KeyValuePair<string, string>>? parameters = null,
        CancellationToken cancellationToken = default)
    {
        using var document = await GetAsync(endpoint, parameters, cancellationToken);
        return document.RootElement.GetProperty("subsonic-response").TryGetProperty(property, out var element)
            ? element.Deserialize<T>(JsonOptions)
            : default;
    }

    /// <summary>
    /// Ruft einen Endpunkt auf und gibt das Element "subsonic-response" zurück.
    /// Wirft <see cref="SubsonicException"/>, wenn der Server status="failed" meldet.
    /// </summary>
    private async Task<JsonDocument> GetAsync(
        string endpoint,
        IEnumerable<KeyValuePair<string, string>>? parameters = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(BuildUri(endpoint, parameters), cancellationToken);
        response.EnsureSuccessStatusCode();
        return await ParseResponseAsync(response, cancellationToken);
    }

    private static async Task<JsonDocument> ParseResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        if (!document.RootElement.TryGetProperty("subsonic-response", out var root))
        {
            document.Dispose();
            throw new SubsonicException(0, "Antwort ist keine Subsonic-Antwort.");
        }

        if (root.GetProperty("status").GetString() != "ok")
        {
            var code = 0;
            var message = "Unbekannter Fehler";
            if (root.TryGetProperty("error", out var error))
            {
                code = error.TryGetProperty("code", out var c) ? c.GetInt32() : 0;
                message = error.TryGetProperty("message", out var m) ? m.GetString() ?? message : message;
            }

            document.Dispose();
            throw new SubsonicException(code, message);
        }

        return document;
    }
}
