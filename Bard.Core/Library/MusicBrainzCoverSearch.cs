using System.Net;
using System.Text;
using System.Text.Json;
using Bard.Core.Downloads;

namespace Bard.Core.Library;

/// <summary>
/// Ein gefundenes Cover: Veröffentlichung bei MusicBrainz und das Bild dazu im Cover Art Archive.
/// </summary>
/// <param name="Details">Z. B. "2015 · US · CD"; leer, wenn MusicBrainz nichts davon kennt.</param>
/// <param name="ThumbnailUri">Kleines Bild (250 px) für die Trefferliste.</param>
/// <param name="ImageUri">Großes Bild zum Einbetten (höchstens 1200 px, sonst das Original).</param>
public sealed record CoverCandidate(string Title, string? Artist, string Details, Uri ThumbnailUri, Uri ImageUri);

/// <summary>
/// Sucht Album-Cover über MusicBrainz (freie Musikdatenbank) und lädt sie aus dem Cover Art Archive.
/// Beide Dienste brauchen keinen Schlüssel; MusicBrainz verlangt aber einen aussagekräftigen User-Agent
/// und höchstens eine Anfrage pro Sekunde – pro Suche wird nur eine gestellt.
/// </summary>
public sealed class MusicBrainzCoverSearch(HttpClient http, string userAgent, TimeSpan? retryDelay = null)
{
    private readonly TimeSpan _retryDelay = retryDelay ?? TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// So viele Veröffentlichungen werden auf ein Cover geprüft (je eine Anfrage beim Cover Art Archive).
    /// </summary>
    private const int MaxReleases = 15;

    private const int MaxParallelLookups = 4;

    private static readonly Uri MusicBrainz = new("https://musicbrainz.org/ws/2/");
    private static readonly Uri CoverArtArchive = new("https://coverartarchive.org/");

    /// <summary>
    /// Sammelbezeichnungen, die als Künstler die Suche nur verfälschen würden.
    /// </summary>
    private static readonly string[] VariousArtists = ["various artists", "various", "verschiedene interpreten", "va"];

    /// <summary>
    /// Cover zu einem Album, bester Treffer zuerst. Veröffentlichungen ohne Cover fallen weg.
    /// </summary>
    /// <param name="artist">Albumkünstler; hebt passende Treffer nach oben, schließt aber keine aus.</param>
    /// <exception cref="HttpRequestException">MusicBrainz nicht erreichbar oder überlastet.</exception>
    public async Task<IReadOnlyList<CoverCandidate>> SearchAsync(string album, string? artist, CancellationToken cancellationToken = default)
    {
        if (BuildQuery(album, artist) is not { } query)
        {
            return [];
        }

        var releases = await SearchReleasesAsync(query, cancellationToken);

        // Cover der einzelnen Veröffentlichungen; für Gruppen (z. B. Sonderausgabe und normale Ausgabe),
        // in denen keine davon eins hat, das Cover der Gruppe.
        var covers = await LookupAllAsync(releases.Select(r => $"release/{r.Id}").ToList(), cancellationToken);
        var groupsWithCover = releases.Where((_, i) => covers[i] is not null).Select(r => r.GroupId).ToHashSet();
        var missingGroups = releases
            .Where(r => r.GroupId is not null && !groupsWithCover.Contains(r.GroupId))
            .DistinctBy(r => r.GroupId)
            .ToList();
        var groupCovers = await LookupAllAsync(missingGroups.Select(r => $"release-group/{r.GroupId}").ToList(), cancellationToken);

        var candidates = new List<CoverCandidate>();
        for (var i = 0; i < releases.Count; i++)
        {
            if (covers[i] is { } cover)
            {
                candidates.Add(ToCandidate(releases[i], cover));
            }
            else if (missingGroups.FindIndex(r => r.GroupId == releases[i].GroupId) is var group and >= 0 && groupCovers[group] is { } groupCover)
            {
                candidates.Add(ToCandidate(releases[i], groupCover));
                groupCovers[group] = null; // nur einmal pro Gruppe
            }
        }

        // Dasselbe Bild an mehreren Veröffentlichungen nur einmal zeigen.
        return candidates.DistinctBy(c => c.ImageUri).ToList();
    }

    /// <summary>
    /// Lädt das große Bild eines Treffers. Null, wenn es kein JPEG oder PNG ist und sich nicht umwandeln lässt.
    /// </summary>
    public async Task<CoverImage?> DownloadAsync(CoverCandidate candidate, IImageConverter? converter, CancellationToken cancellationToken = default)
    {
        var data = await http.GetByteArrayAsync(candidate.ImageUri, cancellationToken);
        if (CoverImage.EmbeddableMimeType(data) is { } mimeType)
        {
            return new CoverImage(data, mimeType);
        }

        return converter?.ToJpeg(data) is { } jpeg ? new CoverImage(jpeg, "image/jpeg") : null;
    }

    /// <summary>
    /// Lucene-Abfrage für die MusicBrainz-Suche, z. B. <c>release:(Tsunami Sea) artist:(Spiritbox)</c>.
    /// Sonderzeichen der Abfragesprache werden zu Leerzeichen, damit Titel wie "P3D &amp; P5D" oder
    /// "… + Advanced CD" keine Syntaxfehler auslösen. Null, wenn vom Albumtitel nichts übrig bleibt.
    /// </summary>
    public static string? BuildQuery(string album, string? artist)
    {
        var title = Clean(album);
        if (title.Length == 0)
        {
            return null;
        }

        var query = $"release:({title})";
        if (artist is not null && Clean(artist) is { Length: > 0 } name && !VariousArtists.Contains(name.ToLowerInvariant()))
        {
            query += $" artist:({name})";
        }

        return query;
    }

