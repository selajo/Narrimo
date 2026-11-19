using Bard.App.Controls;
using Bard.App.Services;
using Bard.Core.Audiobooks;
using Bard.Core.Downloads;
using Bard.Core.Library;
using Bard.Core.Models;
using Bard.Core.Playback;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein Titel in der lokalen Bibliothek. Antippen spielt ihn, langes Drücken bietet "Als Nächstes abspielen" und Löschen an
/// (funktioniert offline; bei fremden Dateien fragt Android per Systemdialog nach).
/// </summary>
public partial class TrackItem(Track track, Func<TrackItem, Task> play, Func<TrackItem, Task> showActions) : ObservableObject
{
	public Track Track { get; } = track;

	public bool IsBardDownload { get; } = track.Folder is { } folder && DownloadManager.IsBardDownloadFolder(folder);

	public string Subtitle { get; } = string.Join(" · ", new[] { track.Artist, track.Album }.Where(s => !string.IsNullOrWhiteSpace(s)));

	public string DurationText { get; } = track.Duration is { } duration ? PlayerViewModel.Format(duration) : "";

	/// <summary>
	/// Wird nach dem Laden der Liste im Hintergrund nachgereicht.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNoCover))]
	public partial ImageSource? Cover { get; set; }

	public bool HasNoCover => Cover is null;

	/// <summary>
	/// True, wenn dieser Titel gerade im Player ist.
	/// </summary>
	[ObservableProperty]
	public partial bool IsCurrent { get; set; }

	public bool Matches(string query) =>
		Track.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
		|| Track.Artist?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true
		|| Track.Album?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true;

	[RelayCommand]
	private Task PlayAsync() => play(this);

	[RelayCommand]
	private Task ShowActionsAsync() => showActions(this);
}

public partial class LibraryViewModel : ObservableObject
{
	private const string PlayNextAction = "Als Nächstes abspielen";
	private const string DeleteDownloadAction = "Download löschen";
	private const string DeleteFileAction = "Vom Gerät löschen";

	/// <summary>
	/// Kantenlänge der Vorschaubilder in Pixeln (52 dp auf einem Bildschirm mit hoher Dichte).
	/// </summary>
	private const int CoverSize = 160;

	private readonly ILocalLibrary _library;
	private readonly IPlayer _player;
	private readonly AudiobookProgressTracker _tracker;
	private readonly DownloadManager _downloads;
	private List<TrackItem> _allTracks = [];
	private CancellationTokenSource? _coverLoading;
	private bool _loaded;

	public LibraryViewModel(ILocalLibrary library, IPlayer player, AudiobookProgressTracker tracker, DownloadManager downloads)
	{
		_library = library;
		_player = player;
		_tracker = tracker;
		_downloads = downloads;
		_player.TrackChanged += (_, _) => MainThread.BeginInvokeOnMainThread(UpdateCurrentTrack);
	}

