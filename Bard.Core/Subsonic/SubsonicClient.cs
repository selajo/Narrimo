using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Bard.Core.Subsonic;

/// <summary>
/// Minimaler Client für die Subsonic-REST-API (kompatibel mit Navidrome, Airsonic, Gonic …).
/// Authentifizierung per Token: t = md5(passwort + salt), s = salt.
/// </summary>
public sealed class SubsonicClient
{
    public const string ApiVersion = "1.16.1";
    public const string ClientName = "bard";

    private readonly HttpClient _http;
    private readonly SubsonicCredentials _credentials;
    private readonly Func<string> _saltFactory;

    public SubsonicClient(HttpClient http, SubsonicCredentials credentials, Func<string>? saltFactory = null)
    {
        _http = http;
        _credentials = credentials;
        _saltFactory = saltFactory ?? (() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)));
    }

    public async Task PingAsync(CancellationToken cancellationToken = default)
    {
        using var _ = await GetAsync("ping", cancellationToken: cancellationToken);
    }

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
        var salt = _saltFactory();
        var token = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(_credentials.Password + salt)));

        var query = new StringBuilder();
        void Add(string key, string value)
        {
            query.Append(query.Length == 0 ? '?' : '&')
                .Append(Uri.EscapeDataString(key))
                .Append('=')
                .Append(Uri.EscapeDataString(value));
        }

        Add("u", _credentials.Username);
        Add("t", token);
        Add("s", salt);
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
