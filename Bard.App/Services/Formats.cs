using Bard.App.Resources.Strings;
using Bard.Core.Downloads;
using Bard.Core.Models;

namespace Bard.App.Services;

/// <summary>
/// Übersetzte Texte mit Zahlen: Anzahlen in Einzahl/Mehrzahl, Dauern und Fortschritt.
/// </summary>
public static class Formats
{
	public static string TrackCount(int count) => Plural(count, AppResources.TrackCountOne, AppResources.TrackCountOther);

	public static string AlbumCount(int count) => Plural(count, AppResources.AlbumCountOne, AppResources.AlbumCountOther);

	public static string ArtistCount(int count) => Plural(count, AppResources.ArtistCountOne, AppResources.ArtistCountOther);

	public static string ChapterCount(int count) => Plural(count, AppResources.ChapterCountOne, AppResources.ChapterCountOther);

	public static string PlayCount(int count) => Plural(count, AppResources.PlayCountOne, AppResources.PlayCountOther);

	public static string PlaylistCount(int count) => Plural(count, AppResources.PlaylistCountOne, AppResources.PlaylistCountOther);

	public static string Error(string message) => string.Format(AppResources.ErrorWithMessage, message);

	/// <summary>
	/// Knapp, z. B. für Hörbücher: "8 h 5 min" bzw. "42 min".
	/// </summary>
	public static string ShortDuration(TimeSpan duration) =>
		duration.TotalHours >= 1
			? string.Format(AppResources.ShortDurationHoursMinutes, (int)duration.TotalHours, duration.Minutes)
			: string.Format(AppResources.ShortDurationMinutes, duration.Minutes);

	/// <summary>
	/// "&lt; 1 Min.", "45 Min.", "3 Std. 12 Min." bzw. ab 100 Stunden nur noch Stunden.
	/// </summary>
	public static string Duration(TimeSpan duration) => duration switch
	{
		{ TotalMinutes: < 1 } => AppResources.DurationLessThanMinute,
		{ TotalHours: < 1 } => string.Format(AppResources.DurationMinutes, (int)duration.TotalMinutes),
		{ TotalHours: >= 100 } => Hours((int)duration.TotalHours),
		_ when duration.Minutes == 0 => Hours((int)duration.TotalHours),
		_ => string.Format(AppResources.DurationHoursMinutes, (int)duration.TotalHours, duration.Minutes),
	};

	/// <summary>
	/// Gerundet auf ganze Stunden, z. B. "75 Std.".
	/// </summary>
	public static string Hours(double hours) => string.Format(AppResources.DurationHours, Math.Round(hours));

	/// <summary>
	/// Z. B. "37 % · Kapitel 12/162 · noch 8 h 5 min".
	/// </summary>
	public static string BookProgress(Audiobook book, int trackIndex, TimeSpan position) =>
		string.Format(AppResources.BookProgress,
			(int)(book.FractionAt(trackIndex, position) * 100),
			trackIndex + 1,
			book.Tracks.Count,
			ShortDuration(book.RemainingAt(trackIndex, position)));

	/// <summary>
	/// Z. B. "3/12 Titel · 45,3 / 120,8 MB" (ohne MB, wenn der Server keine Größen liefert).
	/// </summary>
	public static string DownloadProgress(DownloadStatus status) =>
		status.BytesTotal > 0
			? string.Format(AppResources.DownloadProgressWithSize, status.Done, status.Total,
				Megabytes(Math.Min(status.BytesDone, status.BytesTotal)), Megabytes(status.BytesTotal))
			: string.Format(AppResources.DownloadProgress, status.Done, status.Total);

	public static double Megabytes(long bytes) => bytes / 1024d / 1024d;

	private static string Plural(int count, string one, string other) => string.Format(count == 1 ? one : other, count);
}
