using System.Net;
using Bard.Core.Downloads;
using Bard.Core.Library;
using static Bard.Core.Tests.DownloadManagerTests;

namespace Bard.Core.Tests;

public class CoverSearchTests
{
    private const string UserAgent = "Narrimo/test ( https://example.com )";

    [Theory]
    [InlineData("Tsunami Sea", "Spiritbox", "release:(Tsunami Sea) artist:(Spiritbox)")]
    [InlineData("P3D & P5D Full Soundtrack", "Various Artists", "release:(P3D P5D Full Soundtrack)")]
    [InlineData("Persona 4 + Advanced CD (Collector's Edition)", null, "release:(Persona 4 Advanced CD Collector's Edition)")]
    [InlineData("Black AND White", "AC/DC", "release:(Black and White) artist:(AC DC)")]
    public void BuildQuery_EscapesLuceneSyntax_AndSkipsVariousArtists(string album, string? artist, string expected) =>
        Assert.Equal(expected, MusicBrainzCoverSearch.BuildQuery(album, artist));

    [Fact]
    public void BuildQuery_ReturnsNull_WhenNothingIsLeft() =>
        Assert.Null(MusicBrainzCoverSearch.BuildQuery(" + - ", "Spiritbox"));

    [Fact]
    public async Task SearchAsync_ReturnsReleasesWithCover_AndFallsBackToReleaseGroup()
    {
        var http = new StubHttpHandler(request => request.RequestUri!.AbsoluteUri switch
        {
            var url when url.StartsWith("https://musicbrainz.org/ws/2/release/") => StubHttpHandler.Json("""
                {"releases":[
                  {"id":"r-1","title":"Tsunami Sea","date":"2025-03-07","country":"XW","media":[{"format":"Digital Media"}],
                   "artist-credit":[{"name":"Spiritbox","joinphrase":" & "},{"name":"Friends"}],"release-group":{"id":"g-1"}},
                  {"id":"r-2","title":"Tsunami Sea (Deluxe)","release-group":{"id":"g-2"}},
                  {"id":"r-3","title":"Tsunami Sea (Vinyl)","release-group":{"id":"g-1"}},
                  {"id":"r-4","title":"Ohne Cover","release-group":{"id":"g-3"}}
                ]}
                """),
            "https://coverartarchive.org/release/r-1" => StubHttpHandler.Json("""
                {"images":[
                  {"front":false,"image":"http://coverartarchive.org/release/r-1/back.jpg","thumbnails":{}},
                  {"front":true,"image":"http://coverartarchive.org/release/r-1/1.jpg",
                   "thumbnails":{"250":"http://coverartarchive.org/release/r-1/1-250.jpg","1200":"http://coverartarchive.org/release/r-1/1-1200.jpg"}}
                ]}
                """),
            "https://coverartarchive.org/release-group/g-2" => StubHttpHandler.Json("""
                {"images":[{"front":true,"image":"https://coverartarchive.org/release/r-9/9.png","thumbnails":{"small":"https://coverartarchive.org/release/r-9/9-250.jpg"}}]}
                """),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var search = new MusicBrainzCoverSearch(new HttpClient(http), UserAgent);

        var results = await search.SearchAsync("Tsunami Sea", "Spiritbox");

        Assert.Collection(
            results,
            first =>
            {
                Assert.Equal("Tsunami Sea", first.Title);
                Assert.Equal("Spiritbox & Friends", first.Artist);
                Assert.Equal("2025 · XW · Digital Media", first.Details);
                // http:// wird zu https://, und eingebettet wird die 1200er-Fassung statt des Originals.
                Assert.Equal("https://coverartarchive.org/release/r-1/1-250.jpg", first.ThumbnailUri.AbsoluteUri);
                Assert.Equal("https://coverartarchive.org/release/r-1/1-1200.jpg", first.ImageUri.AbsoluteUri);
            },
            second =>
            {
                Assert.Equal("Tsunami Sea (Deluxe)", second.Title);
                Assert.Equal("", second.Details);
                Assert.Equal("https://coverartarchive.org/release/r-9/9.png", second.ImageUri.AbsoluteUri);
            });

        // Gruppe g-1 hat schon über r-1 ein Cover und wird deshalb nicht extra abgefragt.
        Assert.DoesNotContain(http.Requests, u => u.AbsolutePath.EndsWith("release-group/g-1"));
        Assert.Contains(http.Requests, u => u.AbsolutePath.EndsWith("release-group/g-3"));
    }

    [Fact]
    public async Task SearchAsync_SendsUserAgentAndQuery()
    {
        HttpRequestMessage? searchRequest = null;
        var http = new StubHttpHandler(request =>
        {
            searchRequest ??= request;
            return StubHttpHandler.Json("""{"releases":[]}""");
        });

        Assert.Empty(await new MusicBrainzCoverSearch(new HttpClient(http), UserAgent).SearchAsync("P3D & P5D", null));

        Assert.Equal(UserAgent, searchRequest!.Headers.UserAgent.ToString());
        Assert.Equal("release:(P3D P5D)", Uri.UnescapeDataString(searchRequest.RequestUri!.Query.Split('&')[0]["?query=".Length..]));
    }

    [Fact]
    public async Task SearchAsync_Throws_WhenMusicBrainzStaysUnavailable()
    {
        var http = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var search = new MusicBrainzCoverSearch(new HttpClient(http), UserAgent, TimeSpan.Zero);

        await Assert.ThrowsAsync<HttpRequestException>(() => search.SearchAsync("Tsunami Sea", null));
        Assert.Equal(3, http.Requests.Count);
    }

    [Fact]
    public async Task SearchAsync_Retries_WhenMusicBrainzIsBusy()
    {
        var calls = 0;
        var http = new StubHttpHandler(_ => ++calls == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : StubHttpHandler.Json("""{"releases":[]}"""));
        var search = new MusicBrainzCoverSearch(new HttpClient(http), UserAgent, TimeSpan.Zero);

        Assert.Empty(await search.SearchAsync("Tsunami Sea", null));
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task DownloadAsync_ConvertsUnsupportedFormatsToJpeg()
    {
        byte[] webp = [.. "RIFF\0\0\0\0WEBPVP8 "u8];
        var http = new StubHttpHandler(_ => StubHttpHandler.Content(webp, "image/webp"));
        var search = new MusicBrainzCoverSearch(new HttpClient(http), UserAgent);
        var candidate = new CoverCandidate("A", null, "", new Uri("https://example.com/s.jpg"), new Uri("https://example.com/l.webp"));

        Assert.Null(await search.DownloadAsync(candidate, converter: null));
        Assert.Equal(new CoverImage(Jpeg, "image/jpeg").Data, (await search.DownloadAsync(candidate, new JpegConverter()))!.Data);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LocalCoverWriter_ReplacesCovers_AndAsksOnceForForeignFiles(bool granted)
    {
        var writer = new FakeWriter();
        Uri own = new("content://media/external/audio/media/1"), foreign = new("content://media/external/audio/media/2");
        writer.Contents[own] = Mp3();
        writer.Contents[foreign] = Mp3();
        writer.ReadOnly.Add(foreign);
        writer.GrantWriteAccess = granted;

        // Die eigene Datei hat schon ein (anderes) Cover; es wird ersetzt.
        byte[] png = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
        await using (var audio = writer.OpenReadWrite(own))
        {
            CoverEmbedder.Embed(audio, new CoverImage(png, "image/png"));
        }

        var result = await new LocalCoverWriter(writer).EmbedAsync([own, foreign], new CoverImage(Jpeg, "image/jpeg"));

        Assert.Equal(granted ? new CoverRepairResult(2, 0) : new CoverRepairResult(1, 1), result);
        Assert.Equal([foreign], Assert.Single(writer.AccessRequests));
        Assert.Equal(Jpeg, FrontCover(writer.Contents[own]));
        Assert.Equal(granted, CoverEmbedder.HasCover(new MemoryStream(writer.Contents[foreign])));
    }

    private static byte[] FrontCover(byte[] audio)
    {
        using var file = TagLib.File.Create(new BytesAbstraction(audio), "taglib/mp3", TagLib.ReadStyle.None);
        return Assert.Single(file.Tag.Pictures).Data.Data;
    }

    private sealed class BytesAbstraction(byte[] bytes) : TagLib.File.IFileAbstraction
    {
        private readonly MemoryStream _stream = new(bytes);

        public string Name => "audio.mp3";

        public Stream ReadStream => _stream;

        public Stream WriteStream => _stream;

        public void CloseStream(Stream stream)
        {
        }
    }

    private sealed class JpegConverter : IImageConverter
    {
        public byte[]? ToJpeg(byte[] image) => Jpeg;
    }
}
