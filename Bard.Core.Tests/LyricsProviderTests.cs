using System.Net;
using System.Text;
using Bard.Core.Downloads;
using Bard.Core.Lyrics;
using Bard.Core.Models;
using Bard.Core.Subsonic;

namespace Bard.Core.Tests;

public class LyricsProviderTests
{
    private static readonly SubsonicCredentials Credentials = new(new Uri("https://music.example.com/"), "josef", "sesame");

    private readonly MemoryLyricsStore _store = new();
    private readonly FakeFiles _files = new();
    private readonly DownloadManagerTests.InMemoryDownloadStore _downloads = new();

    [Fact]
    public async Task DownloadStartedFromLocalLibrary_UsesSubsonicCache()
    {
        // Dieselbe Datei, aber über "external" statt "external_primary" adressiert.
        await _downloads.SaveAsync(new DownloadedTrack { TrackId = "subsonic:s-1", LocalUri = "content://media/external_primary/audio/media/42" });
        await _store.SaveAsync(new CachedLyrics { TrackId = "subsonic:s-1", Text = "[00:01.00]Zugeordnet" });
        var provider = new LyricsProvider(_store, _downloads, _files, () => Client(Offline()));
        var local = Track("local:Music/Bard/Spiritbox/Jaded/01 - Jaded.flac", "content://media/external/audio/media/42", TrackSource.Local)
            with { Folder = "Music/Bard/Spiritbox/Jaded/" };

        var lyrics = await provider.GetAsync(local);

        Assert.Equal("Zugeordnet", Assert.Single(lyrics!.Lines).Text);
    }

    [Fact]
    public async Task LocalTrackOutsideDownloads_DoesNotAskServer()
    {
        await _downloads.SaveAsync(new DownloadedTrack { TrackId = "subsonic:s-1", LocalUri = "content://media/external/audio/media/42" });
        var provider = new LyricsProvider(_store, _downloads, _files, () => throw new InvalidOperationException("kein Server"));
        var local = Track("local:Music/Other/a.mp3", "content://media/external/audio/media/42", TrackSource.Local) with { Folder = "Music/Other/" };

        Assert.Null(await provider.GetAsync(local));
    }

    [Fact]
    public async Task CacheDownloadsAsync_FetchesMissingAndRemembersEmptyResults()
    {
        await _downloads.SaveAsync(new DownloadedTrack { TrackId = "subsonic:s-1", LocalUri = "content://media/1", Title = "Mit Text", Artist = "A" });
        await _downloads.SaveAsync(new DownloadedTrack { TrackId = "subsonic:s-2", LocalUri = "content://media/2", Title = "Ohne Text", Artist = "A" });
        await _downloads.SaveAsync(new DownloadedTrack { TrackId = "subsonic:s-3", LocalUri = "content://media/3", Title = "Schon da", Artist = "A" });
        await _downloads.SaveAsync(new DownloadedTrack { TrackId = "file:Music/Bard/x.mp3", LocalUri = "content://media/4", Title = "Gefunden" });
        await _store.SaveAsync(new CachedLyrics { TrackId = "subsonic:s-3", Text = "Alt", FetchedAtUtc = DateTime.UtcNow });
        var handler = new StubHttpHandler(request => StubHttpHandler.Json(
            request.RequestUri!.AbsolutePath == "/rest/getLyrics" && request.RequestUri.Query.Contains("Mit%20Text")
                ? """{"subsonic-response":{"status":"ok","lyrics":{"value":"Neu"}}}"""
                : request.RequestUri.AbsolutePath == "/rest/getLyrics"
                    ? """{"subsonic-response":{"status":"ok","lyrics":{}}}"""
                    : """{"subsonic-response":{"status":"failed","error":{"code":0,"message":"Unknown"}}}"""));
        var provider = new LyricsProvider(_store, _downloads, _files, () => Client(handler));
        var client = (await Client(handler))!;

        var progress = new ProgressLog();
        var first = await provider.CacheDownloadsAsync(client, progress);
        var second = await provider.CacheDownloadsAsync(client, progress);

        Assert.Equal(new LyricsCacheResult(2, 1, 2), first);
        Assert.True(first.IsComplete);
        Assert.Equal(new LyricsCacheResult(0, 0, 0), second);
        // Erst "0 von 2", dann je Titel; der zweite Lauf meldet nichts.
        Assert.Equal([0, 1, 2], progress.Reports.Select(r => r.Done));

        Assert.Equal("Neu", (await _store.GetAsync("subsonic:s-1"))!.Text);
        Assert.Equal("", (await _store.GetAsync("subsonic:s-2"))!.Text);
        Assert.Equal("Alt", (await _store.GetAsync("subsonic:s-3"))!.Text);
        // Zweiter Lauf fragt nichts mehr nach.
        Assert.Equal(2, handler.Requests.Count(r => r.AbsolutePath == "/rest/getLyrics"));
    }

