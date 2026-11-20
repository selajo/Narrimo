using Bard.Core.Models;
using Bard.Core.Playlists;

namespace Bard.Core.Tests;

public sealed class M3uPlaylistTests
{
    private static readonly Uri Server = new("https://music.example/");

    [Fact]
    public void Write_ProducesExtendedM3u_WithAbsoluteLocalPathsAndStreamUrlsWithoutCredentials()
    {
        var entries = new[]
        {
            new PlaylistEntry { TrackId = "local:Music/Spiritbox/01 Fata Morgana.flac", Title = "Fata Morgana", Artist = "Spiritbox", Album = "Tsunami Sea", DurationMs = 245_400 },
            new PlaylistEntry { TrackId = "subsonic:abc", Title = "Holy Roller", Source = TrackSource.Subsonic },
        };

        var text = M3uPlaylist.Write("Heavy", entries, Server);

        Assert.Equal(
            "#EXTM3U\n" +
            "#PLAYLIST:Heavy\n" +
            "#EXTINF:245,Spiritbox - Fata Morgana\n" +
            "#EXTALB:Tsunami Sea\n" +
            "#EXTBARD:local:Music/Spiritbox/01 Fata Morgana.flac\n" +
            "/storage/emulated/0/Music/Spiritbox/01 Fata Morgana.flac\n" +
            "#EXTINF:-1,Holy Roller\n" +
            "#EXTBARD:subsonic:abc\n" +
            "https://music.example/rest/stream?id=abc\n",
            text);
    }

    [Fact]
    public void Parse_ReadsWhatWriteWrote()
    {
        var text = M3uPlaylist.Write("Heavy", [new PlaylistEntry { TrackId = "subsonic:abc", Title = "Holy Roller", Artist = "Spiritbox", Album = "Eternal Blue", DurationMs = 200_000 }]);

        var (name, items) = M3uPlaylist.Parse(text);

        Assert.Equal("Heavy", name);
        var item = Assert.Single(items);
        Assert.Equal(new M3uItem("subsonic:abc", "Holy Roller", "Spiritbox", "Eternal Blue", TimeSpan.FromSeconds(200), "subsonic:abc"), item);
    }

    [Fact]
    public void Parse_HandlesPlainM3uWithWindowsLineEndingsAndBom()
    {
        var (name, items) = M3uPlaylist.Parse("\uFEFFC:\\Music\\a.mp3\r\n\r\n# comment\r\nb.mp3\r\n");

        Assert.Null(name);
        Assert.Equal(["C:\\Music\\a.mp3", "b.mp3"], items.Select(i => i.Location));
        Assert.All(items, i => Assert.Null(i.Title));
    }

    [Theory]
    [InlineData("Sommer 2026", "Sommer 2026.m3u8")]
    [InlineData("AC/DC: Best of?", "AC_DC_ Best of_.m3u8")]
    [InlineData("...", "Playlist.m3u8")]
    public void FileName_ReplacesInvalidCharacters(string name, string expected) =>
        Assert.Equal(expected, M3uPlaylist.FileName(name));

    [Fact]
    public void Match_FindsTracksByBardIdPathFileNameStreamUrlAndTitle()
    {
        var local = new[]
        {
            Local("Music/A/one.mp3", "One", "A"),
            Local("Music/B/two.mp3", "Two", "B"),
            Local("Music/C/three.mp3", "Three", "C"),
            Local("Music/D/four.mp3", "Four", "D"),
        };
        var items = new[]
        {
            new M3uItem("/whatever", null, null, null, null, "local:Music/A/one.mp3"),
            new M3uItem("/sdcard/Music/B/two.mp3", null, null, null, null, null),
            new M3uItem("D:\\Backup\\three.mp3", null, null, null, null, null),
            new M3uItem("https://other.example/rest/stream.view?u=x&id=s1", "Streamed", "X", null, TimeSpan.FromSeconds(10), null),
            new M3uItem("https://radio.example/live", "Four", "D", null, null, null),
            new M3uItem("/storage/emulated/0/Music/gone.mp3", "Gone", null, null, null, null),
            new M3uItem("subsonic:s2", "Sub", null, null, null, "subsonic:s2"),
        };

        var (entries, missing) = PlaylistImporter.Match(items, local);

        Assert.Equal(1, missing);
        Assert.Equal(
            ["local:Music/A/one.mp3", "local:Music/B/two.mp3", "local:Music/C/three.mp3", "subsonic:s1", "local:Music/D/four.mp3", "subsonic:s2"],
            entries.Select(e => e.TrackId));
        Assert.Equal("Streamed", entries[3].Title);
        Assert.Equal(TrackSource.Subsonic, entries[3].Source);
    }

    private static Track Local(string path, string title, string artist) =>
        new($"local:{path}", title, artist, null, null, new Uri("content://media/1"), TrackSource.Local);
}
