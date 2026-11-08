using System.Collections.ObjectModel;
using Bard.Core.Audiobooks;
using Bard.Core.Library;
using Bard.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

public sealed record AudiobookItem(Audiobook Book, string Subtitle, string Progress);

public partial class AudiobooksViewModel(
	ILocalLibrary library,
	IAudiobookProgressStore progressStore,
	AudiobookProgressTracker tracker) : ObservableObject
{
	private IReadOnlyList<Audiobook>? _books;

	public ObservableCollection<AudiobookItem> Books { get; } = [];

	[ObservableProperty]
	public partial string Status { get; set; } = "";

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	/// <summary>
	/// Beim Anzeigen der Seite: Bücher einmal laden, Fortschritt jedes Mal aktualisieren.
	/// </summary>
	public Task RefreshAsync() => _books is null ? LoadAsync() : ShowBooksAsync();

	[RelayCommand]
	private async Task LoadAsync()
	{
		if (!await library.RequestAccessAsync())
		{
			Status = "Ohne Berechtigung können keine Hörbücher angezeigt werden.";
			return;
		}

		try
		{
			IsLoading = true;
			_books = await library.GetAudiobooksAsync();
			await ShowBooksAsync();
		}
		catch (Exception ex)
		{
			Status = $"Fehler: {ex.Message}";
		}
		finally
		{
			IsLoading = false;
		}
	}

	[RelayCommand]
	private async Task PlayAsync(AudiobookItem item)
	{
		await tracker.PlayAsync(item.Book);
	}

	private async Task ShowBooksAsync()
	{
		if (tracker.CurrentBook is not null)
		{
			await tracker.SaveNowAsync();
		}

		var books = _books ?? [];
		var progress = (await progressStore.GetRecentAsync(int.MaxValue)).ToDictionary(p => p.BookId);

		// Zuletzt gehörte Bücher zuerst, danach der Rest alphabetisch.
		var items = books
			.Select(book => (Book: book, Progress: progress.GetValueOrDefault(book.Id)))
			.OrderByDescending(x => x.Progress?.UpdatedAtUtc ?? DateTime.MinValue)
			.Select(x => ToItem(x.Book, x.Progress));

		Books.Clear();
		foreach (var item in items)
		{
			Books.Add(item);
		}

		Status = books.Count == 0 ? "Keine Hörbücher gefunden. Lege sie in den Ordner \"Audiobooks\"." : "";
	}

	private static AudiobookItem ToItem(Audiobook book, AudiobookProgress? progress)
	{
		var subtitle = book.Series is null
			? $"{book.Tracks.Count} Kapitel · {Format(book.Duration)}"
			: $"{book.Series} · {book.Tracks.Count} Kapitel · {Format(book.Duration)}";

		var index = progress is null ? -1 : book.IndexOfTrack(progress.TrackId);
		if (index < 0)
		{
			return new AudiobookItem(book, subtitle, "Neu");
		}

		var elapsed = book.ElapsedAt(index, progress!.Position);
		var percent = book.Duration > TimeSpan.Zero ? (int)(elapsed / book.Duration * 100) : 0;
		return new AudiobookItem(book, subtitle, $"{percent} % · Kapitel {index + 1}/{book.Tracks.Count} · noch {Format(book.Duration - elapsed)}");
	}

	private static string Format(TimeSpan duration) =>
		duration.TotalHours >= 1 ? $"{(int)duration.TotalHours} h {duration.Minutes} min" : $"{duration.Minutes} min";
}
