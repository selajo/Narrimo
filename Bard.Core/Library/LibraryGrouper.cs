using Bard.Core.Models;

namespace Bard.Core.Library;

/// <summary>
/// Ein Album der lokalen Bibliothek, zusammengesetzt aus den Tags der Titel.
/// </summary>
/// <param name="Id">Schlüssel aus Album und Albumkünstler (bzw. Ordner), eindeutig in der Bibliothek.</param>
/// <param name="Artist">Albumkünstler, sonst der gemeinsame Künstler aller Titel oder "Verschiedene Künstler".</param>
/// <param name="Tracks">In Album-Reihenfolge (CD, Tracknummer).</param>
public sealed record LocalAlbum(string Id, string Title, string Artist, IReadOnlyList<Track> Tracks)
{
    public TimeSpan Duration => TimeSpan.FromTicks(Tracks.Sum(t => t.Duration?.Ticks ?? 0));

    /// <summary>
    /// Titel, aus denen das Album-Cover gelesen wird: zuerst die mit dem Album-Tag dieses Albums, dann eingeordnete
    /// Singles – deren Cover zeigt meist die Single, nicht das Album.
    /// </summary>
    public IEnumerable<Track> CoverTracks =>
        Tracks.OrderBy(t => string.Equals(t.Album?.Trim(), Title, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1);
}

/// <summary>
/// Ein Künstler der lokalen Bibliothek mit seinen Alben (nach Titel sortiert).
/// </summary>
public sealed record LocalArtist(string Name, IReadOnlyList<LocalAlbum> Albums)
{
    public IEnumerable<Track> Tracks => Albums.SelectMany(a => a.Tracks);
}

/// <summary>
/// Fasst die Titel auf dem Gerät zu Alben und Künstlern zusammen.
/// </summary>
public static partial class LibraryGrouper
{
    // Anzeigenamen; die App setzt sie passend zur gewählten Sprache.
    public static string UnknownAlbum { get; set; } = "Unknown album";
    public static string UnknownArtist { get; set; } = "Unknown artist";
    public static string VariousArtists { get; set; } = "Various artists";

    /// <summary>
    /// Titel mit gleichem Album-Tag gehören zusammen, wenn sie denselben Albumkünstler haben – oder, ohne diesen Tag,
    /// im selben Ordner liegen. So bleiben Sampler beisammen, gleichnamige Alben verschiedener Künstler
    /// ("Greatest Hits") aber getrennt.
    /// </summary>
    /// <param name="mergeSingles">Vorab-Singles, die im Ordner ihres Albums liegen, in dieses Album einsortieren
    /// (siehe <see cref="MergeSingles"/>).</param>
    public static IReadOnlyList<LocalAlbum> GroupAlbums(IEnumerable<Track> tracks, bool mergeSingles = false)
    {
        var albums = tracks
            .GroupBy(t => $"{NonEmpty(t.Album) ?? ""}\n{NonEmpty(t.AlbumArtist) ?? t.Folder ?? NonEmpty(t.Artist) ?? ""}", StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new LocalAlbum(
                g.Key,
                g.Select(t => NonEmpty(t.Album)).FirstOrDefault(a => a is not null) ?? UnknownAlbum,
                AlbumArtist([.. g]),
                g.OrderBy(t => t.DiscNumber ?? 1)
                    .ThenBy(t => t.TrackNumber ?? int.MaxValue)
                    .ThenBy(t => t.Title, NaturalStringComparer.Instance)
                    .ToList()))
            .ToList();

        return (mergeSingles ? MergeSingles(albums) : albums)
            .OrderBy(a => a.Title, NaturalStringComparer.Instance)
            .ThenBy(a => a.Artist, NaturalStringComparer.Instance)
            .ToList();
    }

