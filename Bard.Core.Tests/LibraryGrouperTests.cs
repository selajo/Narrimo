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

    private const string TsunamiSea = "Music/Bard/Spiritbox/Tsunami Sea/";

    /// <summary>
    /// So liegt das Album auf dem Gerät: Vorab-Singles mit eigenem Album-Tag und Titelnummer 1 im Albumordner.
    /// </summary>
    private static Track[] TsunamiSeaWithSingles() =>
    [
        Song("Fata Morgana", "Spiritbox", "Tsunami Sea", track: 1, albumArtist: "Spiritbox", folder: TsunamiSea, file: "01 - Fata Morgana.flac"),
        Song("Black Rainbow", "Spiritbox", "Tsunami Sea", track: 2, albumArtist: "Spiritbox", folder: TsunamiSea, file: "02 - Black Rainbow.flac"),
        Song("Perfect Soul", "Spiritbox", "Perfect Soul", track: 1, albumArtist: "Spiritbox", folder: TsunamiSea, file: "03 - Perfect Soul.flac"),
        Song("Keep Sweet", "Spiritbox", "Tsunami Sea", track: 4, albumArtist: "Spiritbox", folder: TsunamiSea, file: "04 - Keep Sweet.flac"),
        Song("No Loss, No Love", "Spiritbox", "No Loss, No Love", track: 1, albumArtist: "Spiritbox", folder: TsunamiSea, file: "08 - No Loss, No Love.flac"),
        Song("Jaded", "Spiritbox", "Jaded", track: 1, albumArtist: "Spiritbox", folder: "Music/Bard/Spiritbox/Jaded/", file: "01 - Jaded.flac"),
    ];

    [Fact]
    public void WithoutMerging_SinglesInAlbumFolder_AreOwnAlbums()
    {
        var albums = LibraryGrouper.GroupAlbums(TsunamiSeaWithSingles());

        Assert.Equal(["Jaded", "No Loss, No Love", "Perfect Soul", "Tsunami Sea"], albums.Select(a => a.Title));
    }

    [Fact]
    public void MergeSingles_PutsSinglesIntoAlbumOfTheirFolder_InFileNameOrder()
    {
        var albums = LibraryGrouper.GroupAlbums(TsunamiSeaWithSingles(), mergeSingles: true);

        Assert.Equal(["Jaded", "Tsunami Sea"], albums.Select(a => a.Title));
        Assert.Equal(
            ["Fata Morgana", "Black Rainbow", "Perfect Soul", "Keep Sweet", "No Loss, No Love"],
            albums[1].Tracks.Select(t => t.Title));
    }

    [Fact]
    public void MergeSingles_WithoutFileNumbers_AppendsSingles()
    {
        var albums = LibraryGrouper.GroupAlbums(
        [
            Song("B", "Spiritbox", "Tsunami Sea", track: 2, folder: TsunamiSea),
            Song("A", "Spiritbox", "Tsunami Sea", track: 1, folder: TsunamiSea),
            Song("Single", "Spiritbox", "Perfect Soul", track: 1, folder: TsunamiSea),
        ], mergeSingles: true);

        Assert.Equal(["A", "B", "Single"], Assert.Single(albums).Tracks.Select(t => t.Title));
    }

    [Fact]
    public void MergeSingles_FolderNamedAfterAlbum_TakesEquallySmallSingles()
    {
        // Vom Album liegt nur ein Titel da, daneben zwei Singles mit je einem Titel.
        const string folder = "Music/Bard/Catch Your Breath/Not Broken Enough/";
        var album = Assert.Single(LibraryGrouper.GroupAlbums(
        [
            Song("Lost", "Catch Your Breath", "Lost", track: 1, folder: folder, file: "07 - Lost.flac"),
            Song("[Gen]inside", "Catch Your Breath", "Not Broken Enough", track: 10, folder: folder, file: "10 - [Gen]inside.flac"),
            Song("Dark", "Catch Your Breath", "Dark", track: 1, folder: folder, file: "08 - Dark.flac"),
        ], mergeSingles: true));

        Assert.Equal("Not Broken Enough", album.Title);
        Assert.Equal(["Lost", "Dark", "[Gen]inside"], album.Tracks.Select(t => t.Title));
    }

    [Fact]
    public void MergedAlbum_TakesCoverFromAlbumTracksFirst()
    {
        const string folder = "Music/Bard/Demi Lovato/REVAMPED/";
        var album = Assert.Single(LibraryGrouper.GroupAlbums(
        [
            Song("Heart Attack (Rock Version)", "Demi Lovato", "Heart Attack (rock version)", track: 1, folder: folder, file: "01 - Heart Attack (Rock Version).flac"),
            Song("Cool for the Summer (Rock Version)", "Demi Lovato", "REVAMPED", track: 4, folder: folder, file: "04 - Cool for the Summer (Rock Version).m4a"),
        ], mergeSingles: true));

        Assert.Equal("Heart Attack (Rock Version)", album.Tracks[0].Title);
        Assert.Equal("Cool for the Summer (Rock Version)", album.CoverTracks.First().Title);
    }

    [Fact]
    public void MergeSingles_DeluxeFolder_TakesStandardEditionAndSingles_InDiscOrder()
    {
        const string folder = "Music/Bard/Poppy/I Disagree (more)/";
        var album = Assert.Single(LibraryGrouper.GroupAlbums(
        [
            Song("Concrete", "Poppy", "I Disagree", track: 1, disc: 1, folder: folder, file: "01 - Concrete.flac"),
            Song("I Disagree", "Poppy", "I Disagree", track: 2, disc: 1, folder: folder, file: "02 - I Disagree.flac"),
            Song("BLOODMONEY", "Poppy", "BLOODMONEY", track: 1, disc: 1, folder: folder, file: "03 - BLOODMONEY.flac"),
            Song("If It Bleeds", "Poppy", "I Disagree (more)", track: 11, disc: 1, folder: folder, file: "11 - If It Bleeds.m4a"),
            Song("Don't Ask", "Poppy", "I Disagree (more)", track: 4, disc: 2, folder: folder, file: "2-04 - Don't Ask.flac"),
            Song("Khaos x4", "Poppy", "I Disagree (more)", track: 13, disc: 1, folder: folder, file: "2-03 - Khaos x4.m4a"),
            Song("Bleep Bloop", "Poppy", "I Disagree (more)", track: 2, disc: 2, folder: folder, file: "2-02 - Bleep Bloop.flac"),
        ], mergeSingles: true));

        Assert.Equal("I Disagree (more)", album.Title);
        Assert.Equal(
            ["Concrete", "I Disagree", "BLOODMONEY", "If It Bleeds", "Bleep Bloop", "Khaos x4", "Don't Ask"],
            album.Tracks.Select(t => t.Title));
    }

    [Fact]
    public void MergeSingles_LeavesSharedFolderAlone()
    {
        // Lose Dateien in "Music/": Kein Album ist nach dem Ordner benannt oder stellt die Mehrheit.
        var albums = LibraryGrouper.GroupAlbums(
        [
            Song("A", "Spiritbox", "Eternal Blue", albumArtist: "Spiritbox", file: "01 - A.mp3"),
            Song("B", "Spiritbox", "Eternal Blue", albumArtist: "Spiritbox", file: "02 - B.mp3"),
            Song("C", "Spiritbox", "Rotoscope", albumArtist: "Spiritbox", file: "01 - C.mp3"),
            Song("D", "Spiritbox", "Jaded", albumArtist: "Spiritbox", file: "01 - D.mp3"),
        ], mergeSingles: true);

        Assert.Equal(["Eternal Blue", "Jaded", "Rotoscope"], albums.Select(a => a.Title));
    }

    [Fact]
    public void MergeSingles_KeepsOtherArtistsSeparate()
    {
        var albums = LibraryGrouper.GroupAlbums(
        [
            Song("A", "Spiritbox", "Tsunami Sea", albumArtist: "Spiritbox", folder: TsunamiSea),
            Song("B", "Spiritbox", "Tsunami Sea", albumArtist: "Spiritbox", folder: TsunamiSea),
            Song("C", "Someone Else", "Guest", albumArtist: "Someone Else", folder: TsunamiSea),
        ], mergeSingles: true);

        Assert.Equal(2, albums.Count);
    }

    private static Track Song(string title, string? artist, string? album, int? track = null, int? disc = null, string? albumArtist = null, string folder = "Music/", string? file = null) =>
        new($"local:{folder}{file ?? title}", title, artist, album, TimeSpan.FromMinutes(3), new Uri("content://media/1"), TrackSource.Local,
            Folder: folder, AlbumArtist: albumArtist, TrackNumber: track, DiscNumber: disc, FileName: file);
}
