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
public static class LibraryGrouper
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
    public static IReadOnlyList<LocalAlbum> GroupAlbums(IEnumerable<Track> tracks) =>
        tracks
            .GroupBy(t => $"{NonEmpty(t.Album) ?? ""}\n{NonEmpty(t.AlbumArtist) ?? t.Folder ?? NonEmpty(t.Artist) ?? ""}", StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new LocalAlbum(
                g.Key,
                g.Select(t => NonEmpty(t.Album)).FirstOrDefault(a => a is not null) ?? UnknownAlbum,
                AlbumArtist([.. g]),
                g.OrderBy(t => t.DiscNumber ?? 1)
                    .ThenBy(t => t.TrackNumber ?? int.MaxValue)
                    .ThenBy(t => t.Title, NaturalStringComparer.Instance)
                    .ToList()))
            .OrderBy(a => a.Title, NaturalStringComparer.Instance)
            .ThenBy(a => a.Artist, NaturalStringComparer.Instance)
            .ToList();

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