    private static string Clean(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            builder.Append(@"+-&|!(){}[]^""~*?:\/".Contains(c) ? ' ' : c);
        }

        // Die Wörter AND, OR und NOT wären sonst Operatoren.
        var words = builder.ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w is "AND" or "OR" or "NOT" ? w.ToLowerInvariant() : w);
        return string.Join(' ', words);
    }

    private async Task<List<Release>> SearchReleasesAsync(string query, CancellationToken cancellationToken)
    {
        var uri = new Uri(MusicBrainz, $"release/?query={Uri.EscapeDataString(query)}&limit={MaxReleases}&fmt=json");
        using var response = await SendWithRetryAsync(uri, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        if (!document.RootElement.TryGetProperty("releases", out var releases) || releases.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return releases.EnumerateArray()
            .Select(ParseRelease)
            .OfType<Release>()
            .ToList();
    }

    /// <summary>
    /// MusicBrainz antwortet bei Last oder zu vielen Anfragen von derselben Adresse (z. B. mehrere Geräte im
    /// selben WLAN) öfter mit 503. Meist klappt es kurz danach; erst nach zwei Wiederholungen wird aufgegeben.
    /// </summary>
    private async Task<HttpResponseMessage> SendWithRetryAsync(Uri uri, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd(userAgent);
            var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode != HttpStatusCode.ServiceUnavailable || attempt == 2)
            {
                return response;
            }

            response.Dispose();
            await Task.Delay(_retryDelay * (attempt + 1), cancellationToken);
        }
    }

    private static Release? ParseRelease(JsonElement element)
    {
        if (String(element, "id") is not { } id || String(element, "title") is not { } title)
        {
            return null;
        }

        string? artist = null;
        if (element.TryGetProperty("artist-credit", out var credits) && credits.ValueKind == JsonValueKind.Array)
        {
            // Mehrere Künstler stehen hintereinander, jeweils mit ihrem Verbindungswort (" & ", " feat. ").
            artist = string.Concat(credits.EnumerateArray().Select(c => (String(c, "name") ?? "") + (String(c, "joinphrase") ?? "")));
        }

        string? groupId = null;
        if (element.TryGetProperty("release-group", out var group) && group.ValueKind == JsonValueKind.Object)
        {
            groupId = String(group, "id");
        }

        string? format = null;
        if (element.TryGetProperty("media", out var media) && media.ValueKind == JsonValueKind.Array)
        {
            format = media.EnumerateArray().Select(m => String(m, "format")).FirstOrDefault(f => f is not null);
        }

        var year = String(element, "date") is { Length: >= 4 } date ? date[..4] : null;
        var details = string.Join(" · ", new[] { year, String(element, "country"), format }.Where(s => !string.IsNullOrEmpty(s)));
        return new Release(id, groupId, title, string.IsNullOrWhiteSpace(artist) ? null : artist, details);
    }

    /// <summary>
    /// Fragt das Cover Art Archive nach allen <paramref name="paths"/>, ein paar gleichzeitig.
    /// Fehlt ein Cover oder klappt die Anfrage nicht, steht an der Stelle null.
    /// </summary>
    private async Task<Cover?[]> LookupAllAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var results = new Cover?[paths.Count];
        await Parallel.ForAsync(
            0,
            paths.Count,
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallelLookups, CancellationToken = cancellationToken },
            async (i, token) => results[i] = await LookupAsync(paths[i], token));
        return results;
    }

    private async Task<Cover?> LookupAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync(new Uri(CoverArtArchive, path), cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound || !response.IsSuccessStatusCode)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return ParseCover(document.RootElement);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // Ein fehlendes Cover soll nicht die ganze Suche scheitern lassen.
            return null;
        }
    }

    private static Cover? ParseCover(JsonElement root)
    {
        if (!root.TryGetProperty("images", out var images) || images.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var front = images.EnumerateArray()
            .Where(i => i.TryGetProperty("front", out var isFront) && isFront.ValueKind == JsonValueKind.True)
            .Cast<JsonElement?>()
            .FirstOrDefault();
        if (front is not { } image || String(image, "image") is not { } original)
        {
            return null;
        }

        var thumbnails = image.TryGetProperty("thumbnails", out var t) && t.ValueKind == JsonValueKind.Object ? t : default;
        string? Thumbnail(params string[] keys) => thumbnails.ValueKind == JsonValueKind.Object
            ? keys.Select(k => String(thumbnails, k)).FirstOrDefault(u => u is not null)
            : null;

        // Das Original kann mehrere MB groß sein; für ein eingebettetes Cover reichen 1200 px.
        var large = Thumbnail("1200", "500", "large") ?? original;
        var small = Thumbnail("250", "small", "500") ?? large;
        return Https(small) is { } smallUri && Https(large) is { } largeUri ? new Cover(smallUri, largeUri) : null;
    }

    /// <summary>
    /// Das Cover Art Archive nennt seine Bilder teils mit http://; Android lädt aber nur über https.
    /// </summary>
    private static Uri? Https(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        return uri.Scheme == Uri.UriSchemeHttp ? new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri : uri;
    }

    private static CoverCandidate ToCandidate(Release release, Cover cover) =>
        new(release.Title, release.Artist, release.Details, cover.Thumbnail, cover.Image);

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private sealed record Release(string Id, string? GroupId, string Title, string? Artist, string Details);

    private sealed record Cover(Uri Thumbnail, Uri Image);
}
