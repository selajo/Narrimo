using Bard.Core.Models;

namespace Bard.Core.History;

/// <summary>
/// Ein Platz in einer Bestenliste des Jahresrückblicks.
/// </summary>
/// <param name="Name">Titel, Künstler, Album oder Genre.</param>
/// <param name="Subtitle">Bei Titeln und Alben der Künstler, sonst null.</param>
/// <param name="Sample">Eine der zugehörigen Wiedergaben, z. B. um daraus ein Cover zu laden.</param>
public sealed record RankedEntry(string Name, string? Subtitle, int Plays, TimeSpan Listened, PlayRecord Sample);

public enum DayTime
{
    /// <summary>5–12 Uhr</summary>
    Morning,

    /// <summary>12–17 Uhr</summary>
    Afternoon,

    /// <summary>17–22 Uhr</summary>
    Evening,

    /// <summary>22–5 Uhr</summary>
    Night,
}

public enum Season
{
    Winter,
    Spring,
    Summer,
    Autumn,
}

/// <summary>
/// Der Tag mit der meisten Hörzeit.
/// </summary>
public sealed record DayRecord(DateOnly Date, TimeSpan Listened);

/// <summary>
/// Die meisten Tage am Stück, an denen etwas gehört wurde.
/// </summary>
public sealed record Streak(DateOnly From, DateOnly To)
{
    public int Days => To.DayNumber - From.DayNumber + 1;
}

/// <summary>
/// Am Stück gehört, ohne längere Unterbrechung (siehe <see cref="YearInReview.SessionGap"/>).
/// </summary>
public sealed record ListeningSession(DateTime StartLocal, TimeSpan Listened, int Plays);

/// <summary>
/// Der meistgehörte Titel einer Jahreszeit.
/// </summary>
public sealed record SeasonHit(Season Season, RankedEntry Track);

/// <summary>
/// Der Titel, der in den meisten verschiedenen Monaten lief.
/// </summary>
public sealed record Evergreen(RankedEntry Track, int Months);

/// <summary>
/// Auswertung der Wiedergaben eines Jahres. Bestenlisten sind nach Anzahl der Wiedergaben sortiert,
/// bei Gleichstand nach Hörzeit. Zeiten (Monat, Tageszeit, Tage) gelten in der Zeitzone des Geräts.
/// </summary>
public sealed class YearInReview
{
    /// <summary>
    /// Liegt zwischen zwei Titeln mehr als diese Pause, beginnt eine neue <see cref="ListeningSession"/>.
    /// </summary>
    public static readonly TimeSpan SessionGap = TimeSpan.FromMinutes(10);

    public required int Year { get; init; }

    public required int Plays { get; init; }

    public required TimeSpan Listened { get; init; }

    public required int DistinctTracks { get; init; }

    public required int DistinctArtists { get; init; }

    public required IReadOnlyList<RankedEntry> TopTracks { get; init; }

    public required IReadOnlyList<RankedEntry> TopArtists { get; init; }

    public required IReadOnlyList<RankedEntry> TopAlbums { get; init; }

    public required IReadOnlyList<RankedEntry> TopGenres { get; init; }

    /// <summary>
    /// Hörzeit je Monat, Januar zuerst (immer 12 Einträge).
    /// </summary>
    public required IReadOnlyList<TimeSpan> ByMonth { get; init; }

    /// <summary>
    /// Hörzeit je <see cref="DayTime"/>, in der Reihenfolge der Aufzählung.
    /// </summary>
    public required IReadOnlyList<TimeSpan> ByDayTime { get; init; }

    /// <summary>
    /// Hörzeit je Wochentag, Montag zuerst (immer 7 Einträge).
    /// </summary>
    public required IReadOnlyList<TimeSpan> ByWeekday { get; init; }

    public required DayRecord? BestDay { get; init; }

    public required Streak? LongestStreak { get; init; }

    public required ListeningSession? LongestSession { get; init; }

