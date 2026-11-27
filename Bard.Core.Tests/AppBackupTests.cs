using System.Text;
using Bard.Core.Audiobooks;
using Bard.Core.Backup;
using Bard.Core.History;
using Bard.Core.Models;
using Bard.Core.Playlists;

namespace Bard.Core.Tests;

[Collection(SqliteCollection.Name)]
public sealed class AppBackupTests : IDisposable
{
    private readonly string _sourcePath = Path.Combine(Path.GetTempPath(), $"bard-test-{Guid.NewGuid()}.db");
    private readonly string _targetPath = Path.Combine(Path.GetTempPath(), $"bard-test-{Guid.NewGuid()}.db");

    [Fact]
    public async Task WriteAndRestore_CopiesHistoryPlaylistsAndAudiobookProgress()
    {
        await FillSourceAsync();

        var result = await RoundTripAsync();

        Assert.Equal(new BackupRestoreResult(2, 1, 1), result);
        var plays = await new SqlitePlayHistoryStore(_targetPath).GetBetweenAsync(DateTime.MinValue, DateTime.MaxValue);
        Assert.Equal(["local:a.mp3", "subsonic:1"], plays.OrderBy(p => p.PlayedAtUtc).Select(p => p.TrackId));
        var skipped = plays.Single(p => p.TrackId == "subsonic:1");
        Assert.True(skipped.Skipped);
        Assert.Equal(TrackSource.Subsonic, skipped.Source);
        Assert.Equal(TimeSpan.FromSeconds(5), skipped.Listened);

        var playlists = new SqlitePlaylistStore(_targetPath);
        var summary = Assert.Single(await playlists.GetAllAsync());
        Assert.Equal("Sommer", summary.Playlist.Name);
        Assert.Equal(PlaylistCoverStyle.Generated, summary.Playlist.CoverStyle);
        Assert.Equal(["local:b.mp3", "local:a.mp3"], (await playlists.GetEntriesAsync(summary.Playlist.Id)).Select(e => e.TrackId));

        var progress = await new SqliteAudiobookProgressStore(_targetPath).GetAsync("book-1");
        Assert.Equal("chapter-2", progress!.TrackId);
        Assert.Equal(TimeSpan.FromMinutes(3), progress.Position);
    }

    [Fact]
    public async Task RestoreTwice_AddsNothingTheSecondTime()
    {
        await FillSourceAsync();
        await RoundTripAsync();

        var result = await RoundTripAsync();

        Assert.True(result.IsEmpty);
        Assert.Equal(2, (await new SqlitePlayHistoryStore(_targetPath).GetBetweenAsync(DateTime.MinValue, DateTime.MaxValue)).Count);
        Assert.Single(await new SqlitePlaylistStore(_targetPath).GetAllAsync());
    }

    [Fact]
    public async Task Restore_KeepsNewerAudiobookProgress()
    {
        await FillSourceAsync();
        var target = new SqliteAudiobookProgressStore(_targetPath);
        await target.SaveAsync("book-1", "chapter-5", TimeSpan.FromMinutes(1));

        var result = await RoundTripAsync();

        Assert.Equal(0, result.AudiobookProgress);
        Assert.Equal("chapter-5", (await target.GetAsync("book-1"))!.TrackId);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("""{"name":"something else"}""")]
    public async Task Restore_RejectsForeignFiles(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));

        var outcome = await new AppBackup(_targetPath).RestoreAsync(stream);

        Assert.IsType<NotABackup>(outcome.Value);
    }

    [Fact]
    public async Task Restore_RejectsNewerVersion()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("""{"format":"bard-backup","version":99}"""));

        var outcome = await new AppBackup(_targetPath).RestoreAsync(stream);

        Assert.Equal(99, Assert.IsType<BackupFromNewerVersion>(outcome.Value).Version);
    }

    private async Task FillSourceAsync()
    {
        var history = new SqlitePlayHistoryStore(_sourcePath);
        await history.SaveAsync(new PlayRecord
        {
            TrackId = "local:a.mp3", Title = "A", Artist = "Spiritbox", Year = 2024, Source = TrackSource.Local,
            PlayedAtUtc = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc), ListenedMs = 180_000,
        });
        await history.SaveAsync(new PlayRecord
        {
            TrackId = "subsonic:1", Title = "B", Source = TrackSource.Subsonic, Skipped = true, CoverArtId = "al-1",
            PlayedAtUtc = new DateTime(2026, 3, 2, 12, 0, 0, DateTimeKind.Utc), ListenedMs = 5_000,
        });

        var playlists = new SqlitePlaylistStore(_sourcePath);
        var playlist = await playlists.CreateAsync("Sommer");
        await playlists.SetCoverAsync(playlist.Id, PlaylistCoverStyle.Generated, 2);
        await playlists.AddAsync(playlist.Id, [PlaylistStoreTests.Entry("local:a.mp3"), PlaylistStoreTests.Entry("local:b.mp3")]);
        var entries = await playlists.GetEntriesAsync(playlist.Id);
        await playlists.ReorderAsync(playlist.Id, [entries[1].Id, entries[0].Id]);

        await new SqliteAudiobookProgressStore(_sourcePath).SaveAsync("book-1", "chapter-2", TimeSpan.FromMinutes(3));
    }

    private async Task<BackupRestoreResult> RoundTripAsync()
    {
        using var stream = new MemoryStream();
        await new AppBackup(_sourcePath).WriteAsync(stream);
        stream.Position = 0;
        return Assert.IsType<BackupRestoreResult>((await new AppBackup(_targetPath).RestoreAsync(stream)).Value);
    }

    public void Dispose()
    {
        SQLite.SQLiteAsyncConnection.ResetPool();
        File.Delete(_sourcePath);
        File.Delete(_targetPath);
    }
}
