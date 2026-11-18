using System.Collections.ObjectModel;
using Bard.App.Services;
using Bard.Core.Downloads;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein heruntergeladenes Album in der Übersicht. Antippen öffnet es, langes Drücken bietet Löschen an.
/// </summary>
public partial class DownloadedAlbumItem(DownloadedAlbum album, Func<DownloadedAlbumItem, Task> open, Func<DownloadedAlbumItem, Task> delete)
{
	public DownloadedAlbum Album { get; } = album;

	public string Subtitle { get; } =
		$"{album.Artist ?? "Unbekannt"} · {album.Tracks.Count} Titel · {DownloadsViewModel.FormatSize(album.SizeBytes)}";

	[RelayCommand]
	private Task OpenAsync() => open(this);

	[RelayCommand]
	private Task DeleteAsync() => delete(this);
}

public partial class DownloadsViewModel(DownloadManager downloads) : ObservableObject
{
	public ObservableCollection<DownloadedAlbumItem> Albums { get; } = [];

	[ObservableProperty]
	public partial string Summary { get; set; } = "";

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	public static string FormatSize(long bytes) =>
		bytes >= 1024L * 1024 * 1024 ? $"{bytes / 1024d / 1024 / 1024:0.0} GB" : $"{bytes / 1024d / 1024:0.0} MB";

	[RelayCommand]
	public async Task LoadAsync()
	{
		try
		{
			IsLoading = true;
			var albums = await downloads.GetDownloadedAlbumsAsync();
			Albums.Clear();
			foreach (var album in albums)
			{
				Albums.Add(new DownloadedAlbumItem(album, OpenAlbumAsync, DeleteAlbumAsync));
			}

			Summary = albums.Count == 0
				? "Noch nichts heruntergeladen. Lange auf ein Album oder einen Titel drücken, um ihn herunterzuladen."
				: $"{albums.Count} Alben · {albums.Sum(a => a.Tracks.Count)} Titel · {FormatSize(albums.Sum(a => a.SizeBytes))}";
		}
		catch (Exception ex)
		{
			Summary = $"Fehler: {ex.Message}";
		}
		finally
		{
			IsLoading = false;
		}
	}

	// Offline-Ansicht: zeigt nur, was auf dem Gerät liegt, ohne den Server zu fragen.
	private Task OpenAlbumAsync(DownloadedAlbumItem item) =>
		Shell.Current.GoToAsync(nameof(DownloadedAlbumPage), new ShellNavigationQueryParameters { ["AlbumId"] = item.Album.AlbumId });

	private async Task DeleteAlbumAsync(DownloadedAlbumItem item)
	{
		var confirmed = await Dialogs.ConfirmAsync(
			"Download löschen?", $"„{item.Album.Name}“ ({item.Subtitle}) wird vom Gerät gelöscht.", "Löschen", isDestructive: true);
		if (!confirmed)
		{
			return;
		}

		try
		{
			await downloads.DeleteAlbumAsync(item.Album.AlbumId);
		}
		catch (OperationCanceledException)
		{
			// Im Systemdialog abgelehnt: nichts zu tun.
		}
		catch (Exception ex)
		{
			await Dialogs.AlertAsync("Löschen fehlgeschlagen", ex.Message);
		}

		await LoadAsync();
	}
}
