using System.Collections.ObjectModel;
using System.Globalization;
using Bard.App.Services;
using Bard.Core.History;
using Bard.Core.Library;
using Bard.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein Jahr im Umschalter oben auf der Rückblick-Seite.
/// </summary>
public partial class YearOption(int year, Func<YearOption, Task> select) : ObservableObject
{
	public int Year { get; } = year;

	[ObservableProperty]
	public partial bool IsSelected { get; set; }

	[RelayCommand]
	private Task SelectAsync() => select(this);
}

/// <summary>
/// Ein Eintrag mit Cover: Platz in einer Bestenliste, Hit einer Jahreszeit oder der Dauerbrenner.
/// </summary>
public partial class ReviewEntryItem(string rank, RankedEntry entry, string icon, bool isRound, string? caption = null) : ObservableObject
{
	public RankedEntry Entry { get; } = entry;

	public string Rank { get; } = rank;

	public bool IsFirst { get; } = rank == "1";

	public bool HasRank { get; } = rank != "";

	/// <summary>
	/// Kleine Zeile über dem Namen, z. B. "Sommer".
	/// </summary>
	public string? Caption { get; } = caption;

	public bool HasCaption => !string.IsNullOrEmpty(Caption);

	public string Name => Entry.Name;

	public string? Subtitle => Entry.Subtitle;

	public bool HasSubtitle => !string.IsNullOrWhiteSpace(Entry.Subtitle);

	public string PlaysText { get; } = $"{entry.Plays:N0}×";

	public string ListenedText { get; } = YearInReviewViewModel.FormatDuration(entry.Listened);

	/// <summary>
	/// Platzhalter-Symbol, solange (oder falls) kein Cover da ist.
	/// </summary>
	public string Icon { get; } = icon;

	public double CoverRadius { get; } = isRound ? 24 : 8;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNoCover))]
	public partial ImageSource? Cover { get; set; }

	public bool HasNoCover => Cover is null;
}

/// <summary>
/// Ein Balken in einem Diagramm. <see cref="Bounds"/> ist proportional für ein AbsoluteLayout
/// (senkrechte Balken stehen auf der Grundlinie, waagerechte beginnen links).
/// </summary>
public partial class BarItem(string label, string detail, double fraction, bool isMax, bool vertical, Action<BarItem>? select = null) : ObservableObject
{
	public string Label { get; } = label;

	/// <summary>
	/// Wert für die Beschriftung bzw. nach dem Antippen, z. B. "März: 12 Std.".
	/// </summary>
	public string Detail { get; } = detail;

	public bool IsMax { get; } = isMax;

	public bool HasValue { get; } = fraction > 0;

	// Auch sehr kleine Werte bleiben als schmaler Balken sichtbar.
	public Rect Bounds { get; } = vertical
		? new Rect(0, 1, 1, fraction > 0 ? Math.Max(fraction, 0.03) : 0)
		: new Rect(0, 0, fraction > 0 ? Math.Max(fraction, 0.02) : 0, 1);

	/// <summary>
	/// Für waagerechte Balken: Balken und Rest als Stern-Spalten, damit der Balken die volle Breite nutzen kann.
	/// </summary>
	public ColumnDefinitionCollection BarColumns { get; } = new(
		new ColumnDefinition(new GridLength(Math.Max(fraction, 0.02), GridUnitType.Star)),
		new ColumnDefinition(new GridLength(1 - Math.Max(fraction, 0.02), GridUnitType.Star)));

	public double BarOpacity => IsMax || IsSelected ? 1 : 0.45;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(BarOpacity))]
	public partial bool IsSelected { get; set; }

	[RelayCommand]
	private void Select() => select?.Invoke(this);
}

/// <summary>
/// Ein Rekord (stärkster Tag, längste Serie, längste Session).
/// </summary>
public sealed record RecordItem(string Icon, string Label, string Value, string Detail);

/// <summary>
/// Jahresrückblick: was im gewählten Jahr am meisten gehört wurde und wann.
/// Die Daten schreibt <see cref="PlayHistoryTracker"/> mit.
/// </summary>
public partial class YearInReviewViewModel(IPlayHistoryStore store, ILocalLibrary library, SubsonicAccount account) : ObservableObject
{
	private const int CoverSize = 200;

