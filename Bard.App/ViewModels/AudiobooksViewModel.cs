using System.Collections.ObjectModel;
using Bard.App.Controls;
using Bard.Core.Audiobooks;
using Bard.Core.Downloads;
using Bard.Core.Library;
using Bard.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Bard.App.Resources.Strings;
using Bard.App.Services;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein Hörbuch in der Übersicht. Antippen setzt es an der gespeicherten Stelle fort, lange drücken zeigt die Aktionen.
/// </summary>
public partial class AudiobookItem(Audiobook book, AudiobookProgress? progress, Func<AudiobookItem, Task> play, Func<AudiobookItem, Task> showActions) : ObservableObject
{
	private readonly int _trackIndex = progress is null ? -1 : book.IndexOfTrack(progress.TrackId);

	public Audiobook Book { get; } = book;

	public string Subtitle { get; } = string.Join(" · ", new[]
	{
		book.Series,
		Formats.ChapterCount(book.Tracks.Count),
		Formats.ShortDuration(book.Duration),
	}.Where(s => s is not null));

	public bool IsStarted => _trackIndex >= 0;

	public bool IsNew => !IsStarted;

	/// <summary>
	/// 0 bis 1 über das ganze Buch.
	/// </summary>
	public double Fraction => IsStarted ? Book.FractionAt(_trackIndex, progress!.Position) : 0;

	public string ProgressText => IsStarted ? Formats.BookProgress(Book, _trackIndex, progress!.Position) : "";

	/// <summary>
	/// Wird nach dem Laden der Liste im Hintergrund nachgereicht.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNoCover))]
	public partial ImageSource? Cover { get; set; }

	public bool HasNoCover => Cover is null;

	[RelayCommand]
	private Task PlayAsync() => play(this);

	[RelayCommand]
	private Task ShowActionsAsync() => showActions(this);
}

public partial class AudiobooksViewModel(
	ILocalLibrary library,
	IFolderCovers folderCovers,
	IAudiobookProgressStore progressStore,
	AudiobookProgressTracker tracker,
	CoverService covers) : ObservableObject
{
	/// <summary>
	/// Kantenlänge der Vorschaubilder in Pixeln (groß genug für das Cover der Weiterhören-Karte).
	/// </summary>
	private const int CoverSize = 320;

	/// <summary>
	/// Cover je Hörbuch, damit sie beim erneuten Anzeigen der Seite nicht neu gelesen werden.
	/// </summary>
	private readonly Dictionary<string, byte[]?> _covers = [];

	/// <summary>
	/// Ordnerfreigabe, mit der <see cref="_covers"/> gefüllt wurde. Ändert sie sich, werden die Cover neu gesucht.
	/// </summary>
	private string? _coversFolder;

	private IReadOnlyList<Audiobook>? _books;
	private CancellationTokenSource? _coverLoading;

	/// <summary>
	/// Alle Hörbücher außer dem in <see cref="ContinueItem"/>.
	/// </summary>
	public ObservableCollection<AudiobookItem> Books { get; } = [];

	/// <summary>
	/// Das zuletzt gehörte Hörbuch für die Weiterhören-Karte; null, wenn noch keins angefangen ist.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasContinueItem))]
	public partial AudiobookItem? ContinueItem { get; set; }

	public bool HasContinueItem => ContinueItem is not null;

	/// <summary>
	/// Überschrift über der Liste; leer, wenn es nichts zu zeigen gibt.
	/// </summary>
	[ObservableProperty]
	public partial string ListHeader { get; set; } = "";

	/// <summary>
	/// Hinweis bei leerer Liste; null, solange noch nichts geladen ist.
	/// </summary>
	[ObservableProperty]
	public partial string? EmptyText { get; set; }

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
			EmptyText = AppResources.NoAudiobookPermission;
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
			EmptyText = Formats.Error(ex.Message);
		}
		finally
		{
			IsLoading = false;
		}
	}

	private async Task PlayAsync(AudiobookItem item)
	{
		await tracker.PlayAsync(item.Book);
	}

	/// <summary>
	/// Lange drücken: Cover im Internet suchen oder ein Bild vom Gerät nehmen, eingebettet in alle Kapitel.
	/// </summary>
	private async Task ShowActionsAsync(AudiobookItem item)
	{
		var book = item.Book;

		// Autor bzw. Sprecher aus den Tags hebt bei der Suche passende Treffer nach oben.
		var artist = book.Tracks.FirstOrDefault() is { } first ? first.AlbumArtist ?? first.Artist : null;
		await covers.ChangeAsync(new CoverTarget(
			book.Title,
			artist,
			book.Tracks.Select(t => t.StreamUri).ToList(),
			IsAudiobook: true,
			cover => ShowCover(book, cover)));
	}

	/// <summary>
	/// Gleich anzeigen statt auf Androids neues Vorschaubild zu warten; beim Zurückkehren
	/// baut die Seite die Liste neu auf und nimmt das Cover aus dem Zwischenspeicher.
	/// </summary>
	private void ShowCover(Audiobook book, CoverImage cover)
	{
		_covers[book.Id] = cover.Data;
		foreach (var item in Books.Append(ContinueItem).Where(i => i?.Book.Id == book.Id))
		{
			item!.Cover = ImageSource.FromStream(() => new MemoryStream(cover.Data));
		}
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
			.Select(x => new AudiobookItem(x.Book, x.Progress, PlayAsync, ShowActionsAsync))
			.ToList();

		ContinueItem = items.FirstOrDefault()?.IsStarted == true ? items[0] : null;

		Books.Clear();
		foreach (var item in items.Skip(HasContinueItem ? 1 : 0))
		{
			Books.Add(item);
		}

		ListHeader = Books.Count == 0 ? "" : HasContinueItem ? AppResources.HeaderMoreAudiobooks : AppResources.HeaderAllAudiobooks;
		EmptyText = books.Count == 0 ? AppResources.NoAudiobooksFound : null;

		_coverLoading?.Cancel();
		_coverLoading = new CancellationTokenSource();
		_ = LoadCoversAsync(items, _coverLoading.Token);
	}

	/// <summary>
	/// Bevorzugt das eingebettete Cover (steckt meist in jedem Kapitel, das erste genügt),
	/// sonst ein Bild aus dem Ordner des Buchs.
	/// </summary>
	private async Task LoadCoversAsync(IReadOnlyList<AudiobookItem> items, CancellationToken cancellationToken)
	{
		if (folderCovers.GrantedFolderName != _coversFolder)
		{
			_covers.Clear();
			_coversFolder = folderCovers.GrantedFolderName;
		}

		try
		{
			foreach (var item in items)
			{
				if (!_covers.TryGetValue(item.Book.Id, out var cover) && item.Book.Tracks.Count > 0)
				{
					var firstTrack = item.Book.Tracks[0];
					cover = await library.GetCoverThumbnailAsync(firstTrack, CoverSize, cancellationToken);
					if (cover is null && firstTrack.Folder is { } folder)
					{
						cover = await folderCovers.GetCoverThumbnailAsync(folder, CoverSize, cancellationToken);
					}

					_covers[item.Book.Id] = cover;
				}

				if (cover is not null)
				{
					item.Cover = ImageSource.FromStream(() => new MemoryStream(cover));
				}
			}
		}
		catch (Exception)
		{
			// Neu geladen oder Cover nicht lesbar: dann bleibt der Platzhalter.
		}
	}
}
