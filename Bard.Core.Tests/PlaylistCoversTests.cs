using Bard.Core.Playlists;

namespace Bard.Core.Tests;

public sealed class PlaylistCoversTests
{
    [Fact]
    public void DistinctAlbums_TakesFirstTrackPerAlbum_InPlaylistOrder()
    {
        var entries = new[]
        {
            Entry("local:a1", "Spiritbox", "Tsunami Sea"),
            Entry("subsonic:1", "Poppy", "I Disagree", coverArt: "al-7"),
            Entry("local:a2", "spiritbox", "tsunami sea"),
            Entry("subsonic:2", "Poppy", "Other name, same cover", coverArt: "al-7"),
            Entry("local:x", "Someone", null),
            Entry("local:y", "Someone", null),
        };

        Assert.Equal(["local:a1", "subsonic:1", "local:x", "local:y"], PlaylistCovers.DistinctAlbums(entries).Select(e => e.TrackId));
    }

    [Fact]
    public void ShuffledAlbums_ContainsEachAlbumOnce_InVaryingOrder()
    {
        var entries = Enumerable.Range(1, 8).Select(i => Entry($"local:{i}", "Artist", $"Album {i}")).ToList();

        var orders = Enumerable.Range(0, 10)
            .Select(seed => PlaylistCovers.ShuffledAlbums(entries, new Random(seed)).Select(e => e.TrackId).ToList())
            .ToList();

        Assert.All(orders, order => Assert.Equal(entries.Select(e => e.TrackId).Order(), order.Order()));
        Assert.True(orders.Select(o => string.Join(",", o)).Distinct().Count() > 1);
    }

    [Theory]
    [InlineData(0, new string[0])]
    [InlineData(1, new[] { "a" })]
    [InlineData(3, new[] { "a" })]
    [InlineData(4, new[] { "a", "b", "c", "d" })]
    [InlineData(6, new[] { "a", "b", "c", "d" })]
    public void Choose_UsesMosaicOnlyWithFourCovers(int available, string[] expected) =>
        Assert.Equal(expected, PlaylistCovers.Choose(new[] { "a", "b", "c", "d", "e", "f" }.Take(available).ToList()));

    private static PlaylistEntry Entry(string trackId, string? artist, string? album, string? coverArt = null) =>
        new() { TrackId = trackId, Title = trackId, Artist = artist, Album = album, CoverArtId = coverArt };
}