    [Fact]
    public async Task CacheDownloadsAsync_StopsWhenOffline()
    {
        await _downloads.SaveAsync(new DownloadedTrack { TrackId = "subsonic:s-1", LocalUri = "content://media/1", Title = "A" });
        await _downloads.SaveAsync(new DownloadedTrack { TrackId = "subsonic:s-2", LocalUri = "content://media/2", Title = "B" });
        var handler = Offline();
        var provider = new LyricsProvider(_store, _downloads, _files, () => Client(handler));

        var result = await provider.CacheDownloadsAsync((await Client(handler))!);

        Assert.Equal(new LyricsCacheResult(0, 0, 2), result);
        Assert.False(result.IsComplete);

        Assert.Single(handler.Requests);
        Assert.Null(await _store.GetAsync("subsonic:s-1"));
    }

    [Fact]
    public async Task LocalTrack_ReadsEmbeddedLyrics_WithoutServer()
    {
        _files.Add("content://media/1", "[00:01.00]Aus der Datei");
        var provider = new LyricsProvider(_store, _downloads, _files, () => throw new InvalidOperationException("kein Server"));

        var lyrics = await provider.GetAsync(Track("local:Music/a.flac", "content://media/1", TrackSource.Local));

        Assert.Equal("Aus der Datei", Assert.Single(lyrics!.Lines).Text);
    }

    [Fact]
    public async Task StreamedTrack_FetchesFromServerOnce_AndCaches()
    {
        var handler = ServerWithLyrics("Vom Server");
        var provider = new LyricsProvider(_store, _downloads, _files, () => Client(handler));
        var track = Track("subsonic:s-1", "https://music.example.com/rest/stream?id=s-1", TrackSource.Subsonic);

        var first = await provider.GetAsync(track);
        var second = await provider.GetAsync(track);

        Assert.Equal("Vom Server", Assert.Single(first!.Lines).Text);
        Assert.Equal(first.Lines, second!.Lines);
        Assert.Single(handler.Requests, r => r.AbsolutePath == "/rest/getLyrics");
        Assert.Equal("Vom Server", (await _store.GetAsync("subsonic:s-1"))!.Text);
    }

    [Fact]
    public async Task DownloadedTrack_UsesCacheWhenOffline()
    {
        await _store.SaveAsync(new CachedLyrics { TrackId = "subsonic:s-1", Text = "[00:02.00]Gespeichert" });
        var provider = new LyricsProvider(_store, _downloads, _files, () => Client(Offline()));

        var lyrics = await provider.GetAsync(Track("subsonic:s-1", "content://media/2", TrackSource.Downloaded));

        Assert.True(lyrics!.IsSynced);
        Assert.Equal("Gespeichert", lyrics.Lines[0].Text);
    }

    [Fact]
    public async Task DownloadedTrack_SyncedFromServerBeatsPlainEmbedded()
    {
        _files.Add("content://media/2", "Nur Text");
        var provider = new LyricsProvider(_store, _downloads, _files, () => Client(ServerWithLyrics("[00:01.00]Synchron")));

        var lyrics = await provider.GetAsync(Track("subsonic:s-1", "content://media/2", TrackSource.Downloaded));

        Assert.True(lyrics!.IsSynced);
    }

