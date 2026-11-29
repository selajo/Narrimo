using Bard.Core.History;
using Bard.Core.Models;

namespace Bard.Core.Tests;

public class YearInReviewTests
{
    [Fact]
    public void Create_RanksByPlays_ThenByListeningTime()
    {
        var review = YearInReview.Create(2026,
        [
            Play("Ghost", "Holy Wars", minutes: 3),
            Play("Ghost", "Holy Wars", minutes: 3),
            Play("Spiritbox", "Circle With Me", minutes: 4),
            Play("Spiritbox", "Circle With Me", minutes: 4),
            Play("Spiritbox", "Holy Roller", minutes: 4),
        ]);

        Assert.Equal(["Circle With Me", "Holy Wars", "Holy Roller"], review.TopTracks.Select(t => t.Name));
        Assert.Equal("Spiritbox", review.TopTracks[0].Subtitle);
        Assert.Equal(["Spiritbox", "Ghost"], review.TopArtists.Select(a => a.Name));
        Assert.Equal(3, review.TopArtists[0].Plays);
        Assert.Equal(5, review.Plays);
        Assert.Equal(TimeSpan.FromMinutes(18), review.Listened);
        Assert.Equal(3, review.DistinctTracks);
        Assert.Equal(2, review.DistinctArtists);
    }

    [Fact]
    public void Create_CountsSameSongFromDifferentSourcesTogether()
    {
        var review = YearInReview.Create(2026,
        [
            Play("Spiritbox", "Circle With Me", trackId: "local:Music/a.flac"),
            Play("spiritbox ", "Circle with me", trackId: "subsonic:42"),
        ]);

        var top = Assert.Single(review.TopTracks);
        Assert.Equal(2, top.Plays);
    }

    [Fact]
    public void Create_GroupsAlbumsByAlbumArtist()
    {
        var review = YearInReview.Create(2026,
        [
            Play("Artist A", "One", album: "Compilation", albumArtist: "Various Artists"),
            Play("Artist B", "Two", album: "Compilation", albumArtist: "Various Artists"),
            Play("Artist C", "Three", album: "Solo"),
        ]);

        Assert.Equal(["Compilation", "Solo"], review.TopAlbums.Select(a => a.Name));
        Assert.Equal("Various Artists", review.TopAlbums[0].Subtitle);
        Assert.Equal("Artist C", review.TopAlbums[1].Subtitle);
    }

    [Fact]
    public void Create_SplitsMultipleGenres_AndSkipsMissingOnes()
    {
        var review = YearInReview.Create(2026,
        [
            Play("A", "1", genre: "Metal; Rock"),
            Play("A", "2", genre: "Metal"),
            Play("A", "3", genre: "metal"),
            Play("A", "4", genre: "R&B/Soul", minutes: 5),
            Play("A", "5"),
        ]);

        Assert.Equal(["Metal", "R&B/Soul", "Rock"], review.TopGenres.Select(g => g.Name));
        Assert.Equal(3, review.TopGenres[0].Plays);
    }

    [Fact]
    public void Create_LimitsListsToTop()
    {
        var plays = Enumerable.Range(1, 10).Select(i => Play($"Artist {i}", $"Song {i}")).ToList();

        var review = YearInReview.Create(2026, plays, top: 3);

        Assert.Equal(3, review.TopTracks.Count);
        Assert.Equal(10, review.DistinctTracks);
    }

    [Fact]
    public void Create_WithoutPlays_IsEmpty()
    {
        var review = YearInReview.Create(2026, []);

        Assert.True(review.IsEmpty);
        Assert.Empty(review.TopTracks);
    }

    [Fact]
    public void Range_UsesLocalCalendarYear()
    {
        var berlin = TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(1), "Test", "Test");

        var (from, to) = YearInReview.Range(2026, berlin);

