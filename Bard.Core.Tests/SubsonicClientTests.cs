using Bard.Core.Subsonic;

namespace Bard.Core.Tests;

public class SubsonicClientTests
{
    private static readonly SubsonicCredentials Credentials = new(new Uri("https://music.example.com/"), "josef", "sesame");

    [Fact]
    public void BuildUri_UsesTokenAuthentication()
    {
        var client = new SubsonicClient(new HttpClient(), Credentials, () => "c19b2d");

        var uri = client.GetStreamUri("song 1");

        // Beispiel aus der Subsonic-API-Doku: md5("sesame" + "c19b2d")
        Assert.Equal(
            "https://music.example.com/rest/stream?u=josef&t=26719a1196d2a940705a59634eb18eab&s=c19b2d&v=1.16.1&c=bard&f=json&id=song%201",
            uri.AbsoluteUri);
    }

    [Fact]
    public async Task PingAsync_Succeeds_WhenStatusOk()
    {
        var client = CreateClient("""{"subsonic-response":{"status":"ok","version":"1.16.1"}}""");

        await client.PingAsync();
    }

    [Fact]
    public async Task PingAsync_Throws_WhenServerReportsError()
    {
        var client = CreateClient("""{"subsonic-response":{"status":"failed","error":{"code":40,"message":"Wrong username or password"}}}""");

        var ex = await Assert.ThrowsAsync<SubsonicException>(() => client.PingAsync());

        Assert.Equal(40, ex.Code);
        Assert.Equal("Wrong username or password", ex.Message);
    }

    [Fact]
    public async Task GetArtistIndexAsync_KeepsIndexSections()
    {
        var client = CreateClient("""
            {"subsonic-response":{"status":"ok","artists":{"index":[
              {"name":"A","artist":[{"id":"ar-1","name":"Architects","albumCount":3,"coverArt":"ar-ar-1"}]},
              {"name":"B","artist":[]},
              {"name":"S","artist":[{"id":"ar-2","name":"Spiritbox","albumCount":2}]}
            ]}}}
            """);

        var index = await client.GetArtistIndexAsync();

        Assert.Equal(["A", "S"], index.Select(i => i.Name));
        Assert.Equal("Architects", Assert.Single(index[0].Artists).Name);
        Assert.Equal(3, index[0].Artists[0].AlbumCount);
        Assert.Null(index[1].Artists[0].CoverArt);
    }

    [Fact]
    public async Task GetAlbumSongsAsync_ReadsSongs_AndAcceptsNumericIds()
    {
        var client = CreateClient("""
            {"subsonic-response":{"status":"ok","album":{"id":"al-1","name":"Tsunami Sea","song":[
              {"id":17,"title":"Perfect Soul","artist":"Spiritbox","album":"Tsunami Sea","track":1,"duration":215,"coverArt":"al-1"}
            ]}}}
            """);

        var song = Assert.Single(await client.GetAlbumSongsAsync("al-1"));
        var track = client.ToTrack(song);

        Assert.Equal("17", song.Id);
        Assert.Equal("subsonic:17", track.Id);
        Assert.Equal(TimeSpan.FromSeconds(215), track.Duration);
        Assert.Contains("/rest/getCoverArt", track.CoverUri!.AbsoluteUri);
    }

    [Fact]
    public void BuildUri_KeepsSameSaltPerClient_SoCoverUrlsCanBeCached()
    {
        var client = new SubsonicClient(new HttpClient(), Credentials);

        Assert.Equal(client.GetCoverArtUri("al-1"), client.GetCoverArtUri("al-1"));
    }

    private static SubsonicClient CreateClient(string json) =>
        new(new HttpClient(new StubHttpHandler(_ => StubHttpHandler.Json(json))), Credentials);
}