    /// <summary>
    /// Meistgehörter Titel je Jahreszeit (nur Jahreszeiten, in denen etwas gehört wurde), Winter zuerst.
    /// Winter sind Januar, Februar und Dezember desselben Kalenderjahres.
    /// </summary>
    public required IReadOnlyList<SeasonHit> SeasonHits { get; init; }

    /// <summary>
    /// Nur wenn ein Titel in mindestens drei verschiedenen Monaten lief.
    /// </summary>
    public required Evergreen? Evergreen { get; init; }

    /// <summary>
    /// Künstler, die in diesem Jahr zum ersten Mal gehört wurden; null, wenn es aus früheren Jahren
    /// keine Daten gibt (dann wäre alles "neu").
    /// </summary>
    public required IReadOnlyList<RankedEntry>? NewArtists { get; init; }

    /// <summary>
    /// Hörzeit je Quelle (nur Quellen, die vorkommen), die größte zuerst.
    /// </summary>
    public required IReadOnlyList<KeyValuePair<TrackSource, TimeSpan>> BySource { get; init; }

    public bool IsEmpty => Plays == 0;

    /// <summary>
    /// Zeitraum eines Kalenderjahres in der Zeitzone des Geräts, umgerechnet in UTC (wie die Wiedergaben gespeichert sind).
    /// </summary>
    public static (DateTime FromUtc, DateTime ToUtc) Range(int year, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        return (TimeZoneInfo.ConvertTimeToUtc(new DateTime(year, 1, 1), zone),
                TimeZoneInfo.ConvertTimeToUtc(new DateTime(year + 1, 1, 1), zone));
    }

    /// <param name="records">Wiedergaben des Jahres; übersprungene werden ignoriert.</param>
    /// <param name="earlier">Wiedergaben vor diesem Jahr, für die Neuentdeckungen; null oder leer, wenn es keine gibt.</param>
    public static YearInReview Create(int year, IEnumerable<PlayRecord> records, IEnumerable<PlayRecord>? earlier = null,
        TimeZoneInfo? zone = null, int top = 5)
    {
        zone ??= TimeZoneInfo.Local;
        var plays = records.Where(r => !r.Skipped).OrderBy(r => r.PlayedAtUtc).ToList();
        var local = plays.Select(r => (Record: r, At: ToLocal(r.PlayedAtUtc, zone))).ToList();
        var tracks = RankTracks(plays);

        return new YearInReview
        {
            Year = year,
            Plays = plays.Count,
            Listened = Sum(plays),
            DistinctTracks = tracks.Count,
            DistinctArtists = plays.Select(r => Key(r.Artist)).Where(a => a != "").Distinct().Count(),
            TopTracks = tracks.Take(top).ToList(),
            TopArtists = RankArtists(plays).Take(top).ToList(),
            TopAlbums = Rank(plays.Where(r => !string.IsNullOrWhiteSpace(r.Album)), r => $"{Key(AlbumArtist(r))}\n{Key(r.Album)}", r => r.Album!, AlbumArtist).Take(top).ToList(),
            TopGenres = RankGenres(plays).Take(top).ToList(),
            ByMonth = Enumerable.Range(1, 12).Select(m => Sum(local.Where(p => p.At.Month == m).Select(p => p.Record))).ToList(),
            ByDayTime = Enum.GetValues<DayTime>().Select(t => Sum(local.Where(p => DayTimeOf(p.At) == t).Select(p => p.Record))).ToList(),
            ByWeekday = Enumerable.Range(0, 7).Select(d => Sum(local.Where(p => ((int)p.At.DayOfWeek + 6) % 7 == d).Select(p => p.Record))).ToList(),
            BestDay = local.GroupBy(p => DateOnly.FromDateTime(p.At))
                .Select(g => new DayRecord(g.Key, Sum(g.Select(p => p.Record))))
                .OrderByDescending(d => d.Listened).ThenBy(d => d.Date)
                .FirstOrDefault(),
            LongestStreak = FindLongestStreak(local.Select(p => DateOnly.FromDateTime(p.At))),
            LongestSession = FindLongestSession(local),
            SeasonHits = Enum.GetValues<Season>()
                .Select(s => (Season: s, Tracks: RankTracks(local.Where(p => SeasonOf(p.At) == s).Select(p => p.Record))))
                .Where(s => s.Tracks.Count > 0)
                .Select(s => new SeasonHit(s.Season, s.Tracks[0]))
                .ToList(),
            Evergreen = FindEvergreen(local),
            NewArtists = FindNewArtists(plays, earlier, top),
            BySource = plays.GroupBy(r => r.Source)
                .Select(g => KeyValuePair.Create(g.Key, Sum(g)))
                .OrderByDescending(s => s.Value)
                .ToList(),
        };
    }