        Assert.Equal(new DateTime(2025, 12, 31, 23, 0, 0), from);
        Assert.Equal(new DateTime(2026, 12, 31, 23, 0, 0), to);
    }

    [Fact]
    public void Create_IgnoresSkippedPlays()
    {
        var skipped = Play("A", "1");
        skipped.Skipped = true;

        var review = YearInReview.Create(2026, [skipped, Play("A", "2")], zone: TimeZoneInfo.Utc);

        Assert.Equal(1, review.Plays);
        Assert.Equal(["2"], review.TopTracks.Select(t => t.Name));
    }

    [Fact]
    public void Create_SumsListeningTimeByMonthDayTimeAndWeekday()
    {
        var review = YearInReview.Create(2026,
        [
            Play("A", "1", minutes: 4, at: new DateTime(2026, 1, 5, 8, 0, 0)),   // Montag, morgens
            Play("A", "2", minutes: 6, at: new DateTime(2026, 3, 8, 23, 30, 0)), // Sonntag, nachts
            Play("A", "3", minutes: 2, at: new DateTime(2026, 3, 9, 19, 0, 0)),  // Montag, abends
        ], zone: TimeZoneInfo.Utc);

        Assert.Equal(12, review.ByMonth.Count);
        Assert.Equal(TimeSpan.FromMinutes(4), review.ByMonth[0]);
        Assert.Equal(TimeSpan.FromMinutes(8), review.ByMonth[2]);
        Assert.Equal(TimeSpan.FromMinutes(6), review.ByDayTime[(int)DayTime.Night]);
        Assert.Equal(TimeSpan.FromMinutes(4), review.ByDayTime[(int)DayTime.Morning]);
        Assert.Equal(TimeSpan.FromMinutes(6), review.ByWeekday[0]);
        Assert.Equal(TimeSpan.FromMinutes(6), review.ByWeekday[6]);
    }

    [Fact]
    public void Create_UsesLocalTimeZone()
    {
        var plusTwo = TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(2), "Test", "Test");

        // 23 Uhr UTC am 31. Mai ist in UTC+2 schon 1 Uhr nachts am 1. Juni.
        var review = YearInReview.Create(2026, [Play("A", "1", at: new DateTime(2026, 5, 31, 23, 0, 0))], zone: plusTwo);

        Assert.Equal(TimeSpan.FromMinutes(3), review.ByMonth[5]);
        Assert.Equal(new DateOnly(2026, 6, 1), review.BestDay?.Date);
        Assert.Equal(TimeSpan.FromMinutes(3), review.ByDayTime[(int)DayTime.Night]);
    }

    [Fact]
    public void Create_FindsBestDayAndLongestStreak()
    {
        var review = YearInReview.Create(2026,
        [
            Play("A", "1", at: new DateTime(2026, 2, 1, 10, 0, 0)),
            Play("A", "1", at: new DateTime(2026, 2, 2, 10, 0, 0)),
            Play("A", "1", at: new DateTime(2026, 2, 3, 10, 0, 0)),
            Play("A", "1", minutes: 20, at: new DateTime(2026, 2, 10, 10, 0, 0)),
            Play("A", "1", at: new DateTime(2026, 2, 11, 10, 0, 0)),
        ], zone: TimeZoneInfo.Utc);

        Assert.Equal(new DateOnly(2026, 2, 10), review.BestDay?.Date);
        Assert.Equal(new Streak(new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 3)), review.LongestStreak);
        Assert.Equal(3, review.LongestStreak?.Days);
    }

    [Fact]
    public void Create_LongestSession_SplitsAtLongerBreaks()
    {
        var start = new DateTime(2026, 4, 1, 20, 0, 0);
        var review = YearInReview.Create(2026,
        [
            Play("A", "1", minutes: 5, at: start),
            Play("A", "2", minutes: 5, at: start.AddMinutes(5)),
            Play("A", "3", minutes: 5, at: start.AddMinutes(15)),  // 5 Minuten Pause: gehört noch dazu
            Play("A", "4", minutes: 12, at: start.AddMinutes(60)), // 40 Minuten Pause: neue Session
        ], zone: TimeZoneInfo.Utc);

        Assert.Equal(new ListeningSession(start, TimeSpan.FromMinutes(15), 3), review.LongestSession);
    }

    [Fact]
    public void Create_PicksTopTrackPerSeason_WithWinterFromJanuaryAndDecember()
    {
        var review = YearInReview.Create(2026,
        [
            Play("A", "Winterlied", at: new DateTime(2026, 1, 10)),
            Play("A", "Winterlied", at: new DateTime(2026, 12, 10)),
            Play("A", "Januar", at: new DateTime(2026, 1, 11)),
            Play("A", "Sommerhit", at: new DateTime(2026, 7, 1)),
        ], zone: TimeZoneInfo.Utc);

        Assert.Equal([Season.Winter, Season.Summer], review.SeasonHits.Select(s => s.Season));
        Assert.Equal("Winterlied", review.SeasonHits[0].Track.Name);
        Assert.Equal("Sommerhit", review.SeasonHits[1].Track.Name);
    }

    [Fact]
    public void Create_Evergreen_IsTrackHeardInMostMonths()
    {
        var plays = new List<PlayRecord>();
        plays.AddRange(Enumerable.Range(0, 10).Select(i => Play("A", "Hype", at: new DateTime(2026, 2, 1).AddHours(i))));
        plays.AddRange(new[] { 1, 4, 7, 10 }.Select(m => Play("B", "Klassiker", at: new DateTime(2026, m, 15))));

        var review = YearInReview.Create(2026, plays, zone: TimeZoneInfo.Utc);

        Assert.Equal("Hype", review.TopTracks[0].Name);
        Assert.Equal("Klassiker", review.Evergreen?.Track.Name);
        Assert.Equal(4, review.Evergreen?.Months);
    }

    [Fact]
    public void Create_WithoutTrackInThreeMonths_HasNoEvergreen()
    {
        var review = YearInReview.Create(2026, [Play("A", "1", at: new DateTime(2026, 1, 1)), Play("A", "1", at: new DateTime(2026, 2, 1))], zone: TimeZoneInfo.Utc);

        Assert.Null(review.Evergreen);
    }

    [Fact]
    public void Create_NewArtists_AreThoseNotHeardInEarlierYears()
    {
        var earlier = new[] { Play("Ghost", "Square Hammer", at: new DateTime(2025, 3, 1)) };

        var review = YearInReview.Create(2026, [Play("ghost", "Mary On A Cross"), Play("Spiritbox", "Holy Roller")], earlier, TimeZoneInfo.Utc);

        Assert.Equal(["Spiritbox"], review.NewArtists?.Select(a => a.Name));
    }

    [Fact]
    public void Create_WithoutEarlierYears_HasNoNewArtists()
    {
        var review = YearInReview.Create(2026, [Play("Spiritbox", "Holy Roller")], zone: TimeZoneInfo.Utc);

        Assert.Null(review.NewArtists);
    }

    [Fact]
    public void Create_SumsListeningTimeBySource()
    {
        var download = Play("A", "2", minutes: 10);
        download.Source = TrackSource.Downloaded;

        var review = YearInReview.Create(2026, [Play("A", "1"), download], zone: TimeZoneInfo.Utc);

        Assert.Equal(
            [KeyValuePair.Create(TrackSource.Downloaded, TimeSpan.FromMinutes(10)), KeyValuePair.Create(TrackSource.Local, TimeSpan.FromMinutes(3))],
            review.BySource);
    }

    [Fact]
    public void TopTracksForPlaylist_RanksAndLimits_IgnoringSkips()
    {
        var skipped = Play("C", "Skipped");
        skipped.Skipped = true;

        var top = YearInReview.TopTracksForPlaylist(
            [Play("A", "Once"), Play("B", "Twice"), Play("B", "Twice"), Play("C", "Thrice"), Play("C", "Thrice"), Play("C", "Thrice"), skipped, skipped],
            count: 2);

        Assert.Equal(["Thrice", "Twice"], top.Select(t => t.Name));
    }

    [Fact]
    public void TopTracksForPlaylist_KeepsEachFileOnlyOnce()
    {
        // Tags nachträglich korrigiert: zwei Einträge in der Bestenliste, aber dieselbe Datei.
        var top = YearInReview.TopTracksForPlaylist(
            [Play("A", "Song", trackId: "local:a.mp3"), Play("A", "Song", trackId: "local:a.mp3"), Play("A", "Song (Remaster)", trackId: "local:a.mp3"), Play("B", "Other")],
            count: 50);

        Assert.Equal(["Song", "Other"], top.Select(t => t.Name));
    }

    [Fact]
    public void PlaylistEntryFromPlay_TreatsDownloadsAsSubsonic()
    {
        var download = Play("A", "Song", trackId: "subsonic:42");
        download.Source = TrackSource.Downloaded;
        download.CoverArtId = "al-7";

        var entry = Playlists.PlaylistEntry.FromPlay(download);

        Assert.Equal("subsonic:42", entry.TrackId);
        Assert.Equal(TrackSource.Subsonic, entry.Source);
        Assert.Equal("al-7", entry.CoverArtId);
    }

    private static int _nextId;

    private static PlayRecord Play(
        string artist, string title, int minutes = 3, string? album = null, string? albumArtist = null, string? genre = null,
        string? trackId = null, DateTime? at = null) => new()
    {
        Id = Interlocked.Increment(ref _nextId),
        TrackId = trackId ?? $"{artist}/{title}",
        Title = title,
        Artist = artist,
        Album = album,
        AlbumArtist = albumArtist,
        Genre = genre,
        PlayedAtUtc = at ?? new DateTime(2026, 5, 1).AddMinutes(_nextId),
        ListenedMs = minutes * 60_000,
    };
}
