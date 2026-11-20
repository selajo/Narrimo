using System.Globalization;
using System.Text;
using Bard.Core.Models;

namespace Bard.Core.Playlists;

/// <summary>
/// Ein Eintrag einer M3U-Datei: der Ort der Datei bzw. des Streams und was in den #EXT-Zeilen davor steht.
/// </summary>
/// <param name="BardId">Unsere Titel-ID aus der Zeile "#EXTBARD:", falls die Datei von Bard stammt.</param>
public sealed record M3uItem(string Location, string? Title, string? Artist, string? Album, TimeSpan? Duration, string? BardId);

/// <summary>
/// Liest und schreibt Playlisten im Format M3U8 (erweitertes M3U in UTF-8), das praktisch jeder Player versteht.
/// Zusätzlich zum üblichen "#EXTINF" schreibt Bard die eigene Titel-ID in eine Zeile "#EXTBARD:" –
/// andere Player überspringen sie, beim Import zurück in Bard findet sich so jeder Titel wieder,
/// auch Subsonic-Titel, die keine Datei auf dem Gerät haben.
/// </summary>
public static class M3uPlaylist
{
    public const string FileExtension = ".m3u8";
    public const string MimeType = "audio/x-mpegurl";

    /// <summary>
    /// Hier liegt der gemeinsame Speicher auf Android; lokale Titel werden mit diesem Pfad exportiert.
    /// </summary>
    public const string AndroidStorageRoot = "/storage/emulated/0/";

    private const string BardTag = "#EXTBARD:";

    /// <param name="subsonicServer">Adresse des Subsonic-Servers, um Subsonic-Titel als Stream-Adresse zu schreiben (ohne Zugangsdaten).</param>
    public static string Write(string name, IEnumerable<PlaylistEntry> entries, Uri? subsonicServer = null)
    {
        var text = new StringBuilder();
        text.Append("#EXTM3U\n");
        text.Append("#PLAYLIST:").Append(OneLine(name)).Append('\n');
        foreach (var entry in entries)
        {
            var seconds = entry.Duration is { } duration ? (long)Math.Round(duration.TotalSeconds) : -1;
            var display = string.IsNullOrWhiteSpace(entry.Artist) ? entry.Title : $"{entry.Artist} - {entry.Title}";
            text.Append("#EXTINF:").Append(seconds.ToString(CultureInfo.InvariantCulture)).Append(',').Append(OneLine(display)).Append('\n');
            if (!string.IsNullOrWhiteSpace(entry.Album))
            {
                text.Append("#EXTALB:").Append(OneLine(entry.Album)).Append('\n');
            }

            text.Append(BardTag).Append(OneLine(entry.TrackId)).Append('\n');
            text.Append(Location(entry, subsonicServer)).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>
    /// Wo der Titel liegt: bei lokalen Titeln der absolute Pfad auf dem Gerät, bei Subsonic-Titeln die Stream-Adresse
    /// ohne Zugangsdaten (die gehören nicht in eine Datei, die man teilt).
    /// </summary>
    public static string Location(PlaylistEntry entry, Uri? subsonicServer = null)
    {
        if (entry.LocalPath is { } path)
        {
            return AndroidStorageRoot + path;
        }

        if (entry.SubsonicSongId is { } songId)
        {
            return subsonicServer is null
                ? entry.TrackId
                : $"{subsonicServer.ToString().TrimEnd('/')}/rest/stream?id={Uri.EscapeDataString(songId)}";
        }

        return entry.TrackId;
    }

    /// <summary>
    /// Liest M3U und M3U8, mit oder ohne "#EXTM3U"-Kopf. Unbekannte #-Zeilen werden übergangen.
    /// </summary>
    /// <returns>Den Namen aus "#PLAYLIST:" (oder null) und die Einträge in ihrer Reihenfolge.</returns>
    public static (string? Name, IReadOnlyList<M3uItem> Items) Parse(string content)
    {
        string? name = null;
        var items = new List<M3uItem>();
        string? title = null, artist = null, album = null, bardId = null;
        TimeSpan? duration = null;

        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim().TrimStart('﻿');
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith('#'))
            {
                if (TryValue(line, "#PLAYLIST:", out var playlistName))
                {
                    name = playlistName;
                }
                else if (TryValue(line, "#EXTINF:", out var info))
                {
                    (duration, artist, title) = ParseInfo(info);
                }
                else if (TryValue(line, "#EXTALB:", out var albumName))
                {
                    album = albumName;
                }
                else if (TryValue(line, "#EXTART:", out var artistName))
                {
                    artist ??= artistName;
                }
                else if (TryValue(line, BardTag, out var id))
                {
                    bardId = id;
                }

                continue;
            }

            items.Add(new M3uItem(line, title, artist, album, duration, bardId));
            title = artist = album = bardId = null;
            duration = null;
        }

        return (string.IsNullOrWhiteSpace(name) ? null : name, items);
    }

    /// <summary>
    /// Dateiname ohne Zeichen, die Android oder Windows nicht mögen, z. B. "Sommer 2026.m3u8".
    /// </summary>
    public static string FileName(string playlistName)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var safe = new string(playlistName.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim().Trim('.');
        return (safe.Length == 0 ? "Playlist" : safe) + FileExtension;
    }

