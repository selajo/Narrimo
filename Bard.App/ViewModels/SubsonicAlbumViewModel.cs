using System.Collections.ObjectModel;
using Bard.App.Services;
using Bard.Core.Audiobooks;
using Bard.Core.Downloads;
using Bard.Core.Models;
using Bard.Core.Playback;
using Bard.Core.Subsonic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

public sealed record SongItem(Track Track, string Number, string Duration);

public partial class SubsonicAlbumViewModel(
	SubsonicAccount account,
	IPlayer player,
	AudiobookProgressTracker tracker,
	DownloadManager downloads,
	IDownloadNotifications notifications) : ObservableObject, IQueryAttributable
{
	private SubsonicAlbum? _album;
	private IReadOnlyList<SubsonicSong> _songs = [];

	public ObservableCollection<SongItem> Songs { get; } = [];

	[ObservableProperty]
	public partial string Title { get; set; } = "";

	[ObservableProperty]
	public partial string? Artist { get; set; }

	[ObservableProperty]
	public partial Uri? Cover { get; set; }

	[ObservableProperty]
	public partial string Status { get; set; } = "";

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	[ObservableProperty]
	public partial string DownloadText { get; set; } = "Album herunterladen";

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
	public partial bool CanDownload { get; set; }

	[ObservableProperty]
	public partial bool IsDownloading { get; set; }

	public async void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("Album", out var value) && value is SubsonicAlbum album)
		{
			Title = album.Name;
			Artist = album.Artist;
			await LoadAsync(album);
		}
	}

	/// <summary>
	/// Beim Anzeigen der Seite: Fortschritt laufender Downloads mitverfolgen.
	/// </summary>
	public void Attach() => downloads.StatusChanged += OnDownloadStatusChanged;

	public void Detach() => downloads.StatusChanged -= OnDownloadStatusChanged;

	/// <summary>
	/// Spielt das ganze Album ab dem angetippten Titel – heruntergeladene Titel aus der lokalen Datei.
	/// </summary>
	[RelayCommand]
	private async Task PlayAsync(SongItem item)
	{
		var index = Songs.IndexOf(item);
		var queue = new List<Track>();
		foreach (var song in Songs)
		{
			queue.Add(await downloads.ResolveAsync(song.Track));
		}

		await tracker.StopTrackingAsync();
		await player.PlayAsync(queue, index);
		await Shell.Current.GoToAsync(nameof(PlayerPage));
	}

	/// <summary>
	/// Startet den Download; Fortschritt und Ende kommen über <see cref="DownloadManager.StatusChanged"/>.
	/// </summary>
	[RelayCommand(CanExecute = nameof(CanDownload))]
	private async Task DownloadAsync()
	{
		if (_album is null || await account.GetClientAsync() is not { } client)
		{
			return;
		}

		CanDownload = false;
		Status = "";
		await notifications.RequestPermissionAsync();
		_ = downloads.DownloadAlbumAsync(client, _album, _songs);
	}

	[RelayCommand]
	private void CancelDownload()
	{
		if (_album is not null)
		{
			downloads.Cancel(_album.Id);
		}
	}

	private void OnDownloadStatusChanged(object? sender, DownloadStatus status)
	{
		if (status.AlbumId == _album?.Id)
		{
			MainThread.BeginInvokeOnMainThread(() => ApplyDownloadStatus(status));
		}
	}

	private void ApplyDownloadStatus(DownloadStatus status)
	{
		IsDownloading = status.IsActive;
		switch (status.Phase)
		{
			case DownloadPhase.Queued:
				CanDownload = false;
				DownloadText = "Wartet auf anderen Download …";
				break;
			case DownloadPhase.Running:
				CanDownload = false;
				DownloadText = $"Lädt herunter … {status.ProgressText}";
				break;
			case DownloadPhase.Failed:
				Status = $"Download fehlgeschlagen: {status.Error}";
				_ = UpdateDownloadStateAsync();
				break;
			default:
				_ = UpdateDownloadStateAsync();
				break;
		}
	}

	private async Task UpdateDownloadStateAsync()
	{
		if (_album is not null && downloads.GetStatus(_album.Id) is { } active)
		{
			ApplyDownloadStatus(active);
			return;
		}

		var downloaded = 0;
		foreach (var song in Songs)
		{
			if (await downloads.IsDownloadedAsync(song.Track.Id))
			{
				downloaded++;
			}
		}

		(DownloadText, CanDownload) = downloaded switch
		{
			_ when Songs.Count == 0 => ("Album herunterladen", false),
			_ when downloaded == Songs.Count => ("Heruntergeladen ✓", false),
			0 => ("Album herunterladen", true),
			_ => ($"Rest herunterladen ({downloaded}/{Songs.Count} vorhanden)", true),
		};
	}

	private async Task LoadAsync(SubsonicAlbum album)
	{
		if (await account.GetClientAsync() is not { } client)
		{
			return;
		}

		try
		{
			IsLoading = true;
			Cover = album.CoverArt is { } coverArt ? client.GetCoverArtUri(coverArt, 512) : null;

			_album = album;
			_songs = (await client.GetAlbumSongsAsync(album.Id))
				.OrderBy(s => s.DiscNumber ?? 1)
				.ThenBy(s => s.Track ?? int.MaxValue)
				.ToList();
			Songs.Clear();
			foreach (var song in _songs)
			{
				var duration = song.Duration is { } seconds ? TimeSpan.FromSeconds(seconds).ToString(@"m\:ss") : "";
				Songs.Add(new SongItem(client.ToTrack(song), song.Track?.ToString() ?? "", duration));
			}

			await UpdateDownloadStateAsync();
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