	/// <summary>
	/// Die angezeigten Titel, also nach <see cref="SearchText"/> gefiltert.
	/// </summary>
	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(PlayAllCommand), nameof(ShuffleCommand))]
	public partial List<TrackItem> Tracks { get; set; } = [];

	[ObservableProperty]
	public partial string SearchText { get; set; } = "";

	/// <summary>
	/// Zeile über der Liste: Anzahl und Gesamtdauer, Suchtreffer oder Fehler.
	/// </summary>
	[ObservableProperty]
	public partial string Status { get; set; } = "";

	/// <summary>
	/// Hinweis bei leerer Liste; null, solange noch nichts geladen ist.
	/// </summary>
	[ObservableProperty]
	public partial string? EmptyText { get; set; }

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	/// <summary>
	/// Lädt die Bibliothek beim ersten Anzeigen der Seite.
	/// </summary>
	public Task EnsureLoadedAsync() => _loaded ? Task.CompletedTask : LoadAsync();

	partial void OnSearchTextChanged(string value) => ApplyFilter();

	[RelayCommand]
	private async Task LoadAsync()
	{
		if (!await _library.RequestAccessAsync())
		{
			Status = "";
			EmptyText = "Ohne Berechtigung kann keine lokale Musik angezeigt werden.";
			return;
		}

		try
		{
			IsLoading = true;
			var tracks = await _library.GetTracksAsync();
			_allTracks = tracks.Select(t => new TrackItem(t, PlayAsync, ShowActionsAsync)).ToList();
			ApplyFilter();
			UpdateCurrentTrack();
			_loaded = true;

			_coverLoading?.Cancel();
			_coverLoading = new CancellationTokenSource();
			_ = LoadCoversAsync(_allTracks, _coverLoading.Token);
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

	[RelayCommand(CanExecute = nameof(HasTracks))]
	private Task PlayAllAsync() => PlayQueueAsync(Tracks.Select(i => i.Track).ToList(), 0, shuffle: false);

	[RelayCommand(CanExecute = nameof(HasTracks))]
	private Task ShuffleAsync() =>
		PlayQueueAsync(Tracks.Select(i => i.Track).ToList(), Random.Shared.Next(Tracks.Count), shuffle: true);

	private bool HasTracks() => Tracks.Count > 0;

	/// <summary>
	/// Spielt ab dem angetippten Titel und danach die übrigen der (gefilterten) Liste.
	/// </summary>
	private Task PlayAsync(TrackItem item) => PlayQueueAsync(Tracks.Select(i => i.Track).ToList(), Tracks.IndexOf(item));

	/// <param name="shuffle">Zufallswiedergabe ein- oder ausschalten; null lässt sie, wie sie ist.</param>
	private async Task PlayQueueAsync(IReadOnlyList<Track> queue, int startIndex, bool? shuffle = null)
	{
		await _tracker.StopTrackingAsync();
		if (shuffle is { } enabled)
		{
			await _player.SetShuffleAsync(enabled);
		}

		await _player.PlayAsync(queue, startIndex);
		await Shell.Current.GoToAsync(nameof(PlayerPage));
	}

	private async Task ShowActionsAsync(TrackItem item)
	{
		var deleteAction = item.IsBardDownload ? DeleteDownloadAction : DeleteFileAction;
		var action = await Dialogs.ChooseAsync(
			item.Track.Title,
			new SheetAction(PlayNextAction, Icons.PlaylistAdd),
			new SheetAction(deleteAction, Icons.Delete, isDestructive: true));
		if (action == PlayNextAction)
		{
			await _player.PlayNextAsync(item.Track);
			return;
		}

		if (action != deleteAction)
		{
			return;
		}

		try
		{
			// Bei fremden Dateien zeigt Android selbst einen Bestätigungsdialog.
			await _downloads.DeleteLocalFileAsync(item.Track.StreamUri);
			_allTracks.Remove(item);
			ApplyFilter();
		}
		catch (OperationCanceledException)
		{
			// Im Systemdialog abgelehnt: nichts zu tun.
		}
		catch (Exception ex)
		{
			Status = $"Löschen fehlgeschlagen: {ex.Message}";
		}
	}

	private void ApplyFilter()
	{
		var query = SearchText.Trim();
		Tracks = query.Length == 0 ? [.. _allTracks] : _allTracks.Where(i => i.Matches(query)).ToList();

		if (query.Length > 0)
		{
			Status = $"{Tracks.Count} von {_allTracks.Count} Titeln";
			EmptyText = $"Keine Treffer für „{query}“";
		}
		else
		{
			Status = _allTracks.Count == 0 ? "" : $"{_allTracks.Count} Titel · {FormatTotal(_allTracks)}";
			EmptyText = "Keine Musik auf dem Gerät gefunden.";
		}
	}

	private void UpdateCurrentTrack()
	{
		var currentId = _player.CurrentTrack?.Id;
		foreach (var item in _allTracks)
		{
			item.IsCurrent = item.Track.Id == currentId;
		}
	}

	/// <summary>
	/// Titel eines Albums teilen sich meist das Cover, deshalb wird es nur einmal pro Album gelesen.
	/// </summary>
	private async Task LoadCoversAsync(IReadOnlyList<TrackItem> items, CancellationToken cancellationToken)
	{
		var covers = new Dictionary<string, byte[]?>();
		try
		{
			foreach (var item in items)
			{
				var key = $"{item.Track.Folder}|{item.Track.Album}";
				if (!covers.TryGetValue(key, out var cover))
				{
					cover = await _library.GetCoverThumbnailAsync(item.Track, CoverSize, cancellationToken);
					covers[key] = cover;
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

	private static string FormatTotal(IEnumerable<TrackItem> items)
	{
		var total = TimeSpan.FromTicks(items.Sum(i => i.Track.Duration?.Ticks ?? 0));
		return total.TotalHours >= 1 ? $"{(int)total.TotalHours} Std. {total.Minutes} Min." : $"{total.Minutes} Min.";
	}
}