    /// <summary>
    /// Die meistgehörten Titel als Vorlage für eine Playlist, sortiert wie <see cref="TopTracks"/>.
    /// Jeder Eintrag zeigt über <see cref="RankedEntry.Sample"/> auf die zuletzt gehörte Fassung; zeigen zwei Einträge
    /// auf dieselbe Datei (z. B. nach geänderten Tags), bleibt nur der höher platzierte.
    /// </summary>
    public static IReadOnlyList<RankedEntry> TopTracksForPlaylist(IEnumerable<PlayRecord> records, int count) =>
        RankTracks(records.Where(r => !r.Skipped && r.TrackId != ""))
            .DistinctBy(e => e.Sample.TrackId, StringComparer.Ordinal)
            .Take(count)
            .ToList();

    public static DayTime DayTimeOf(DateTime local) => local.Hour switch
    {
        >= 5 and < 12 => DayTime.Morning,
        >= 12 and < 17 => DayTime.Afternoon,
        >= 17 and < 22 => DayTime.Evening,
        _ => DayTime.Night,
    };

    public static Season SeasonOf(DateTime local) => local.Month switch
    {
        >= 3 and <= 5 => Season.Spring,
        >= 6 and <= 8 => Season.Summer,
        >= 9 and <= 11 => Season.Autumn,
        _ => Season.Winter,
    };

    // sqlite-net liefert Zeiten ohne Kind zurück; gespeichert wird immer UTC.
    private static DateTime ToLocal(DateTime utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);

    private static TimeSpan Sum(IEnumerable<PlayRecord> plays) => TimeSpan.FromMilliseconds(plays.Sum(r => r.ListenedMs));

    private static Streak? FindLongestStreak(IEnumerable<DateOnly> dates)
    {
        Streak? best = null;
        Streak? current = null;
        foreach (var date in dates.Distinct().Order())
        {
            current = current is not null && date.DayNumber == current.To.DayNumber + 1
                ? current with { To = date }
                : new Streak(date, date);
            if (best is null || current.Days > best.Days)
            {
                best = current;
            }
        }

        return best;
    }

    /// <summary>
    /// Ende eines Titels geschätzt als Beginn + Hörzeit; Pausen innerhalb eines Titels verlängern also die Lücke zum nächsten.
    /// </summary>
    private static ListeningSession? FindLongestSession(List<(PlayRecord Record, DateTime At)> plays)
    {
        ListeningSession? best = null;
        ListeningSession? current = null;
        DateTime lastEnd = default;
        foreach (var (record, at) in plays)
        {
            current = current is not null && at - lastEnd <= SessionGap
                ? current with { Listened = current.Listened + record.Listened, Plays = current.Plays + 1 }
                : new ListeningSession(at, record.Listened, 1);
            lastEnd = at + record.Listened;
            if (best is null || current.Listened > best.Listened)
            {
                best = current;
            }
        }

        return best;
    }

