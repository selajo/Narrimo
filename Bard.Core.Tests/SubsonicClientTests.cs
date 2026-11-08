using System.Net;
using System.Text;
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

    private static SubsonicClient CreateClient(string json) =>
        new(new HttpClient(new StubHandler(json)), Credentials);

    private sealed class StubHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
    }
}
