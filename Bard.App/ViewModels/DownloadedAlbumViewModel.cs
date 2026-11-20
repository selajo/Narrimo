using System.Collections.ObjectModel;
using Bard.App.Controls;
using Bard.App.Services;
using Bard.Core.Audiobooks;
using Bard.Core.Downloads;
using Bard.Core.Library;
using Bard.Core.Models;
using Bard.Core.Playback;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Bard.App.Resources.Strings;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein heruntergeladener Titel in der Offline-Albumansicht.
/// </summary>
public partial class DownloadedTrackItem(DownloadedTrack track, Func<DownloadedTrackItem, Task> play, Func<DownloadedTrackItem, Task> showActions) : ObservableObject
{
	public DownloadedTrack Track { get; } = track;

	public string Title { get; } = track.Title ?? AppResources.UnknownTitle;

	public string Number { get; } = track.TrackNumber?.ToString() ?? "";

	public string Size { get; } = DownloadsViewModel.FormatSize(track.SizeBytes);

	/// <summary>
	/// True, wenn dieser Titel gerade im Player ist.
	/// </summary>
	[ObservableProperty]
	public partial bool IsCurrent { get; set; }

	[RelayCommand]
	private Task PlayAsync() => play(this);

	[RelayCommand]
	private Task ShowActionsAsync() => showActions(this);
}

/// <summary>
/// Zeigt nur die heruntergeladenen Titel eines Albums – komplett ohne Server, damit Abspielen
/// und Löschen auch offline gehen.
/// </summary>
public partial class DownloadedAlbumViewModel(
	DownloadManager downloads,
	ILocalLibrary library,
	IPlayer player,
	AudiobookProgressTracker tracker,
	PlaylistService playlists) : ObservableObject, IQueryAttributable
{
	private static string PlayNextAction => AppResources.ActionPlayNext;
	private static string AddToPlaylistAction => AppResources.AddToPlaylist;
	private static string DeleteAction => AppResources.ActionDeleteDownload;

	private string? _albumId;

	public ObservableCollection<DownloadedTrackItem> Tracks { get; } = [];

	[ObservableProperty]
	public partial string Title { get; set; } = "";

	[ObservableProperty]
	public partial string? Artist { get; set; }

	/// <summary>
	/// Z. B. "11 Titel · 43 min · 332,9 MB".
	/// </summary>
	[ObservableProperty]
	public partial string Summary { get; set; } = "";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNoCover))]
	public partial ImageSource? Cover { get; set; }

	public bool HasNoCover => Cover is null;

	/// <summary>
	/// Beim Anzeigen der Seite: den gerade gespielten Titel mitverfolgen.
	/// </summary>
	public void Attach()
	{
		player.TrackChanged += OnTrackChanged;
		UpdateCurrentTrack();
	}

	public void Detach() => player.TrackChanged -= OnTrackChanged;

	public async void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("AlbumId", out var value) && value is string albumId)
		{
			_albumId = albumId;
			await LoadAsync();
		}
	}

	[RelayCommand]
	private async Task DeleteAlbumAsync()
	{
		if (_albumId is null
			|| !await Dialogs.ConfirmAsync(AppResources.ConfirmDeleteDownloadTitle, string.Format(AppResources.ConfirmDeleteAlbumDownload, Title), AppResources.Delete, isDestructive: true))
		{
			return;
		}

		await DeleteAsync(() => downloads.DeleteAlbumAsync(_albumId));
		await Shell.Current.GoToAsync("..");
	}

	[RelayCommand]
	private Task PlayAllAsync() => Tracks.Count == 0 ? Task.CompletedTask : PlayQueueAsync(Queue(), 0, shuffle: false);

	[RelayCommand]
	private Task ShuffleAsync() => Tracks.Count == 0 ? Task.CompletedTask : PlayQueueAsync(Queue(), Random.Shared.Next(Tracks.Count), shuffle: true);

	private Task PlayAsync(DownloadedTrackItem item) => PlayQueueAsync(Queue(), Tracks.IndexOf(item));

	private List<Track> Queue() => Tracks.Select(t => DownloadManager.ToTrack(t.Track)).ToList();

	/// <param name="shuffle">Zufallswiedergabe ein- oder ausschalten; null lässt sie, wie sie ist.</param>
	private async Task PlayQueueAsync(IReadOnlyList<Track> queue, int startIndex, bool? shuffle = null)
	{
		await tracker.StopTrackingAsync();
		if (shuffle is { } enabled)
		{
			await player.SetShuffleAsync(enabled);
		}

		await player.PlayAsync(queue, startIndex);
		await Shell.Current.GoToAsync(nameof(PlayerPage));
	}

	private void OnTrackChanged(object? sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(UpdateCurrentTrack);

	private void UpdateCurrentTrack()
	{
		var currentId = player.CurrentTrack?.Id;
		foreach (var item in Tracks)
		{
			item.IsCurrent = item.Track.TrackId == currentId;
		}
	}

	private async Task ShowActionsAsync(DownloadedTrackItem item)
	{
		var action = await Dialogs.ChooseAsync(
			item.Title,
			new SheetAction(PlayNextAction, Icons.PlaylistPlay),
			new SheetAction(AddToPlaylistAction, Icons.PlaylistAdd),
			new SheetAction(DeleteAction, Icons.Delete, isDestructive: true));
		if (action == PlayNextAction)
		{
			await player.PlayNextAsync(DownloadManager.ToTrack(item.Track));
		}
		else if (action == AddToPlaylistAction)
		{
			await playlists.AddToPlaylistAsync([DownloadManager.ToTrack(item.Track)]);
		}
		else if (action == DeleteAction)
		{
			await DeleteAsync(() => downloads.DeleteTrackAsync(item.Track.TrackId));
			await LoadAsync();
		}
	}

	private async Task DeleteAsync(Func<Task> delete)
	{
		try
		{
			await delete();
		}
		catch (OperationCanceledException)
		{
			// Im Systemdialog abgelehnt: nichts zu tun.
		}
		catch (Exception ex)
		{
			await Dialogs.AlertAsync(AppResources.DeleteFailed, ex.Message);
		}
	}

	private async Task LoadAsync()
	{
		var album = (await downloads.GetDownloadedAlbumsAsync()).FirstOrDefault(a => a.AlbumId == _albumId);
		Tracks.Clear();
		if (album is null)
		{
			Summary = AppResources.NoDownloadedTracksLeft;
			return;
		}

		Title = album.Name;
		Artist = album.Artist;
		var duration = TimeSpan.FromSeconds(album.Tracks.Sum(t => t.DurationSeconds ?? 0));
		Summary = string.Join(" · ", new[]
		{
			Formats.TrackCount(album.Tracks.Count),
			duration > TimeSpan.Zero ? Formats.ShortDuration(duration) : null,
			DownloadsViewModel.FormatSize(album.SizeBytes),
		}.Where(s => s is not null));
		foreach (var track in album.Tracks)
		{
			Tracks.Add(new DownloadedTrackItem(track, PlayAsync, ShowActionsAsync));
		}

		UpdateCurrentTrack();
		if (Cover is null && await DownloadsViewModel.LoadCoverAsync(library, album) is { } cover)
		{
			Cover = ImageSource.FromStream(() => new MemoryStream(cover));
		}
	}
}
