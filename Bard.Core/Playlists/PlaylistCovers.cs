namespace Bard.Core.Playlists;

/// <summary>
/// Woraus das automatische Cover einer Playlist besteht: aus den Covern von vier zufällig gewählten,
/// verschiedenen Alben (als 2×2-Mosaik), bei weniger Alben aus einem davon. Bei jedem Anzeigen neu gewürfelt.
/// </summary>
public static class PlaylistCovers
{
    /// <summary>
    /// So viele Cover braucht das Mosaik.
    /// </summary>
    public const int MosaicCount = 4;

    /// <summary>
    /// Je Album der erste Titel, in Playlist-Reihenfolge. Titel ohne Album zählen jeweils für sich.
    /// </summary>
    public static IEnumerable<PlaylistEntry> DistinctAlbums(IEnumerable<PlaylistEntry> entries)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (seen.Add(AlbumKey(entry)))
            {
                yield return entry;
            }
        }
    }

    /// <summary>
    /// Je Album ein Titel, in zufälliger Reihenfolge – in dieser Reihenfolge werden Cover gesucht,
    /// bis vier gefunden sind (Alben ohne Cover werden übersprungen).
    /// </summary>
    public static IReadOnlyList<PlaylistEntry> ShuffledAlbums(IEnumerable<PlaylistEntry> entries, Random random)
    {
        var albums = DistinctAlbums(entries).ToArray();
        random.Shuffle(albums);
        return albums;
    }

    /// <summary>
    /// Erkennt dasselbe Album: über die Cover-ID des Servers, sonst über Album und Künstler.
    /// </summary>
    public static string AlbumKey(PlaylistEntry entry) =>
        entry.CoverArtId is { } coverArt ? $"cover:{coverArt}"
        : string.IsNullOrWhiteSpace(entry.Album) ? $"track:{entry.TrackId}"
        : $"album:{entry.Artist?.Trim()}|{entry.Album.Trim()}";

    /// <summary>
    /// Aus den gefundenen Covern (je Album eins, schon gemischt) das, was angezeigt wird:
    /// vier für das Mosaik, sonst nur das erste, ohne Cover nichts.
    /// </summary>
    public static IReadOnlyList<T> Choose<T>(IReadOnlyList<T> covers) =>
        covers.Count >= MosaicCount ? covers.Take(MosaicCount).ToList()
        : covers.Count > 0 ? [covers[0]]
        : [];
}
