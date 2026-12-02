using Bard.Core.Downloads;
using Bard.Core.Models;
using Bard.Core.Subsonic;

namespace Bard.Core.Tests;

public class DownloadManagerTests
{
    private static readonly SubsonicAlbum Album = new("al-1", "Tsunami Sea", "Spiritbox", 2025, 2, 400, null);

    private static readonly SubsonicSong[] Songs =
    [
        new("s-1", "Black Rainbow", "Spiritbox", "Tsunami Sea", 1, 1, 200, null, "mp3", "audio/mpeg", 3),
        new("s-2", "Perfect Soul", "Spiritbox", "Tsunami Sea", 2, 1, 200, null, "flac", "audio/flac", 3),
    ];

    private readonly InMemoryDownloadStore _store = new();
    private readonly FakeWriter _writer = new();
    private readonly StubHttpHandler _http = new(_ => StubHttpHandler.Content([1, 2, 3], "audio/mpeg"));

    [Fact]
    public async Task DownloadAlbumAsync_SavesFilesIntoArtistAlbumFolder()
    {
        var manager = new DownloadManager(_store, _writer);
        var events = new List<DownloadStatus>();
        manager.StatusChanged += (_, status) => events.Add(status);

        var result = await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);

        Assert.Equal(
            ["Music/Narrimo/Spiritbox/Tsunami Sea/01 - Black Rainbow.mp3", "Music/Narrimo/Spiritbox/Tsunami Sea/02 - Perfect Soul.flac"],
            _writer.Saved.Select(f => f.Folder + f.FileName));
        Assert.Equal("audio/flac", _writer.Saved[1].MimeType);
        Assert.IsType<DownloadCompleted>(result.Value);
        Assert.Equal(
            [(nameof(DownloadQueued), 0), (nameof(DownloadRunning), 0), (nameof(DownloadRunning), 1), (nameof(DownloadRunning), 2), (nameof(DownloadCompleted), 2)],
            events.Select(e => (e.Phase.Value?.GetType().Name, e.Done)));
        Assert.Equal([0, 0, 3, 6, 6], events.Select(e => e.BytesDone));
        Assert.All(events, e => Assert.Equal(6, e.BytesTotal));
        Assert.False(manager.HasActiveDownloads);
        Assert.True(await manager.IsDownloadedAsync("subsonic:s-1"));
    }

    [Fact]
    public async Task DownloadAlbumAsync_SkipsSongsThatAreAlreadyDownloaded()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs[..1]);
        _http.Requests.Clear();

        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);

        var request = Assert.Single(_http.Requests);
        Assert.Contains("id=s-2", request.Query);
    }

    [Fact]
    public async Task ResolveAsync_UsesLocalFile_AndFallsBackToStreamWhenFileWasDeleted()
    {
        var manager = new DownloadManager(_store, _writer);
        var client = CreateClient();
        await manager.DownloadAlbumAsync(client, Album, Songs[..1]);
        var track = client.ToTrack(Songs[0]);

        var resolved = await manager.ResolveAsync(track);
        Assert.Equal(TrackSource.Downloaded, resolved.Source);
        Assert.Equal("content", resolved.StreamUri.Scheme);

        _writer.DeleteAll();
        var fallback = await manager.ResolveAsync(track);
        Assert.Equal(TrackSource.Subsonic, fallback.Source);
        Assert.Null(await _store.GetAsync(track.Id));
    }

    [Fact]
    public async Task AlreadyDownloadedSongs_CountTowardsBytesDone()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs[..1]);
        DownloadStatus? last = null;
        manager.StatusChanged += (_, s) => last = s;

        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);

        Assert.Equal(6, last?.BytesDone);
    }

    [Fact]
    public async Task AlreadyDownloadedSongs_CountAsDone_FromTheStart()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs[1..]);
        var events = new List<DownloadStatus>();
        manager.StatusChanged += (_, s) => events.Add(s);

        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);

        var firstRunning = events.First(e => e.Phase is DownloadRunning);
        Assert.Equal(1, firstRunning.Done);
        Assert.Equal(3, firstRunning.BytesDone);
        Assert.Equal(2, events[^1].Done);
    }

    [Fact]
    public async Task Cancel_StopsDownload_AndKeepsFinishedSongs()
    {
        var manager = new DownloadManager(_store, _writer);
        _writer.OnSave = (fileName, token) =>
        {
            if (fileName.StartsWith("02"))
            {
                manager.Cancel(Album.Id);
                token.ThrowIfCancellationRequested();
            }
        };

        var result = await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);

        Assert.IsType<DownloadCancelled>(result.Value);
        Assert.True(await manager.IsDownloadedAsync("subsonic:s-1"));
        Assert.False(await manager.IsDownloadedAsync("subsonic:s-2"));
        Assert.Null(manager.GetStatus(Album.Id));
    }

    [Fact]
    public async Task Cancel_IsReportedAsCancelled_EvenWhenConnectionThrowsIOException()
    {
        var manager = new DownloadManager(_store, _writer);
        DownloadStatus? last = null;
        manager.StatusChanged += (_, s) => last = s;
        _writer.OnSave = (_, _) =>
        {
            manager.Cancel(Album.Id);
            throw new IOException("Socket closed");
        };

        var result = await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);

        Assert.IsType<DownloadCancelled>(result.Value);
        Assert.IsType<DownloadCancelled>(last?.Phase.Value);
    }

    [Fact]
    public async Task SecondAlbum_WaitsUntilFirstIsDone()
    {
        var manager = new DownloadManager(_store, _writer);
        var release = new TaskCompletionSource();
        _writer.OnSaveAsync = _ => release.Task;
        var otherAlbum = Album with { Id = "al-2", Name = "Eternal Blue" };

        var first = manager.DownloadAlbumAsync(CreateClient(), Album, Songs[..1]);
        var second = manager.DownloadAlbumAsync(CreateClient(), otherAlbum, [Songs[1] with { Id = "s-3" }]);

        Assert.IsType<DownloadRunning>(manager.GetStatus(Album.Id)?.Phase.Value);
        Assert.IsType<DownloadQueued>(manager.GetStatus(otherAlbum.Id)?.Phase.Value);
        Assert.Equal([Album.Id, otherAlbum.Id], manager.ActiveDownloads.Select(d => d.Id));
        Assert.All(manager.ActiveDownloads, d => Assert.False(d.IsSongJob));

        release.SetResult();
        Assert.IsType<DownloadCompleted>((await first).Value);
        Assert.IsType<DownloadCompleted>((await second).Value);
        Assert.Empty(manager.ActiveDownloads);
    }

    [Fact]
    public async Task ActiveDownloads_AreListedInQueueOrder_NotAlphabetically()
    {
        var manager = new DownloadManager(_store, _writer);
        var release = new TaskCompletionSource();
        _writer.OnSaveAsync = _ => release.Task;
        SubsonicAlbum[] albums =
        [
            Album with { Id = "al-z", Name = "Zeta" },
            Album with { Id = "al-c", Name = "Charlie" },
            Album with { Id = "al-a", Name = "Alpha" },
            Album with { Id = "al-b", Name = "Bravo" },
        ];

        var runs = albums.Select((a, i) => manager.DownloadAlbumAsync(CreateClient(), a, [Songs[0] with { Id = $"s-q{i}" }])).ToList();

        Assert.Equal(["al-z", "al-c", "al-a", "al-b"], manager.ActiveDownloads.Select(d => d.Id));

        release.SetResult();
        Assert.All(await Task.WhenAll(runs), phase => Assert.IsType<DownloadCompleted>(phase.Value));
        Assert.Equal(["al-z", "al-c", "al-a", "al-b"], _writer.Saved.Select(f => f.Folder.Split('/')[^2]).Distinct().Select(n => albums.Single(a => a.Name == n).Id));
    }

    [Fact]
    public async Task Failure_IsReportedInsteadOfThrown()
    {
        var manager = new DownloadManager(_store, _writer);
        _writer.OnSave = (_, _) => throw new IOException("Speicher voll");

        DownloadStatus? last = null;
        manager.StatusChanged += (_, s) => last = s;

        var result = await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);

        Assert.IsType<DownloadFailed>(result.Value);
        Assert.Equal("Speicher voll", Assert.IsType<DownloadFailed>(last?.Phase.Value).Error);
    }

    [Fact]
    public async Task DownloadSongAsync_LoadsOnlyThatSong_IntoAlbumFolder()
    {
        var manager = new DownloadManager(_store, _writer);
        DownloadStatus? last = null;
        manager.StatusChanged += (_, s) => last = s;

        await manager.DownloadSongAsync(CreateClient(), Album, Songs[1]);

        var saved = Assert.Single(_writer.Saved);
        Assert.Equal("Music/Narrimo/Spiritbox/Tsunami Sea/02 - Perfect Soul.flac", saved.Folder + saved.FileName);
        Assert.Equal(DownloadManager.SongJobId("s-2"), last?.Id);
        Assert.Equal("Perfect Soul", last?.Name);
        Assert.Equal(Album.Id, last?.AlbumId);
        Assert.True(last?.IsSongJob);
    }

    [Fact]
    public async Task GetDownloadedAlbumsAsync_GroupsByAlbum_WithMetadataAndSize()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);

        var album = Assert.Single(await manager.GetDownloadedAlbumsAsync());

        Assert.Equal("al-1", album.AlbumId);
        Assert.Equal("Tsunami Sea", album.Name);
        Assert.Equal("Spiritbox", album.Artist);
        Assert.Equal(["Black Rainbow", "Perfect Soul"], album.Tracks.Select(t => t.Title));
        Assert.Equal(6, album.SizeBytes);
    }

    [Fact]
    public async Task GetDownloadedAlbumsAsync_DropsEntriesWhoseFileIsGone()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);

        _writer.DeleteAll();

        Assert.Empty(await manager.GetDownloadedAlbumsAsync());
        Assert.Empty(await _store.GetAllAsync());
    }

    [Fact]
    public async Task FillMissingMetadataAsync_CompletesEntriesFromOlderVersions()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs[..1]);
        var old = (await _store.GetAsync("subsonic:s-1"))!;
        old.AlbumId = null;
        old.AlbumName = null;
        old.Title = null;

        await manager.FillMissingMetadataAsync(Album, Songs);

        var album = Assert.Single(await manager.GetDownloadedAlbumsAsync());
        Assert.Equal("al-1", album.AlbumId);
        Assert.Equal("Black Rainbow", Assert.Single(album.Tracks).Title);
    }

    [Fact]
    public async Task GetDownloadedAlbumsAsync_OrdersTracksByDiscAndNumber()
    {
        var manager = new DownloadManager(_store, _writer);
        SubsonicSong[] songs =
        [
            new("s-10", "Zebra", null, null, 2, 1, 100, null),
            new("s-11", "Alpha", null, null, 1, 2, 100, null),
            new("s-12", "Mitte", null, null, 10, 1, 100, null),
        ];
        await manager.DownloadAlbumAsync(CreateClient(), Album, songs);

        var album = Assert.Single(await manager.GetDownloadedAlbumsAsync());

        Assert.Equal(["Zebra", "Mitte", "Alpha"], album.Tracks.Select(t => t.Title));
        Assert.Equal(TimeSpan.FromSeconds(100), DownloadManager.ToTrack(album.Tracks[0]).Duration);
    }

    [Fact]
    public async Task DeleteLocalFileAsync_MatchesByMediaId_EvenWithDifferentVolumeName()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs[..1]);
        var stored = (await _store.GetAsync("subsonic:s-1"))!.LocalUri;  // content://media/external/audio/media/1

        await manager.DeleteLocalFileAsync(new Uri(stored.Replace("/external/", "/external_primary/")));

        Assert.Empty(await _store.GetAllAsync());
    }

    [Theory]
    [InlineData("Music/Narrimo/Spiritbox/Tsunami Sea/", true)]
    [InlineData("Music/Bard/Spiritbox/Tsunami Sea/", true)]
    [InlineData("Download/Symfonium/Spiritbox/", false)]
    public void IsBardDownloadFolder_RecognizesOwnFolder(string folder, bool expected) =>
        Assert.Equal(expected, DownloadManager.IsBardDownloadFolder(folder));

    [Fact]
    public async Task DeleteTrackAsync_RemovesFileAndEntry()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);

        await manager.DeleteTrackAsync("subsonic:s-1");

        Assert.False(await manager.IsDownloadedAsync("subsonic:s-1"));
        Assert.True(await manager.IsDownloadedAsync("subsonic:s-2"));
    }

    [Fact]
    public async Task DeleteAlbumAsync_RemovesAllSongsOfThatAlbum()
    {
        var manager = new DownloadManager(_store, _writer);
        var otherAlbum = Album with { Id = "al-2", Name = "Eternal Blue" };
        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);
        await manager.DownloadSongAsync(CreateClient(), otherAlbum, Songs[0] with { Id = "s-3" });

        await manager.DeleteAlbumAsync(Album.Id);

        var remaining = Assert.Single(await manager.GetDownloadedAlbumsAsync());
        Assert.Equal("al-2", remaining.AlbumId);
    }

    [Fact]
    public async Task FilesChanged_IsRaisedOnce_AfterDownloadWroteFiles()
    {
        var manager = new DownloadManager(_store, _writer);
        var raised = 0;
        manager.FilesChanged += (_, _) => raised++;

        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);

        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task FilesChanged_IsNotRaised_WhenEverythingWasAlreadyDownloaded()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);
        var raised = 0;
        manager.FilesChanged += (_, _) => raised++;

        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);

        Assert.Equal(0, raised);
    }

    [Fact]
    public async Task FilesChanged_IsRaisedOnce_AfterDeletingTrackOrAlbum()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);
        var raised = 0;
        manager.FilesChanged += (_, _) => raised++;

        await manager.DeleteTrackAsync("subsonic:s-1");
        Assert.Equal(1, raised);

        // Löscht die Album-ID und beide Ordner-Kennungen, meldet aber nur einmal.
        await manager.DeleteAlbumAsync(Album);
        Assert.Equal(2, raised);
    }

    [Fact]
    public async Task FilesChanged_IsNotRaised_WhenNothingWasDeleted()
    {
        var manager = new DownloadManager(_store, _writer);
        var raised = 0;
        manager.FilesChanged += (_, _) => raised++;

        await manager.DeleteTrackAsync("subsonic:unknown");
        await manager.DeleteAlbumAsync(Album);

        Assert.Equal(0, raised);
    }

    [Fact]
    public async Task AdoptLocalFilesAsync_ShowsUnknownFilesFromBardFolder_GroupedByFolder()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.AdoptLocalFilesAsync(
        [
            FoundFile(101, "Music/Bard/Spiritbox/Tsunami Sea/", "02 - Perfect Soul.flac", "Perfect Soul", 2),
            FoundFile(100, "Music/Bard/Spiritbox/Tsunami Sea/", "01 - Black Rainbow.mp3", "Black Rainbow", 1),
            FoundFile(102, "Music/Other/", "x.mp3", "Nicht von Bard", 1),
        ]);

        var album = Assert.Single(await manager.GetDownloadedAlbumsAsync());

        Assert.Equal("folder:Music/Bard/Spiritbox/Tsunami Sea/", album.AlbumId);
        Assert.Equal("Tsunami Sea", album.Name);
        Assert.Equal("Spiritbox", album.Artist);
        Assert.Equal(["Black Rainbow", "Perfect Soul"], album.Tracks.Select(t => t.Title));
        Assert.Equal(2000, album.SizeBytes);
    }

    [Fact]
    public async Task AdoptLocalFilesAsync_SkipsFilesThatAreAlreadyKnown()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs[..1]);  // media/1

        await manager.AdoptLocalFilesAsync([FoundFile(1, "Music/Bard/Spiritbox/Tsunami Sea/", "01 - Black Rainbow.mp3", "Black Rainbow", 1)]);

        var album = Assert.Single(await manager.GetDownloadedAlbumsAsync());
        Assert.Equal("al-1", album.AlbumId);
        Assert.Single(album.Tracks);
    }

    [Fact]
    public async Task DownloadAlbumAsync_ReusesFoundFile_InsteadOfDownloadingAgain()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.AdoptLocalFilesAsync([FoundFile(100, "Music/Bard/Spiritbox/Tsunami Sea/", "01 - Black Rainbow.mp3", "Black Rainbow", 1)]);

        await manager.DownloadAlbumAsync(CreateClient(), Album, Songs);

        var request = Assert.Single(_http.Requests);
        Assert.Contains("id=s-2", request.Query);
        var album = Assert.Single(await manager.GetDownloadedAlbumsAsync());
        Assert.Equal("al-1", album.AlbumId);
        Assert.Equal(["subsonic:s-1", "subsonic:s-2"], album.Tracks.Select(t => t.TrackId));
        Assert.EndsWith("/100", album.Tracks[0].LocalUri);
    }

    [Fact]
    public async Task FillMissingMetadataAsync_LinksFoundFilesToTheirSongs()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.AdoptLocalFilesAsync([FoundFile(100, "Music/Bard/Spiritbox/Tsunami Sea/", "01 - Black Rainbow.mp3", "Black Rainbow", 1)]);

        await manager.FillMissingMetadataAsync(Album, Songs);

        Assert.True(await manager.IsDownloadedAsync("subsonic:s-1"));
        Assert.False(await manager.IsDownloadedAsync("subsonic:s-2"));
        Assert.Equal("al-1", Assert.Single(await manager.GetDownloadedAlbumsAsync()).AlbumId);
    }

    [Theory]
    [InlineData(DownloadManager.RootFolder)]
    [InlineData(DownloadManager.LegacyRootFolder)]
    public async Task RelinkFoundFilesAsync_FindsAlbumOnServerByFolder(string root)
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.AdoptLocalFilesAsync(
        [
            FoundFile(100, $"{root}Spiritbox/Tsunami Sea/", "01 - Black Rainbow.mp3", "Black Rainbow", 1),
            FoundFile(101, $"{root}Spiritbox/Tsunami Sea/", "02 - Perfect Soul.flac", "Perfect Soul", 2),
            FoundFile(102, $"{root}Unbekannt/Irgendwas/", "01 - Nicht auf dem Server.mp3", "Nicht auf dem Server", 1),
        ]);
        var http = new StubHttpHandler(request => StubHttpHandler.Json(request.RequestUri!.AbsolutePath switch
        {
            "/rest/getArtists" => """
                {"subsonic-response":{"status":"ok","artists":{"index":[
                  {"name":"S","artist":[{"id":"ar-1","name":"Spiritbox","albumCount":2},{"id":"ar-2","name":"Sleep Token","albumCount":1}]}]}}}
                """,
            "/rest/getArtist" => """
                {"subsonic-response":{"status":"ok","artist":{"album":[
                  {"id":"al-0","name":"Eternal Blue","artist":"Spiritbox","songCount":12,"duration":2700},
                  {"id":"al-1","name":"Tsunami Sea","artist":"Spiritbox","songCount":2,"duration":400}]}}}
                """,
            "/rest/getAlbum" => """
                {"subsonic-response":{"status":"ok","album":{"song":[
                  {"id":"s-1","title":"Black Rainbow","track":1,"discNumber":1,"suffix":"mp3"},
                  {"id":"s-2","title":"Perfect Soul","track":2,"discNumber":1,"suffix":"flac"}]}}}
                """,
            _ => throw new InvalidOperationException(request.RequestUri.ToString()),
        }));
        var client = new SubsonicClient(new HttpClient(http), new SubsonicCredentials(new Uri("https://music.example.com/"), "u", "p"));

        Assert.Equal(2, await manager.RelinkFoundFilesAsync(client));

        Assert.True(await manager.IsDownloadedAsync("subsonic:s-1"));
        Assert.True(await manager.IsDownloadedAsync("subsonic:s-2"));
        Assert.Single(await _store.GetAllAsync(), t => t.TrackId.StartsWith(DownloadManager.FoundFilePrefix));
        // Nur der Künstler, dessen Ordner gesucht wird, und nur das passende Album.
        Assert.Contains(http.Requests, r => r.AbsolutePath == "/rest/getArtist" && r.Query.Contains("id=ar-1"));
        Assert.DoesNotContain(http.Requests, r => r.Query.Contains("id=ar-2"));
        Assert.Single(http.Requests, r => r.AbsolutePath == "/rest/getAlbum");
        Assert.Equal(0, await manager.RelinkFoundFilesAsync(client));
    }

    [Fact]
    public async Task DownloadedCount_IncludesFoundFilesInAlbumFolder()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.AdoptLocalFilesAsync([FoundFile(100, "Music/Bard/Spiritbox/Tsunami Sea/", "01 - Black Rainbow.mp3", "Black Rainbow", 1)]);
        await manager.DownloadSongAsync(CreateClient(), Album, Songs[1]);

        var downloaded = await manager.GetDownloadedAlbumsAsync();

        Assert.Equal(2, DownloadManager.DownloadedCount(downloaded, Album));
        Assert.Equal(0, DownloadManager.DownloadedCount(downloaded, Album with { Id = "al-2", Name = "Eternal Blue" }));
    }

    [Fact]
    public async Task DeleteAlbumAsync_AlsoRemovesFoundFilesInAlbumFolder()
    {
        var manager = new DownloadManager(_store, _writer);
        await manager.AdoptLocalFilesAsync([FoundFile(100, "Music/Bard/Spiritbox/Tsunami Sea/", "01 - Black Rainbow.mp3", "Black Rainbow", 1)]);
        await manager.DownloadSongAsync(CreateClient(), Album, Songs[1]);

        await manager.DeleteAlbumAsync(Album);

        Assert.Empty(await manager.GetDownloadedAlbumsAsync());
    }

    private Track FoundFile(int mediaId, string folder, string fileName, string title, int trackNumber) =>
        new($"local:{folder}{fileName}", title, "Spiritbox", "Tsunami Sea", TimeSpan.FromMinutes(3), _writer.AddExisting(mediaId), TrackSource.Local,
            Folder: folder, TrackNumber: trackNumber, SizeBytes: 1000);

    [Theory]
    [InlineData("AC/DC", "AC_DC")]
    [InlineData("What?", "What_")]
    [InlineData("Album...", "Album")]
    public void SanitizeFileName_ReplacesInvalidCharacters(string name, string expected) =>
        Assert.Equal(expected, DownloadManager.SanitizeFileName(name));

    [Fact]
    public async Task DownloadAlbumAsync_EmbedsCoverFromServer_OncePerAlbum()
    {
        var http = new StubHttpHandler(request => request.RequestUri!.AbsolutePath.EndsWith("getCoverArt")
            ? StubHttpHandler.Content(Jpeg, "image/jpeg")
            : StubHttpHandler.Content(Mp3(), "audio/mpeg"));
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(http), Album with { CoverArt = "co-1" }, [Songs[0], Songs[0] with { Id = "s-3", Title = "Fata Morgana", Track = 3 }]);

        Assert.All(_writer.Contents.Values, bytes => Assert.True(CoverEmbedder.HasCover(new MemoryStream(bytes))));
        Assert.Single(http.Requests, r => r.AbsolutePath.EndsWith("getCoverArt"));
    }

    [Fact]
    public async Task DownloadAlbumAsync_KeepsFile_WhenCoverCannotBeEmbedded()
    {
        var http = new StubHttpHandler(request => request.RequestUri!.AbsolutePath.EndsWith("getCoverArt")
            ? StubHttpHandler.Json("""{"subsonic-response":{"status":"failed","error":{"code":70,"message":"not found"}}}""")
            : StubHttpHandler.Content([1, 2, 3], "audio/mpeg"));
        var manager = new DownloadManager(_store, _writer);

        var result = await manager.DownloadAlbumAsync(CreateClient(http), Album with { CoverArt = "co-1" }, Songs[..1]);

        Assert.IsType<DownloadCompleted>(result.Value);
        Assert.Equal([1, 2, 3], Assert.Single(_writer.Contents.Values));
    }

    [Fact]
    public async Task EmbedMissingCoversAsync_AddsCoverToOlderDownloads()
    {
        var http = new StubHttpHandler(request => request.RequestUri!.AbsolutePath switch
        {
            var path when path.EndsWith("getCoverArt") => StubHttpHandler.Content(Jpeg, "image/jpeg"),
            var path when path.EndsWith("getAlbum") => StubHttpHandler.Json(
                """{"subsonic-response":{"status":"ok","album":{"song":[{"id":"s-1","title":"Black Rainbow","track":1,"coverArt":"co-1","suffix":"mp3"}]}}}"""),
            _ => StubHttpHandler.Content(Mp3(), "audio/mpeg"),
        });
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(http), Album, Songs[..1]);
        Assert.False(CoverEmbedder.HasCover(new MemoryStream(_writer.Contents.Values.Single())));

        Assert.Equal(new CoverRepairResult(1, 0), await manager.EmbedMissingCoversAsync(CreateClient(http)));
        Assert.True(CoverEmbedder.HasCover(new MemoryStream(_writer.Contents.Values.Single())));
        Assert.Equal(new CoverRepairResult(0, 0), await manager.EmbedMissingCoversAsync(CreateClient(http)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmbedMissingCoversAsync_AsksOnce_ForFilesItMayNotChange(bool granted)
    {
        var http = new StubHttpHandler(request => request.RequestUri!.AbsolutePath switch
        {
            var path when path.EndsWith("getCoverArt") => StubHttpHandler.Content(Jpeg, "image/jpeg"),
            var path when path.EndsWith("getAlbum") => StubHttpHandler.Json(
                """{"subsonic-response":{"status":"ok","album":{"song":[{"id":"s-1","title":"A","coverArt":"co-1"},{"id":"s-2","title":"B","coverArt":"co-1"}]}}}"""),
            _ => StubHttpHandler.Content(Mp3(), "audio/mpeg"),
        });
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(http), Album, Songs);
        var (first, second) = (_writer.Contents.Keys.First(), _writer.Contents.Keys.Last());

        // Die erste Datei hat schon ein Cover; für sie darf nicht gefragt werden.
        await using (var audio = _writer.OpenReadWrite(first))
        {
            CoverEmbedder.Embed(audio, new CoverImage(Jpeg, "image/jpeg"));
        }

        _writer.ReadOnly.UnionWith([first, second]);
        _writer.GrantWriteAccess = granted;

        var result = await manager.EmbedMissingCoversAsync(CreateClient(http));

        Assert.Equal([second], Assert.Single(_writer.AccessRequests));
        Assert.Equal(granted ? new CoverRepairResult(1, 0) : new CoverRepairResult(0, 1), result);
        Assert.Equal(granted, CoverEmbedder.HasCover(new MemoryStream(_writer.Contents[second])));
    }

    [Fact]
    public async Task EmbedMissingCoversAsync_UsesAlbumCover_WhenServerNoLongerKnowsTheSong()
    {
        var http = new StubHttpHandler(request => request.RequestUri!.AbsolutePath switch
        {
            var path when path.EndsWith("getCoverArt") => StubHttpHandler.Content(Jpeg, "image/jpeg"),
            var path when path.EndsWith("getAlbum") => StubHttpHandler.Json(
                """{"subsonic-response":{"status":"ok","album":{"song":[{"id":"s-neu","title":"Black Rainbow","coverArt":"co-1"}]}}}"""),
            _ => StubHttpHandler.Content(Mp3(), "audio/mpeg"),
        });
        var manager = new DownloadManager(_store, _writer);
        await manager.DownloadAlbumAsync(CreateClient(http), Album, Songs[..1]);

        Assert.Equal(new CoverRepairResult(1, 0), await manager.EmbedMissingCoversAsync(CreateClient(http)));
    }

    [Fact]
    public async Task DownloadAlbumAsync_DetectsFormatFromContent_NotFromSuffix()
    {
        var http = new StubHttpHandler(request => request.RequestUri!.AbsolutePath.EndsWith("getCoverArt")
            ? StubHttpHandler.Content(Jpeg, "image/jpeg")
            : StubHttpHandler.Content(Mp3(), "audio/mpeg"));
        var manager = new DownloadManager(_store, _writer);

        // Der Server meldet "flac", liefert aber MP3.
        await manager.DownloadAlbumAsync(CreateClient(http), Album with { CoverArt = "co-1" }, Songs[1..]);

        Assert.True(CoverEmbedder.HasCover(new MemoryStream(_writer.Contents.Values.Single())));
    }

    [Fact]
    public async Task WebpCover_IsConvertedToJpeg_AndReplacedOnRepair()
    {
        byte[] webp = [.. "RIFF\0\0\0\0WEBPVP8 "u8];
        var http = new StubHttpHandler(request => request.RequestUri!.AbsolutePath switch
        {
            var path when path.EndsWith("getCoverArt") => StubHttpHandler.Content(webp, "image/webp"),
            var path when path.EndsWith("getAlbum") => StubHttpHandler.Json(
                """{"subsonic-response":{"status":"ok","album":{"song":[{"id":"s-1","title":"Black Rainbow","coverArt":"co-1"}]}}}"""),
            _ => StubHttpHandler.Content(Mp3(), "audio/mpeg"),
        });

        // Ohne Umwandler wird WebP gar nicht erst eingebettet …
        await new DownloadManager(_store, _writer).DownloadAlbumAsync(CreateClient(http), Album with { CoverArt = "co-1" }, Songs[..1]);
        Assert.False(CoverEmbedder.HasCover(new MemoryStream(_writer.Contents.Values.Single())));

        // … mit Umwandler beim Nachtragen schon.
        var manager = new DownloadManager(_store, _writer, images: new FakeImageConverter());
        Assert.Equal(new CoverRepairResult(1, 0), await manager.EmbedMissingCoversAsync(CreateClient(http)));
        Assert.True(CoverEmbedder.HasCover(new MemoryStream(_writer.Contents.Values.Single())));
    }

    [Fact]
    public void HasCover_IgnoresPicturesPlayersCannotShow()
    {
        var audio = new MemoryStream();
        audio.Write(Mp3());
        CoverEmbedder.Embed(audio, new CoverImage([.. "RIFF\0\0\0\0WEBP"u8], "image/webp"));

        Assert.False(CoverEmbedder.HasCover(audio));
        Assert.True(CoverEmbedder.Embed(audio, new CoverImage(Jpeg, "image/jpeg")));
        Assert.True(CoverEmbedder.HasCover(audio));
    }

    [Fact]
    public void Embed_LeavesM4aWithLeadingId3TagAlone()
    {
        // ID3-Tag (10 Byte Kopf, Größe 0) und danach eine M4A-Datei: darf nicht als MP3 bearbeitet werden.
        byte[] original = [.. "ID3\u0003\0\0\0\0\0\0"u8, 0, 0, 0, 0x1C, .. "ftypM4A "u8, .. new byte[100]];
        var audio = new MemoryStream();
        audio.Write(original);

        Assert.Throws<TagLib.UnsupportedFormatException>(() => CoverEmbedder.Embed(audio, new CoverImage(Jpeg, "image/jpeg")));
        Assert.Equal(original, audio.ToArray());
    }

    /// <summary>
    /// Kleinstes JPEG-Gerüst; TagLib prüft den Inhalt nicht.
    /// </summary>
    internal static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 0xFF, 0xD9];

    /// <summary>
    /// Ein paar stumme MPEG-1-Layer-3-Frames (128 kbit/s, 44,1 kHz), damit TagLib die Datei als MP3 erkennt.
    /// </summary>
    internal static byte[] Mp3()
    {
        const int frameLength = 417;
        var bytes = new byte[frameLength * 10];
        for (var i = 0; i < bytes.Length; i += frameLength)
        {
            bytes[i] = 0xFF;
            bytes[i + 1] = 0xFB;
            bytes[i + 2] = 0x90;
            bytes[i + 3] = 0x64;
        }

        return bytes;
    }

    private SubsonicClient CreateClient() => CreateClient(_http);

    private static SubsonicClient CreateClient(StubHttpHandler http) =>
        new(new HttpClient(http), new SubsonicCredentials(new Uri("https://music.example.com"), "user", "sesame"));

    internal sealed class FakeWriter : IMediaFileWriter
    {
        private readonly HashSet<Uri> _existing = [];

        public List<(string Folder, string FileName, string MimeType)> Saved { get; } = [];

        public Dictionary<Uri, byte[]> Contents { get; } = [];

        public Action<string, CancellationToken>? OnSave { get; set; }

        public Func<string, Task>? OnSaveAsync { get; set; }

        public async Task<Uri> SaveAsync(Stream content, string folder, string fileName, string mimeType, CancellationToken cancellationToken = default)
        {
            OnSave?.Invoke(fileName, cancellationToken);
            if (OnSaveAsync is not null)
            {
                await OnSaveAsync(fileName);
            }

            var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            Saved.Add((folder, fileName, mimeType));
            var uri = new Uri($"content://media/external/audio/media/{Saved.Count}");
            _existing.Add(uri);
            Contents[uri] = buffer.ToArray();
            return uri;
        }

        /// <summary>
        /// Dateien, die die App nicht ändern darf (z. B. aus einer früheren Installation).
        /// </summary>
        public HashSet<Uri> ReadOnly { get; } = [];

        /// <summary>
        /// Antwort auf die Schreib-Abfrage; die angefragten Dateien landen in <see cref="AccessRequests"/>.
        /// </summary>
        public bool GrantWriteAccess { get; set; }

        public List<IReadOnlyList<Uri>> AccessRequests { get; } = [];

        public Stream OpenRead(Uri uri) => new MemoryStream(Contents[uri], writable: false);

        public Stream OpenReadWrite(Uri uri) => ReadOnly.Contains(uri)
            ? throw new UnauthorizedAccessException()
            : new WriteBackStream(Contents[uri], bytes => Contents[uri] = bytes);

        public Task<bool> RequestWriteAccessAsync(IReadOnlyList<Uri> uris)
        {
            AccessRequests.Add(uris);
            if (GrantWriteAccess)
            {
                ReadOnly.ExceptWith(uris);
            }

            return Task.FromResult(GrantWriteAccess);
        }

        public bool Exists(Uri uri) => _existing.Contains(uri);

        public Task DeleteAsync(Uri uri)
        {
            _existing.Remove(uri);
            return Task.CompletedTask;
        }

        public void DeleteAll() => _existing.Clear();

        /// <summary>
        /// Eine Datei, die schon vorher auf dem Gerät lag (z. B. aus einer früheren Installation).
        /// </summary>
        public Uri AddExisting(int mediaId)
        {
            var uri = new Uri($"content://media/external/audio/media/{mediaId}");
            _existing.Add(uri);
            return uri;
        }
    }

    /// <summary>
    /// Speichert den geänderten Inhalt beim Schließen zurück, wie eine echte Datei.
    /// </summary>
    private sealed class WriteBackStream : MemoryStream
    {
        private readonly Action<byte[]> _save;

        public WriteBackStream(byte[] initial, Action<byte[]> save)
        {
            _save = save;
            Write(initial);
            Position = 0;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _save(ToArray());
            }

            base.Dispose(disposing);
        }
    }

    private sealed class FakeImageConverter : IImageConverter
    {
        public byte[]? ToJpeg(byte[] image) => Jpeg;
    }

    internal sealed class InMemoryDownloadStore : IDownloadStore
    {
        private readonly Dictionary<string, DownloadedTrack> _items = [];

        public Task<DownloadedTrack?> GetAsync(string trackId) => Task.FromResult(_items.GetValueOrDefault(trackId));

        public Task<IReadOnlyList<DownloadedTrack>> GetAllAsync() => Task.FromResult<IReadOnlyList<DownloadedTrack>>(_items.Values.ToList());

        public Task SaveAsync(DownloadedTrack track)
        {
            _items[track.TrackId] = track;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string trackId)
        {
            _items.Remove(trackId);
            return Task.CompletedTask;
        }
    }
}

public class DownloadStatusTests
{
    [Fact]
    public void Fraction_UsesBytes_WhenSizesAreKnown()
    {
        var status = new DownloadStatus("al-1", "Tsunami Sea", 3, 12, new DownloadRunning(), BytesDone: 50, BytesTotal: 200);

        Assert.Equal(0.25, status.Fraction);
    }

    [Fact]
    public void Fraction_FallsBackToTracks_WithoutSizes()
    {
        var status = new DownloadStatus("al-1", "Tsunami Sea", 3, 12, new DownloadRunning());

        Assert.Equal(0.25, status.Fraction);
    }
}