    /// <summary>
    /// Vorab-Singles tragen oft ihren eigenen Album-Tag (z. B. "Perfect Soul" mit Titelnummer 1), liegen aber im Ordner
    /// des Albums ("Spiritbox/Tsunami Sea/03 - Perfect Soul.flac"). Dann ergäbe jede Single ein eigenes Album mit einem
    /// Titel, und dem Album fehlt sie. Zusammengeführt werden nur Alben desselben Künstlers, die ganz in einem Ordner
    /// liegen: alle in das Album, nach dem der Ordner benannt ist (auch die Grundausgabe in die erweiterte) – oder, ohne
    /// solches, kleinere ins größte, sofern es dort die Mehrheit der Titel stellt.
    /// So bleibt ein Sammelordner wie "Music/" mit lose verstreuten Alben unangetastet.
    /// </summary>
    private static List<LocalAlbum> MergeSingles(List<LocalAlbum> albums)
    {
        var result = new List<LocalAlbum>();
        foreach (var group in albums.GroupBy(a => (OnlyFolder(a) ?? "\0" + a.Id, a.Artist.ToLowerInvariant())))
        {
            var folder = group.Key.Item1;
            if (folder.StartsWith('\0') || group.Count() == 1)
            {
                result.AddRange(group);
                continue;
            }

            // Ist der Ordner nach einem Album benannt, gehört alles darin zu diesem – auch wenn davon nur ein Titel
            // daliegt und der Rest aus ebenso großen Singles besteht. Passen mehrere Namen ("I Disagree" und
            // "I Disagree (more)" im Ordner "I Disagree (more)"), gilt der längste: die erweiterte Ausgabe enthält die
            // Grundausgabe. Ohne passenden Namen nur kleinere Alben ins größte, sofern es die Mehrheit stellt.
            var folderName = folder.TrimEnd('/', '\\').Split('/', '\\')[^1];
            var named = group
                .Where(a => folderName.Contains(a.Title, StringComparison.CurrentCultureIgnoreCase))
                .MaxBy(a => a.Title.Length);
            var largest = group.MaxBy(a => a.Tracks.Count)!;
            var singles = named is not null
                ? group.Where(a => a != named).ToList()
                : largest.Tracks.Count * 2 > group.Sum(a => a.Tracks.Count)
                    ? group.Where(a => a != largest && a.Tracks.Count < largest.Tracks.Count).ToList()
                    : [];
            var host = named ?? largest;
            if (singles.Count == 0)
            {
                result.AddRange(group);
                continue;
            }

            result.Add(host with { Tracks = MergedOrder(host.Tracks, singles.SelectMany(a => a.Tracks).ToList()) });
            result.AddRange(group.Where(a => a != host && !singles.Contains(a)));
        }

        return result;
    }

    /// <summary>
    /// Die Titelnummer einer Single ist meist 1 und sagt nichts über ihren Platz im Album. Die Nummer vorn im Dateinamen
    /// ("03 - Perfect Soul.flac", bei mehreren CDs "2-03 - Khaos x4.m4a") schon – sie zählt, wenn alle Titel eine haben
    /// und keine doppelt ist. Sonst bleibt das Album, wie es ist, und die Singles kommen ans Ende.
    /// </summary>
    private static List<Track> MergedOrder(IReadOnlyList<Track> albumTracks, IReadOnlyList<Track> singles)
    {
        var all = albumTracks.Concat(singles).ToList();
        var positions = all.ToDictionary(t => t, FilePosition);
        if (positions.Values.All(p => p is not null) && positions.Values.Distinct().Count() == all.Count)
        {
            return all.OrderBy(t => positions[t]).ToList();
        }

        return [.. albumTracks, .. singles.OrderBy(t => t.Title, NaturalStringComparer.Instance)];
    }

    /// <summary>
    /// CD und Titelnummer vorn im Dateinamen; ohne CD-Angabe im Namen gilt die aus dem Tag.
    /// </summary>
    private static (int Disc, int Number)? FilePosition(Track track)
    {
        if (track.FileName is null || FilePositionPattern().Match(track.FileName) is not { Success: true } match)
        {
            return null;
        }

        var disc = match.Groups["disc"].Success ? int.Parse(match.Groups["disc"].ValueSpan) : track.DiscNumber ?? 1;
        return (disc, int.Parse(match.Groups["number"].ValueSpan));
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^(?:(?<disc>\d{1,2})-)?(?<number>\d{1,3})(?!\d)")]
    private static partial System.Text.RegularExpressions.Regex FilePositionPattern();

    /// <summary>
    /// Der Ordner, in dem alle Titel des Albums liegen; null, wenn sie verteilt sind oder keinen Ordner haben.
    /// </summary>
    private static string? OnlyFolder(LocalAlbum album)
    {
        var folders = album.Tracks.Select(t => t.Folder).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return folders is [{ Length: > 0 } folder] ? folder : null;
    }

    /// <summary>
    /// Ordnet die Alben ihrem Albumkünstler zu, damit Gastauftritte ("feat. …") keine eigenen Künstler ergeben.
    /// </summary>
    public static IReadOnlyList<LocalArtist> GroupArtists(IEnumerable<LocalAlbum> albums) =>
        albums
            .GroupBy(a => a.Artist, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new LocalArtist(g.First().Artist, g.OrderBy(a => a.Title, NaturalStringComparer.Instance).ToList()))
            .OrderBy(a => a.Name, NaturalStringComparer.Instance)
            .ToList();

    private static string AlbumArtist(IReadOnlyList<Track> tracks)
    {
        if (tracks.Select(t => NonEmpty(t.AlbumArtist)).FirstOrDefault(a => a is not null) is { } albumArtist)
        {
            return albumArtist;
        }

        var artists = tracks
            .Select(t => NonEmpty(t.Artist))
            .OfType<string>()
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return artists.Count switch
        {
            0 => UnknownArtist,
            1 => artists[0],
            _ => VariousArtists,
        };
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