	// Die App ist deutsch; Monats- und Tagesnamen sollen dazu passen, egal welche Sprache das Gerät hat.
	private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
	private static readonly string[] WeekdayLabels = ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];
	private static readonly string[] WeekdayNames = ["montags", "dienstags", "mittwochs", "donnerstags", "freitags", "samstags", "sonntags"];

	private CancellationTokenSource? _coverLoading;
	private string _monthSummary = "";
	private string _weekdaySummary = "";

	public ObservableCollection<YearOption> Years { get; } = [];

	[ObservableProperty]
	public partial int Year { get; set; } = DateTime.Now.Year;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasData))]
	public partial bool IsEmpty { get; set; } = true;

	public bool HasData => !IsEmpty;

	[ObservableProperty]
	public partial string MinutesText { get; set; } = "0";

	[ObservableProperty]
	public partial string HoursText { get; set; } = "";

	[ObservableProperty]
	public partial string SummaryText { get; set; } = "";

	[ObservableProperty]
	public partial string EmptyText { get; set; } = "";

	[ObservableProperty]
	public partial IReadOnlyList<ReviewEntryItem> TopTracks { get; set; } = [];

	[ObservableProperty]
	public partial IReadOnlyList<ReviewEntryItem> TopArtists { get; set; } = [];

	[ObservableProperty]
	public partial IReadOnlyList<ReviewEntryItem> TopAlbums { get; set; } = [];

	/// <summary>
	/// Genres fehlen oft in den Tags; ohne ein einziges wird der Abschnitt ausgeblendet.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasGenres))]
	public partial IReadOnlyList<ReviewEntryItem> TopGenres { get; set; } = [];

	public bool HasGenres => TopGenres.Count > 0;

	[ObservableProperty]
	public partial IReadOnlyList<BarItem> MonthBars { get; set; } = [];

	/// <summary>
	/// Unter dem Monatsdiagramm: der stärkste Monat oder der angetippte.
	/// </summary>
	[ObservableProperty]
	public partial string MonthCaption { get; set; } = "";

	[ObservableProperty]
	public partial IReadOnlyList<BarItem> WeekdayBars { get; set; } = [];

	[ObservableProperty]
	public partial string WeekdayCaption { get; set; } = "";

	[ObservableProperty]
	public partial IReadOnlyList<BarItem> DayTimeBars { get; set; } = [];

	[ObservableProperty]
	public partial string HabitText { get; set; } = "";

	[ObservableProperty]
	public partial IReadOnlyList<RecordItem> Records { get; set; } = [];

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasSeasonHits))]
	public partial IReadOnlyList<ReviewEntryItem> SeasonHits { get; set; } = [];

	public bool HasSeasonHits => SeasonHits.Count > 0;

	/// <summary>
	/// Höchstens ein Eintrag; als Liste, damit dieselbe Vorlage wie in den Bestenlisten passt.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasEvergreen))]
	public partial IReadOnlyList<ReviewEntryItem> Evergreen { get; set; } = [];

	public bool HasEvergreen => Evergreen.Count > 0;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNewArtists))]
	public partial IReadOnlyList<ReviewEntryItem> NewArtists { get; set; } = [];

	public bool HasNewArtists => NewArtists.Count > 0;

	[ObservableProperty]
	public partial IReadOnlyList<BarItem> SourceBars { get; set; } = [];

	/// <summary>
	/// "< 1 Min.", "45 Min.", "3 Std. 12 Min." bzw. ab 100 Stunden nur noch Stunden.
	/// </summary>
	public static string FormatDuration(TimeSpan duration) => duration switch
	{
		{ TotalMinutes: < 1 } => "< 1 Min.",
		{ TotalHours: < 1 } => $"{(int)duration.TotalMinutes} Min.",
		{ TotalHours: >= 100 } => $"{(int)duration.TotalHours:N0} Std.",
		_ when duration.Minutes == 0 => $"{(int)duration.TotalHours} Std.",
		_ => $"{(int)duration.TotalHours} Std. {duration.Minutes} Min.",
	};

	/// <summary>
	/// Kurz für Diagramm-Beschriftungen: "45 Min." bzw. gerundet "75 Std.".
	/// </summary>
	private static string FormatHours(TimeSpan duration) =>
		duration.TotalHours < 1 ? FormatDuration(duration) : $"{Math.Round(duration.TotalHours):N0} Std.";

	private static string Count(int count,string one, string many) => $"{count:N0} {(count == 1 ? one : many)}";

	/// <summary>
	/// Beim Öffnen der Seite: Jahre mit Daten ermitteln und das gewählte Jahr (neu) auswerten.
	/// </summary>
	public async Task LoadAsync()
	{
		var first = await store.GetFirstPlayedAtAsync();
		var currentYear = DateTime.Now.Year;
		var firstYear = first is { } utc ? Math.Min(DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().Year, currentYear) : currentYear;

		Years.Clear();
		for (var year = currentYear; year >= firstYear; year--)
		{
			Years.Add(new YearOption(year, SelectYearAsync));
		}

		await ShowYearAsync(Year);
	}

	private Task SelectYearAsync(YearOption option) => ShowYearAsync(option.Year);

	private async Task ShowYearAsync(int year)
	{
		Year = year;
		foreach (var option in Years)
		{
			option.IsSelected = option.Year == year;
		}

		var (fromUtc, toUtc) = YearInReview.Range(year);
		var review = YearInReview.Create(year,
			await store.GetBetweenAsync(fromUtc, toUtc),
			await store.GetBetweenAsync(DateTime.MinValue, fromUtc));

		IsEmpty = review.IsEmpty;
		MinutesText = $"{(int)review.Listened.TotalMinutes:N0}";
		HoursText = review.Listened.TotalHours >= 2 ? $"Das sind rund {Math.Round(review.Listened.TotalHours):N0} Stunden Musik." : "";
		SummaryText = $"{Count(review.Plays, "Wiedergabe", "Wiedergaben")} · {review.DistinctTracks:N0} Titel · {review.DistinctArtists:N0} Künstler";
		EmptyText = year == DateTime.Now.Year
			? "Noch nichts gehört. Ab jetzt zählt Bard mit, welche Titel du hörst – hier siehst du dann, was du am meisten gehört hast."
			: $"In {year} wurde nichts aufgezeichnet.";

		TopTracks = Ranked(review.TopTracks, Icons.MusicNote);
		TopArtists = Ranked(review.TopArtists, Icons.Person, isRound: true);
		TopAlbums = Ranked(review.TopAlbums, Icons.Album);
		TopGenres = Ranked(review.TopGenres, Icons.GraphicEq);

		ShowMonths(review);
		ShowWeekdays(review);
		ShowDayTimes(review);
		Records = CreateRecords(review);

		SeasonHits = review.SeasonHits
			.Select(s => new ReviewEntryItem("", s.Track, Icons.MusicNote, isRound: false, caption: SeasonName(s.Season)))
			.ToList();
		Evergreen = review.Evergreen is { } evergreen
			? [new ReviewEntryItem("", evergreen.Track, Icons.MusicNote, isRound: false, caption: $"In {evergreen.Months} von 12 Monaten gehört")]
			: [];
		NewArtists = Ranked(review.NewArtists ?? [], Icons.Person, isRound: true);

		var total = review.Listened.TotalMilliseconds;
		SourceBars = review.BySource
			.Select((s, i) => new BarItem(SourceName(s.Key), $"{s.Value.TotalMilliseconds / total:P0}", s.Value.TotalMilliseconds / total, i == 0, vertical: false))
			.ToList();

		_coverLoading?.Cancel();
		_coverLoading = new CancellationTokenSource();
		_ = LoadCoversAsync([.. TopTracks, .. TopArtists, .. TopAlbums, .. SeasonHits, .. Evergreen, .. NewArtists], _coverLoading.Token);
	}

	private static List<ReviewEntryItem> Ranked(IReadOnlyList<RankedEntry> entries, string icon, bool isRound = false) =>
		entries.Select((e, i) => new ReviewEntryItem((i + 1).ToString(), e, icon, isRound)).ToList();

	private void ShowMonths(YearInReview review)
	{
		var max = review.ByMonth.Max();
		var maxIndex = review.ByMonth.ToList().IndexOf(max);
		MonthBars = review.ByMonth
			.Select((value, i) => new BarItem(
				German.DateTimeFormat.AbbreviatedMonthNames[i][..1],
				$"{German.DateTimeFormat.MonthNames[i]}: {FormatDuration(value)}",
				max > TimeSpan.Zero ? value / max : 0,
				max > TimeSpan.Zero && i == maxIndex,
				vertical: true,
				SelectMonth))
			.ToList();
		_monthSummary = max > TimeSpan.Zero
			? $"Am meisten gehört im {German.DateTimeFormat.MonthNames[maxIndex]}: {FormatDuration(max)}"
			: "";
		MonthCaption = _monthSummary;
	}

	private void SelectMonth(BarItem bar) => MonthCaption = Toggle(MonthBars, bar) ? bar.Detail : _monthSummary;

	private void ShowWeekdays(YearInReview review)
	{
		var max = review.ByWeekday.Max();
		var maxIndex = review.ByWeekday.ToList().IndexOf(max);
		WeekdayBars = review.ByWeekday
			.Select((value, i) => new BarItem(
				WeekdayLabels[i],
				$"{WeekdayNames[i][..1].ToUpperInvariant()}{WeekdayNames[i][1..]}: {FormatDuration(value)}",
				max > TimeSpan.Zero ? value / max : 0,
				max > TimeSpan.Zero && i == maxIndex,
				vertical: true,
				SelectWeekday))
			.ToList();
		_weekdaySummary = max > TimeSpan.Zero ? $"Am meisten {WeekdayNames[maxIndex]}: {FormatDuration(max)}" : "";
		WeekdayCaption = _weekdaySummary;
	}

	private void SelectWeekday(BarItem bar) => WeekdayCaption = Toggle(WeekdayBars, bar) ? bar.Detail : _weekdaySummary;

	/// <summary>
	/// Hebt den angetippten Balken hervor; nochmal antippen hebt die Auswahl wieder auf. True, wenn er jetzt gewählt ist.
	/// </summary>
	private static bool Toggle(IEnumerable<BarItem> bars, BarItem tapped)
	{
		var select = !tapped.IsSelected;
		foreach (var bar in bars)
		{
			bar.IsSelected = select && bar == tapped;
		}

		return select;
	}

	private void ShowDayTimes(YearInReview review)
	{
		var max = review.ByDayTime.Max();
		var maxIndex = review.ByDayTime.ToList().IndexOf(max);
		DayTimeBars = review.ByDayTime
			.Select((value, i) => new BarItem(DayTimeName((DayTime)i), FormatHours(value),max > TimeSpan.Zero ? value / max : 0, i == maxIndex, vertical: false))
			.ToList();

		var weekday = review.ByWeekday.ToList().IndexOf(review.ByWeekday.Max());
		HabitText = (DayTime)maxIndex switch
		{
			DayTime.Morning => "Du bist ein Frühaufsteher",
			DayTime.Afternoon => "Du hörst am liebsten nachmittags",
			DayTime.Evening => "Du hörst am liebsten abends",
			_ => "Du bist eine Nachteule",
		} + $" – und am meisten {WeekdayNames[weekday]}.";
	}

	private static List<RecordItem> CreateRecords(YearInReview review)
	{
		var records = new List<RecordItem>();
		if (review.BestDay is { } day)
		{
			records.Add(new RecordItem(Icons.Event, "Stärkster Tag", day.Date.ToString("dddd, d. MMMM", German), $"{FormatDuration(day.Listened)} gehört"));
		}

		if (review.LongestStreak is { Days: > 1 } streak)
		{
			var range = streak.From.Month == streak.To.Month
				? $"{streak.From:d.}–{streak.To.ToString("d. MMMM", German)}"
				: $"{streak.From.ToString("d. MMMM", German)} – {streak.To.ToString("d. MMMM", German)}";
			records.Add(new RecordItem(Icons.Whatshot, "Längste Serie", $"{streak.Days} Tage am Stück", range));
		}

		if (review.LongestSession is { Plays: > 1 } session)
		{
			records.Add(new RecordItem(Icons.Headset, "Längste Session", $"{FormatDuration(session.Listened)} am Stück",
				$"{session.StartLocal.ToString("d. MMMM, 'ab' HH:mm 'Uhr'", German)} · {session.Plays} Titel"));
		}

		return records;
	}

	private static string DayTimeName(DayTime dayTime) => dayTime switch
	{
		DayTime.Morning => "Morgens",
		DayTime.Afternoon => "Nachmittags",
		DayTime.Evening => "Abends",
		_ => "Nachts",
	};

	private static string SeasonName(Season season) => season switch
	{
		Season.Spring => "Frühling",
		Season.Summer => "Sommer",
		Season.Autumn => "Herbst",
		_ => "Winter",
	};

	private static string SourceName(TrackSource source) => source switch
	{
		TrackSource.Subsonic => "Gestreamt",
		TrackSource.Downloaded => "Heruntergeladen",
		_ => "Auf dem Gerät",
	};

	/// <summary>
	/// Lokale Dateien und Downloads: Vorschaubild aus der Datei. Subsonic: Cover vom Server (mit aktuellen Zugangsdaten).
	/// </summary>
	private async Task LoadCoversAsync(IReadOnlyList<ReviewEntryItem> items, CancellationToken cancellationToken)
	{
		var client = await account.GetClientAsync();
		var cache = new Dictionary<string, ImageSource?>();

		foreach (var item in items)
		{
			var record = item.Entry.Sample;
			try
			{
				ImageSource? source = null;
				if (record.StreamUri is { } stream && stream.StartsWith("content://", StringComparison.Ordinal)
					&& !cache.TryGetValue(stream, out source))
				{
					var track = new Track(record.TrackId, record.Title, record.Artist, record.Album, null, new Uri(stream), record.Source);
					var bytes = await library.GetCoverThumbnailAsync(track, CoverSize, cancellationToken);
					source = cache[stream] = bytes is null ? null : ImageSource.FromStream(() => new MemoryStream(bytes));
				}

				// Auch für Downloads ohne eingebettetes Cover: dann das vom Server.
				if (source is null && record.CoverArtId is { } coverArtId && client is not null)
				{
					source = ImageSource.FromUri(client.GetCoverArtUri(coverArtId, CoverSize));
				}

				item.Cover = source;
			}
			catch (OperationCanceledException)
			{
				return;
			}
			catch (Exception ex)
			{
				// Datei gelöscht oder kein Zugriff: dann bleibt der Platzhalter.
				System.Diagnostics.Debug.WriteLine($"Cover für den Rückblick nicht lesbar: {ex.Message}");
			}
		}
	}
}