    [Fact]
    public async Task Offline_FallsBackToEmbedded()
    {
        _files.Add("content://media/2", "Nur Text");
        var provider = new LyricsProvider(_store, _downloads, _files, () => Client(Offline()));

        var lyrics = await provider.GetAsync(Track("subsonic:s-1", "content://media/2", TrackSource.Downloaded));

        Assert.Equal("Nur Text", Assert.Single(lyrics!.Lines).Text);
    }

    [Fact]
    public async Task MissingOnServer_AsksOnlyOncePerSession()
    {
        var handler = ServerWithLyrics(null);
        var provider = new LyricsProvider(_store, _downloads, _files, () => Client(handler));
        var track = Track("subsonic:s-1", "https://music.example.com/rest/stream?id=s-1", TrackSource.Subsonic);

        Assert.Null(await provider.GetAsync(track));
        Assert.Null(await provider.GetAsync(track));

        Assert.Single(handler.Requests, r => r.AbsolutePath == "/rest/getLyrics");
    }

    private static Track Track(string id, string uri, TrackSource source) =>
        new(id, "Holy Roller", "Spiritbox", "Eternal Blue", null, new Uri(uri), source);

    private static Task<SubsonicClient?> Client(StubHttpHandler handler) =>
        Task.FromResult<SubsonicClient?>(new SubsonicClient(new HttpClient(handler), Credentials));

    private static StubHttpHandler ServerWithLyrics(string? text)
    {
        var lyrics = text is null ? "{}" : "{\"value\":" + System.Text.Json.JsonSerializer.Serialize(text) + "}";
        return new(request => StubHttpHandler.Json(request.RequestUri!.AbsolutePath == "/rest/getLyrics"
            ? "{\"subsonic-response\":{\"status\":\"ok\",\"lyrics\":" + lyrics + "}}"
            : """{"subsonic-response":{"status":"failed","error":{"code":0,"message":"Unknown"}}}"""));
    }

    private static StubHttpHandler Offline() => new(_ => throw new HttpRequestException("offline", null, HttpStatusCode.ServiceUnavailable));

    /// <summary>
    /// "Dateien", die nur aus einem FLAC-Kopf mit Vorbis-Kommentar LYRICS bestehen.
    /// </summary>
    private sealed class FakeFiles : IAudioFileOpener
    {
        private readonly Dictionary<Uri, byte[]> _files = [];

        public void Add(string uri, string lyrics)
        {
            var entry = Encoding.UTF8.GetBytes($"LYRICS={lyrics}");
            var comment = new List<byte>();
            comment.AddRange(BitConverter.GetBytes(0u)); // ohne Hersteller
            comment.AddRange(BitConverter.GetBytes(1u));
            comment.AddRange(BitConverter.GetBytes((uint)entry.Length));
            comment.AddRange(entry);
            _files[new Uri(uri)] = [.. "fLaC"u8, 0x84, 0, (byte)(comment.Count >> 8), (byte)comment.Count, .. comment];
        }

        public Stream? Open(Uri uri) => _files.TryGetValue(uri, out var bytes) ? new MemoryStream(bytes) : null;
    }

    /// <summary>
    /// Merkt sich Meldungen sofort (Progress&lt;T&gt; würde sie verzögert über den SynchronizationContext schicken).
    /// </summary>
    private sealed class ProgressLog : IProgress<LyricsCacheResult>
    {
        public List<LyricsCacheResult> Reports { get; } = [];

        public void Report(LyricsCacheResult value) => Reports.Add(value);
    }

    private sealed class MemoryLyricsStore : ILyricsStore
    {
        private readonly Dictionary<string, CachedLyrics> _items = [];

        public Task<CachedLyrics?> GetAsync(string trackId) => Task.FromResult(_items.GetValueOrDefault(trackId));

        public Task SaveAsync(CachedLyrics lyrics)
        {
            _items[lyrics.TrackId] = lyrics;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string trackId)
        {
            _items.Remove(trackId);
            return Task.CompletedTask;
        }
    }
}