    private static Evergreen? FindEvergreen(List<(PlayRecord Record, DateTime At)> plays) =>
        plays.GroupBy(p => TrackKey(p.Record))
            .Select(g => (Months: g.Select(p => p.At.Month).Distinct().Count(), Track: RankTracks(g.Select(p => p.Record))[0]))
            .Where(x => x.Months >= 3)
            .OrderByDescending(x => x.Months)
            .ThenByDescending(x => x.Track.Plays)
            .ThenByDescending(x => x.Track.Listened)
            .Select(x => new Evergreen(x.Track, x.Months))
            .FirstOrDefault();

    private static List<RankedEntry>? FindNewArtists(List<PlayRecord> plays, IEnumerable<PlayRecord>? earlier, int top)
    {
        var known = (earlier ?? []).Where(r => !r.Skipped).Select(r => Key(r.Artist)).ToHashSet();
        if (known.Count == 0)
        {
            return null;
        }

        return RankArtists(plays.Where(r => !known.Contains(Key(r.Artist)))).Take(top).ToList();
    }

    private static string? AlbumArtist(PlayRecord record) =>
        string.IsNullOrWhiteSpace(record.AlbumArtist) ? record.Artist : record.AlbumArtist;

    /// <summary>
    /// Derselbe Titel kann lokal, als Stream und als Download gehört werden (jeweils mit anderer ID) –
    /// deshalb wird über Namen gruppiert, ohne auf Groß-/Kleinschreibung und Leerzeichen zu achten.
    /// </summary>
    private static string Key(string? value) => value?.Trim().ToUpperInvariant() ?? "";

    private static string TrackKey(PlayRecord record) => $"{Key(record.Artist)}\n{Key(record.Title)}";

    private static List<RankedEntry> RankTracks(IEnumerable<PlayRecord> plays) =>
        Rank(plays, TrackKey, r => r.Title, r => r.Artist);

    private static List<RankedEntry> RankArtists(IEnumerable<PlayRecord> plays) =>
        Rank(plays.Where(r => !string.IsNullOrWhiteSpace(r.Artist)), r => Key(r.Artist), r => r.Artist!, _ => null);

    private static List<RankedEntry> Rank(
        IEnumerable<PlayRecord> plays, Func<PlayRecord, string> key, Func<PlayRecord, string> name, Func<PlayRecord, string?> subtitle) =>
        Order(plays.GroupBy(key).Select(g =>
        {
            // Angezeigt wird die häufigste Schreibweise, bei Gleichstand die zuletzt gehörte.
            var sample = g.GroupBy(r => name(r).Trim())
                .OrderByDescending(s => s.Count())
                .ThenByDescending(s => s.Max(r => r.PlayedAtUtc))
                .First()
                .MaxBy(r => r.PlayedAtUtc)!;
            return new RankedEntry(name(sample).Trim(), subtitle(sample)?.Trim(), g.Count(), Sum(g), sample);
        }));

    /// <summary>
    /// Ein Titel kann mehrere Genres haben (mit ";" getrennt, in ID3v2.4 mit Nullzeichen) – er zählt dann für jedes.
    /// "/" trennt bewusst nicht, weil es in Genres wie "R&amp;B/Soul" zum Namen gehört.
    /// </summary>
    private static List<RankedEntry> RankGenres(IEnumerable<PlayRecord> plays) =>
        Rank(
            plays.SelectMany(r => (r.Genre ?? "")
                .Split([';', '\0'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(g => (Genre: g, Record: r)))
                .Select(x => new PlayRecord
                {
                    Id = x.Record.Id,
                    Title = x.Record.Title,
                    Genre = x.Genre,
                    PlayedAtUtc = x.Record.PlayedAtUtc,
                    ListenedMs = x.Record.ListenedMs,
                }),
            r => Key(r.Genre),
            r => r.Genre!,
            _ => null);

    private static List<RankedEntry> Order(IEnumerable<RankedEntry> entries) =>
        entries
            .OrderByDescending(e => e.Plays)
            .ThenByDescending(e => e.Listened)
            .ThenBy(e => e.Name, NaturalStringComparer.Instance)
            .ToList();
}
