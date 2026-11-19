using Bard.Core.Library;
using Bard.Core.Models;

namespace Bard.Core.Tests;

public class LibraryGrouperTests
{
    [Fact]
    public void GroupsByAlbum_AndSortsByDiscAndTrackNumber()
    {
        var album = Assert.Single(LibraryGrouper.GroupAlbums(
        [
            Song("Tsunami Sea", "Spiritbox", "Tsunami Sea", track: 1, disc: 2),
            Song("Black Rainbow", "Spiritbox", "Tsunami Sea", track: 2),
            Song("Fata Morgana", "Spiritbox", "Tsunami Sea", track: 1),
        ]));

        Assert.Equal("Tsunami Sea", album.Title);
        Assert.Equal("Spiritbox", album.Artist);
        Assert.Equal(["Fata Morgana", "Black Rainbow", "Tsunami Sea"], album.Tracks.Select(t => t.Title));
    }

    [Fact]
    public void SameAlbumName_DifferentFolders_StaysSeparate()
    {
        var albums = LibraryGrouper.GroupAlbums(
        [
            Song("A", "Queen", "Greatest Hits", folder: "Music/Queen/Greatest Hits/"),
            Song("B", "ABBA", "Greatest Hits", folder: "Music/ABBA/Greatest Hits/"),
        ]);

        Assert.Equal(["ABBA", "Queen"], albums.Select(a => a.Artist));
    }

    [Fact]
    public void Compilation_WithoutAlbumArtist_IsVariousArtists()
    {
        var album = Assert.Single(LibraryGrouper.GroupAlbums(
        [
            Song("A", "Queen", "Bravo Hits", folder: "Music/Bravo/"),
            Song("B", "ABBA", "Bravo Hits", folder: "Music/Bravo/"),
        ]));

        Assert.Equal(LibraryGrouper.VariousArtists, album.Artist);
    }

    [Fact]
    public void AlbumArtist_KeepsAlbumTogether_AcrossFeaturedArtists()
    {
        var artist = Assert.Single(LibraryGrouper.GroupArtists(LibraryGrouper.GroupAlbums(
        [
            Song("A", "Spiritbox", "Eternal Blue", albumArtist: "Spiritbox", folder: "Music/1/"),
            Song("B", "Spiritbox feat. Sam Carter", "Eternal Blue", albumArtist: "Spiritbox", folder: "Music/2/"),
            Song("C", "Spiritbox", "Rotoscope", albumArtist: "Spiritbox"),
        ])));

        Assert.Equal("Spiritbox", artist.Name);
        Assert.Equal(["Eternal Blue", "Rotoscope"], artist.Albums.Select(a => a.Title));
        Assert.Equal(3, artist.Tracks.Count());
    }

    [Fact]
    public void MissingTags_FallBackToUnknown()
    {
        var album = Assert.Single(LibraryGrouper.GroupAlbums([Song("A", null, null)]));

        Assert.Equal(LibraryGrouper.UnknownAlbum, album.Title);
        Assert.Equal(LibraryGrouper.UnknownArtist, album.Artist);
    }

    [Fact]
    public void Artists_AreMergedIgnoringCase_AndSortedNaturally()
    {
        var artists = LibraryGrouper.GroupArtists(LibraryGrouper.GroupAlbums(
        [
            Song("A", "Spiritbox", "X", folder: "1/"),
            Song("B", "spiritbox", "Y", folder: "2/"),
            Song("C", "10 Years", "Z", folder: "3/"),
            Song("D", "2Pac", "W", folder: "4/"),
        ]));

        Assert.Equal(["2Pac", "10 Years", "Spiritbox"], artists.Select(a => a.Name));
        Assert.Equal(2, artists[2].Albums.Count);
    }

    private static Track Song(string title, string? artist, string? album, int? track = null, int? disc = null, string? albumArtist = null, string folder = "Music/") =>
        new($"local:{folder}{title}", title, artist, album, TimeSpan.FromMinutes(3), new Uri("content://media/1"), TrackSource.Local,
            Folder: folder, AlbumArtist: albumArtist, TrackNumber: track, DiscNumber: disc);
}