    /// <summary>
    /// "#EXTINF:245,Artist - Title" – Dauer in Sekunden (-1 für unbekannt), dann Anzeige-Text.
    /// Manche Programme schreiben Attribute zwischen Dauer und Komma (tvg-id="…"); die werden übergangen.
    /// </summary>
    private static (TimeSpan? Duration, string? Artist, string? Title) ParseInfo(string info)
    {
        var comma = info.IndexOf(',');
        var durationText = (comma >= 0 ? info[..comma] : info).Trim().Split(' ')[0];
        var display = comma >= 0 ? info[(comma + 1)..].Trim() : "";

        TimeSpan? duration = double.TryParse(durationText, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds > 0
            ? TimeSpan.FromSeconds(seconds)
            : null;

        var separator = display.IndexOf(" - ", StringComparison.Ordinal);
        return separator > 0
            ? (duration, display[..separator].Trim(), display[(separator + 3)..].Trim())
            : (duration, null, display.Length > 0 ? display : null);
    }

    private static bool TryValue(string line, string tag, out string value)
    {
        if (line.StartsWith(tag, StringComparison.OrdinalIgnoreCase))
        {
            value = line[tag.Length..].Trim();
            return true;
        }

        value = "";
        return false;
    }

    private static string OneLine(string value) => value.ReplaceLineEndings(" ").Trim();
}

/// <summary>
/// Ordnet die Einträge einer importierten M3U-Datei Titeln zu, die Bard abspielen kann.
/// </summary>
public static class PlaylistImporter
{
    private static readonly string[] StorageRoots = [M3uPlaylist.AndroidStorageRoot, "/sdcard/", "/storage/self/primary/", "/mnt/sdcard/"];

    /// <summary>
    /// Sucht zu jedem Eintrag den passenden Titel:
    /// 1. Bards eigene ID ("#EXTBARD:"), 2. der Dateipfad, 3. eine Subsonic-Stream-Adresse,
    /// 4. derselbe Dateiname, 5. Titel und Künstler aus "#EXTINF".
    /// Was sich nicht zuordnen lässt, zählt <c>Missing</c>.
    /// </summary>
    public static (IReadOnlyList<PlaylistEntry> Entries, int Missing) Match(IReadOnlyList<M3uItem> items, IReadOnlyList<Track> localTracks)
    {
        var byId = new Dictionary<string, Track>(StringComparer.OrdinalIgnoreCase);
        var byFileName = new Dictionary<string, Track>(StringComparer.OrdinalIgnoreCase);
        var byTitle = new Dictionary<(string, string), Track>();
        foreach (var track in localTracks)
        {
            byId.TryAdd(track.Id, track);
            byFileName.TryAdd(FileNameOf(track.Id), track);
            byTitle.TryAdd(TitleKey(track.Title, track.Artist), track);
        }

        var entries = new List<PlaylistEntry>();
        var missing = 0;
        foreach (var item in items)
        {
            if (Resolve(item, byId, byFileName, byTitle) is { } entry)
            {
                entries.Add(entry);
            }
            else
            {
                missing++;
            }
        }

        return (entries, missing);
    }

    private static PlaylistEntry? Resolve(
        M3uItem item,
        Dictionary<string, Track> byId,
        Dictionary<string, Track> byFileName,
        Dictionary<(string, string), Track> byTitle)
    {
        if (item.BardId is { } bardId)
        {
            if (byId.TryGetValue(bardId, out var known))
            {
                return PlaylistEntry.FromTrack(known);
            }

            if (bardId.StartsWith(PlaylistEntry.SubsonicPrefix, StringComparison.Ordinal))
            {
                return FromItem(item, bardId);
            }
        }

        var location = Uri.UnescapeDataString(item.Location.Replace('\\', '/'));
        if (location.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            location = location["file://".Length..];
        }

        if (StorageRoots.FirstOrDefault(root => location.StartsWith(root, StringComparison.OrdinalIgnoreCase)) is { } storageRoot
            && byId.TryGetValue(PlaylistEntry.LocalPrefix + location[storageRoot.Length..], out var byPath))
        {
            return PlaylistEntry.FromTrack(byPath);
        }

        if (byId.TryGetValue(PlaylistEntry.LocalPrefix + location.TrimStart('/'), out var byRelativePath))
        {
            return PlaylistEntry.FromTrack(byRelativePath);
        }

        if (SubsonicSongId(location) is { } songId)
        {
            return FromItem(item, PlaylistEntry.SubsonicPrefix + songId);
        }

        if (!location.Contains("://", StringComparison.Ordinal) && byFileName.TryGetValue(FileNameOf(location), out var sameFile))
        {
            return PlaylistEntry.FromTrack(sameFile);
        }

        return item.Title is { } title && byTitle.TryGetValue(TitleKey(title, item.Artist), out var sameTitle)
            ? PlaylistEntry.FromTrack(sameTitle)
            : null;
    }

    /// <summary>
    /// Subsonic-Titel ohne Server-Abfrage: Titel, Künstler usw. kommen aus der M3U-Datei.
    /// </summary>
    private static PlaylistEntry FromItem(M3uItem item, string trackId) => new()
    {
        TrackId = trackId,
        Title = item.Title ?? trackId,
        Artist = item.Artist,
        Album = item.Album,
        DurationMs = item.Duration is { } duration ? (long)duration.TotalMilliseconds : null,
        Source = TrackSource.Subsonic,
    };

    /// <summary>
    /// "https://server/rest/stream?id=123" bzw. "…/rest/stream.view?id=123&amp;u=…" → "123".
    /// </summary>
    private static string? SubsonicSongId(string location)
    {
        if (!Uri.TryCreate(location, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || !uri.AbsolutePath.Contains("/rest/stream", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return uri.Query.TrimStart('?').Split('&')
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2 && p[0] == "id")
            .Select(p => Uri.UnescapeDataString(p[1]))
            .FirstOrDefault();
    }

    private static string FileNameOf(string path) => path[(path.LastIndexOfAny(['/', ':']) + 1)..];

    private static (string, string) TitleKey(string title, string? artist) =>
        (title.Trim().ToUpperInvariant(), (artist ?? "").Trim().ToUpperInvariant());
}
