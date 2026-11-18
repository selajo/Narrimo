using System.Collections.ObjectModel;
using Bard.App.Controls;
using Bard.App.Services;
using Bard.Core.Audiobooks;
using Bard.Core.Downloads;
using Bard.Core.Playback;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein heruntergeladener Titel in der Offline-Albumansicht.
/// </summary>
public partial class DownloadedTrackItem(DownloadedTrack track, Func<DownloadedTrackItem, Task> play, Func<DownloadedTrackItem, Task> showActions)
{
	public DownloadedTrack Track { get; } = track;

	public string Title { get; } = track.Title ?? "Unbekannt";

	public string Number { get; } = track.TrackNumber?.ToString() ?? "";

	public string Size { get; } = DownloadsViewModel.FormatSize(track.SizeBytes);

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
	IPlayer player,
	AudiobookProgressTracker tracker) : ObservableObject, IQueryAttributable
{
	private const string DeleteAction = "Download löschen";

	private string? _albumId;

	public ObservableCollection<DownloadedTrackItem> Tracks { get; } = [];

	[ObservableProperty]
	public partial string Title { get; set; } = "";

	[ObservableProperty]
	public partial string Summary { get; set; } = "";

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
			|| !await Dialogs.ConfirmAsync("Download löschen?", $"Alle heruntergeladenen Titel von „{Title}“ werden vom Gerät gelöscht.", "Löschen", isDestructive: true))
		{
			return;
		}

		await DeleteAsync(() => downloads.DeleteAlbumAsync(_albumId));
		await Shell.Current.GoToAsync("..");
	}

	private async Task PlayAsync(DownloadedTrackItem item)
	{
		var queue = Tracks.Select(t => DownloadManager.ToTrack(t.Track)).ToList();
		await tracker.StopTrackingAsync();
		await player.PlayAsync(queue, Tracks.IndexOf(item));
		await Shell.Current.GoToAsync(nameof(PlayerPage));
	}

	private async Task ShowActionsAsync(DownloadedTrackItem item)
	{
		if (await Dialogs.ChooseAsync(item.Title, new SheetAction(DeleteAction, Icons.Delete, isDestructive: true)) == DeleteAction)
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
			await Dialogs.AlertAsync("Löschen fehlgeschlagen", ex.Message);
		}
	}

	private async Task LoadAsync()
	{
		var album = (await downloads.GetDownloadedAlbumsAsync()).FirstOrDefault(a => a.AlbumId == _albumId);
		Tracks.Clear();
		if (album is null)
		{
			Summary = "Keine heruntergeladenen Titel mehr.";
			return;
		}

		Title = album.Name;
		Summary = $"{album.Artist ?? "Unbekannt"} · {album.Tracks.Count} Titel · {DownloadsViewModel.FormatSize(album.SizeBytes)}";
		foreach (var track in album.Tracks)
		{
			Tracks.Add(new DownloadedTrackItem(track, PlayAsync, ShowActionsAsync));
		}
	}
}
