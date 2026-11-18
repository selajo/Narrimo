using System.Collections.ObjectModel;
using Bard.App.Services;
using Bard.Core.Downloads;
using Bard.Core.Subsonic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein Album in der Künstlerliste. Antippen öffnet es, langes Drücken zeigt die Download-Aktionen.
/// </summary>
public partial class AlbumItem(SubsonicAlbum album, Uri? cover, Func<AlbumItem, Task> open, Func<AlbumItem, Task> showActions) : ObservableObject
{
	public SubsonicAlbum Album { get; } = album;

	public Uri? Cover { get; } = cover;

	/// <summary>
	/// Anzahl der heruntergeladenen Titel dieses Albums.
	/// </summary>
	public int DownloadedCount { get; set; }

	[ObservableProperty]
	public partial string Subtitle { get; set; } = "";

	[RelayCommand]
	private Task OpenAsync() => open(this);

	[RelayCommand]
	private Task ShowActionsAsync() => showActions(this);
}

public partial class SubsonicArtistViewModel(
	SubsonicAccount account,
	DownloadManager downloads,
	IDownloadNotifications notifications) : ObservableObject, IQueryAttributable
{
	private const string DownloadAction = "Album herunterladen";
	private const string DeleteAction = "Download löschen";

	public ObservableCollection<AlbumItem> Albums { get; } = [];

	[ObservableProperty]
	public partial string Title { get; set; } = "";

	[ObservableProperty]
	public partial string Status { get; set; } = "";

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	public async void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("Artist", out var value) && value is SubsonicArtist artist)
		{
			Title = artist.Name;
			await LoadAsync(artist);
		}
	}

	/// <summary>
	/// Beim Anzeigen der Seite: Download-Stand aktualisieren (z. B. nach Löschen auf der Albumseite)
	/// und laufende Downloads mitverfolgen.
	/// </summary>
	public async Task AttachAsync()
	{
		downloads.StatusChanged += OnDownloadStatusChanged;
		await UpdateDownloadInfoAsync();
	}

	public void Detach() => downloads.StatusChanged -= OnDownloadStatusChanged;

	private Task OpenAlbumAsync(AlbumItem item) =>
		Shell.Current.GoToAsync(nameof(SubsonicAlbumPage), new ShellNavigationQueryParameters { ["Album"] = item.Album });

	private async Task ShowAlbumActionsAsync(AlbumItem item)
	{
		List<string> actions = [];
		if (item.DownloadedCount < item.Album.SongCount)
		{
			actions.Add(DownloadAction);
		}

		if (item.DownloadedCount > 0)
		{
			actions.Add(DeleteAction);
		}

		var action = await Shell.Current.DisplayActionSheetAsync(item.Album.Name, "Abbrechen", null, [.. actions]);
		try
		{
			if (action == DownloadAction && await account.GetClientAsync() is { } client)
			{
				await notifications.RequestPermissionAsync();
				var songs = await client.GetAlbumSongsAsync(item.Album.Id);
				_ = downloads.DownloadAlbumAsync(client, item.Album, songs);
			}
			else if (action == DeleteAction
				&& await Shell.Current.DisplayAlertAsync("Download löschen?", $"Alle heruntergeladenen Titel von „{item.Album.Name}“ werden vom Gerät gelöscht.", "Löschen", "Abbrechen"))
			{
				await downloads.DeleteAlbumAsync(item.Album.Id);
				await UpdateDownloadInfoAsync();
			}

			Status = "";
		}
		catch (OperationCanceledException)
		{
			// Im Systemdialog abgelehnt: nichts zu tun.
			await UpdateDownloadInfoAsync();
		}
		catch (Exception ex)
		{
			Status = $"Fehler: {ex.Message}";
		}
	}

	private void OnDownloadStatusChanged(object? sender, DownloadStatus status)
	{
		var item = Albums.FirstOrDefault(a => a.Album.Id == status.Id);
		if (item is not null && status.Phase == DownloadPhase.Running)
		{
			MainThread.BeginInvokeOnMainThread(() => item.Subtitle = $"{BaseSubtitle(item.Album)} · lädt {status.ProgressText}");
		}
		else if (!status.IsActive)
		{
			MainThread.BeginInvokeOnMainThread(() => _ = UpdateDownloadInfoAsync());
		}
	}

	private async Task UpdateDownloadInfoAsync()
	{
		var downloaded = (await downloads.GetDownloadedAlbumsAsync()).ToDictionary(a => a.AlbumId, a => a.Tracks.Count);
		foreach (var item in Albums)
		{
			item.DownloadedCount = downloaded.GetValueOrDefault(item.Album.Id);
			item.Subtitle = item.DownloadedCount switch
			{
				0 => BaseSubtitle(item.Album),
				var n when n >= item.Album.SongCount => $"{BaseSubtitle(item.Album)} · heruntergeladen",
				var n => $"{BaseSubtitle(item.Album)} · {n}/{item.Album.SongCount} heruntergeladen",
			};
		}
	}

	private static string BaseSubtitle(SubsonicAlbum album) =>
		album.Year is { } year ? $"{year} · {album.SongCount} Titel" : $"{album.SongCount} Titel";

	private async Task LoadAsync(SubsonicArtist artist)
	{
		if (await account.GetClientAsync() is not { } client)
		{
			return;
		}

		try
		{
			IsLoading = true;
			var albums = await client.GetArtistAlbumsAsync(artist.Id);
			Albums.Clear();
			foreach (var album in albums.OrderBy(a => a.Year ?? int.MaxValue).ThenBy(a => a.Name))
			{
				var cover = album.CoverArt is { } coverArt ? client.GetCoverArtUri(coverArt, 160) : null;
				Albums.Add(new AlbumItem(album, cover, OpenAlbumAsync, ShowAlbumActionsAsync));
			}

			await UpdateDownloadInfoAsync();
			Status = "";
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
}
