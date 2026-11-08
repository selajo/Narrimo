using System.Net;
using System.Net.Http.Headers;

namespace Bard.Core.Tests;

/// <summary>
/// Beantwortet jede Anfrage über <paramref name="respond"/>; merkt sich die aufgerufenen URLs.
/// </summary>
internal sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<Uri> Requests { get; } = [];

    public static HttpResponseMessage Json(string json) => Content(System.Text.Encoding.UTF8.GetBytes(json), "application/json");

    public static HttpResponseMessage Content(byte[] bytes, string mediaType)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        return Task.FromResult(respond(request));
    }
}
