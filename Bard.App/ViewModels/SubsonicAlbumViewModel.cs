using System.Collections.ObjectModel;
using Bard.App.Controls;
using Bard.App.Services;
using Bard.Core.Audiobooks;
using Bard.Core.Downloads;
using Bard.Core.Models;
using Bard.Core.Playback;
using Bard.Core.Subsonic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Bard.App.Resources.Strings;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein Titel in der Albumliste. Antippen und langes Drücken leiten an die Seite weiter
/// (die Befehle liegen am Eintrag, weil das TouchBehavior die Seite nicht erreicht).
/// </summary>
public partial class SongItem(
	SubsonicSong song,
	Track track,
	string number,
	string duration,
	Func<SongItem, Task> play,
	Func<SongItem, Task> showActions) : ObservableObject
{
	public SubsonicSong Song { get; } = song;

	public Track Track { get; } = track;

	public string Number { get; } = number;

	public string Duration { get; } = duration;

	[ObservableProperty]
	public partial bool IsDownloaded { get; set; }

	/// <summary>
	/// True, solange dieser Titel einzeln heruntergeladen wird (oder darauf wartet).
	/// </summary>
	[ObservableProperty]
	public partial bool IsDownloading { get; set; }

	/// <summary>
	/// Neben dem Lade-Kreis, z. B. "37 %" oder "wartet".
	/// </summary>
	[ObservableProperty]
	public partial string DownloadState { get; set; } = "";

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

public partial class SubsonicAlbumViewModel(
	SubsonicAccount account,
	IPlayer player,
	AudiobookProgressTracker tracker,
	DownloadManager downloads,
	IDownloadNotifications notifications,
	PlaylistService playlists) : ObservableObject, IQueryAttributable
{
	private static string PlayNextAction => AppResources.ActionPlayNext;
	private static string AddToPlaylistAction => AppResources.AddToPlaylist;
	private static string DownloadAction => AppResources.ActionDownload;
	private static string DeleteAction => AppResources.ActionDeleteDownload;

	private SubsonicAlbum? _album;
	private IReadOnlyList<SubsonicSong> _songs = [];

	public ObservableCollection<SongItem> Songs { get; } = [];

	[ObservableProperty]
	public partial string Title { get; set; } = "";

	[ObservableProperty]
	public partial string? Artist { get; set; }

	[ObservableProperty]
	public partial Uri? Cover { get; set; }

	/// <summary>
	/// Z. B. "2024 · 12 Titel · 48 min".
	/// </summary>
	[ObservableProperty]
	public partial string Info { get; set; } = "";

	[ObservableProperty]
	public partial string Status { get; set; } = "";

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	[ObservableProperty]
	public partial string DownloadText { get; set; } = AppResources.DownloadAlbum;

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(DownloadCommand))]
	public partial bool CanDownload { get; set; }

	[ObservableProperty]
	public partial bool IsDownloading { get; set; }

	/// <summary>
	/// 0 bis 1 für den Fortschrittsbalken unter dem Download-Knopf.
	/// </summary>
	[ObservableProperty]
	public partial double DownloadProgress { get; set; }

	/// <summary>
	/// Z. B. "3/12 Titel · 45,3 / 120,8 MB".
	/// </summary>
	[ObservableProperty]
	public partial string DownloadProgressText { get; set; } = "";

	/// <summary>
	/// True, wenn mindestens ein Titel des Albums heruntergeladen ist und gerade nichts lädt.
	/// </summary>
	[ObservableProperty]
	public partial bool CanDeleteDownload { get; set; }

	public async void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("Album", out var value) && value is SubsonicAlbum album)
		{
			Title = album.Name;
			Artist = album.Artist;
			Info = string.Join(" · ", new[]
			{
				album.Year?.ToString(),
				Formats.TrackCount(album.SongCount),
				album.Duration > 0 ? Formats.ShortDuration(TimeSpan.FromSeconds(album.Duration)) : null,
			}.Where(s => s is not null));
			await LoadAsync(album);
		}
	}

	/// <summary>
	/// Beim Anzeigen der Seite: Fortschritt laufender Downloads und den gerade gespielten Titel mitverfolgen.
	/// </summary>
	public void Attach()
	{
		downloads.StatusChanged += OnDownloadStatusChanged;
		player.TrackChanged += OnTrackChanged;
		UpdateCurrentTrack();
	}

	public void Detach()
	{
		downloads.StatusChanged -= OnDownloadStatusChanged;
		player.TrackChanged -= OnTrackChanged;
	}

	[RelayCommand]
	private Task PlayAllAsync() => Songs.Count == 0 ? Task.CompletedTask : PlayQueueAsync([.. Songs], 0, shuffle: false);

	[RelayCommand]
	private Task ShuffleAsync() => Songs.Count == 0 ? Task.CompletedTask : PlayQueueAsync([.. Songs], Random.Shared.Next(Songs.Count), shuffle: true);

	/// <summary>
	/// Spielt das ganze Album ab dem angetippten Titel – heruntergeladene Titel aus der lokalen Datei.
	/// </summary>
	private Task PlayAsync(SongItem item) => PlayQueueAsync([.. Songs], Songs.IndexOf(item));

	/// <param name="shuffle">Zufallswiedergabe ein- oder ausschalten; null lässt sie, wie sie ist.</param>
	private async Task PlayQueueAsync(IReadOnlyList<SongItem> songs, int startIndex, bool? shuffle = null)
	{
		var queue = new List<Track>();
		foreach (var song in songs)
		{
			queue.Add(await downloads.ResolveAsync(song.Track));
		}

		await tracker.StopTrackingAsync();
		if (shuffle is { } enabled)
		{
			await player.SetShuffleAsync(enabled);
		}

		await player.PlayAsync(queue, startIndex);
		await Shell.Current.GoToAsync(nameof(PlayerPage));
	}

	/// <summary>
	/// Knopf oben rechts: das ganze Album zu einer Playlist hinzufügen.
	/// </summary>
	[RelayCommand]
	private Task AddAlbumToPlaylistAsync() => playlists.AddToPlaylistAsync(Songs.Select(s => s.Track).ToList());

	private void OnTrackChanged(object? sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(UpdateCurrentTrack);

	private void UpdateCurrentTrack()
	{
		var currentId = player.CurrentTrack?.Id;
		foreach (var song in Songs)
		{
			song.IsCurrent = song.Track.Id == currentId;
		}
	}

	/// <summary>
	/// Langes Drücken auf einen Titel: als Nächstes abspielen, einzeln herunterladen oder den Download löschen.
	/// </summary>
	private async Task ShowSongActionsAsync(SongItem item)
	{
		var action = await Dialogs.ChooseAsync(
			item.Track.Title,
			new SheetAction(PlayNextAction, Icons.PlaylistPlay),
			new SheetAction(AddToPlaylistAction, Icons.PlaylistAdd),
			item.IsDownloaded ? new SheetAction(DeleteAction, Icons.Delete, isDestructive: true) : new SheetAction(DownloadAction, Icons.Download));

		if (action == PlayNextAction)
		{
			await player.PlayNextAsync(await downloads.ResolveAsync(item.Track));
		}
		else if (action == AddToPlaylistAction)
		{
			await playlists.AddToPlaylistAsync([item.Track]);
		}
		else if (action == DownloadAction && _album is not null && await account.GetClientAsync() is { } client)
		{
			await notifications.RequestPermissionAsync();
			_ = downloads.DownloadSongAsync(client, _album, item.Song);
		}
		else if (action == DeleteAction)
		{
			await DeleteAsync(() => downloads.DeleteTrackAsync(item.Track.Id));
		}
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

	[RelayCommand]
	private async Task DeleteDownloadAsync()
	{
		if (_album is null)
		{
			return;
		}

		var confirmed = await Dialogs.ConfirmAsync(
			AppResources.ConfirmDeleteDownloadTitle, string.Format(AppResources.ConfirmDeleteAlbumDownload, _album.Name), AppResources.Delete, isDestructive: true);
		if (confirmed)
		{
			await DeleteAsync(() => downloads.DeleteAlbumAsync(_album.Id));
		}
	}

	private async Task DeleteAsync(Func<Task> delete)
	{
		try
		{
			await delete();
			Status = "";
		}
		catch (OperationCanceledException)
		{
			// Im Systemdialog abgelehnt: nichts zu tun.
		}
		catch (Exception ex)
		{
			Status = string.Format(AppResources.DeleteFailedWithError, ex.Message);
		}

		await UpdateDownloadStateAsync();
	}

	private void OnDownloadStatusChanged(object? sender, DownloadStatus status)
	{
		if (status.Id == _album?.Id)
		{
			MainThread.BeginInvokeOnMainThread(() => ApplyDownloadStatus(status));
		}
		else if (Songs.FirstOrDefault(s => DownloadManager.SongJobId(s.Song.Id) == status.Id) is { } song)
		{
			MainThread.BeginInvokeOnMainThread(() =>
			{
				ApplySongStatus(song, status);
				if (status.IsActive)
				{
					return;
				}

				// Einzelner Titel dieses Albums ist fertig (oder abgebrochen): Häkchen aktualisieren.
				if (status.Phase == DownloadPhase.Failed)
				{
					Status = string.Format(AppResources.DownloadFailed, status.Error);
				}

				_ = UpdateDownloadStateAsync();
			});
		}
	}

	private void ApplyDownloadStatus(DownloadStatus status)
	{
		IsDownloading = status.IsActive;
		switch (status.Phase)
		{
			case DownloadPhase.Queued:
				CanDownload = false;
				CanDeleteDownload = false;
				DownloadText = AppResources.WaitingEllipsis;
				DownloadProgress = 0;
				DownloadProgressText = AppResources.WaitingForOtherDownload;
				break;
			case DownloadPhase.Running:
				CanDownload = false;
				CanDeleteDownload = false;
				DownloadText = AppResources.Downloading;
				DownloadProgress = status.Fraction;
				DownloadProgressText = Formats.DownloadProgress(status);
				break;
			case DownloadPhase.Failed:
				Status = string.Format(AppResources.DownloadFailed, status.Error);
				_ = UpdateDownloadStateAsync();
				break;
			default:
				_ = UpdateDownloadStateAsync();
				break;
		}
	}

	private static void ApplySongStatus(SongItem song, DownloadStatus status)
	{
		song.IsDownloading = status.IsActive;
		song.DownloadState = status.Phase == DownloadPhase.Queued ? AppResources.Waiting : $"{status.Fraction:P0}";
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
			// Läuft ein Einzel-Download schon (z. B. vor dem Öffnen der Seite gestartet), gleich anzeigen.
			if (downloads.GetStatus(DownloadManager.SongJobId(song.Song.Id)) is { } songStatus)
			{
				ApplySongStatus(song, songStatus);
			}
			else
			{
				song.IsDownloading = false;
			}

			song.IsDownloaded = await downloads.IsDownloadedAsync(song.Track.Id);
			if (song.IsDownloaded)
			{
				downloaded++;
			}
		}

		CanDeleteDownload = downloaded > 0;
		(DownloadText, CanDownload) = downloaded switch
		{
			_ when Songs.Count == 0 => (AppResources.DownloadAlbum, false),
			_ when downloaded == Songs.Count => (AppResources.Downloaded, false),
			0 => (AppResources.DownloadAlbum, true),
			_ => (string.Format(AppResources.DownloadRemaining, downloaded, Songs.Count), true),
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
				Songs.Add(new SongItem(song, client.ToTrack(song), song.Track?.ToString() ?? "", duration, PlayAsync, ShowSongActionsAsync));
			}

			UpdateCurrentTrack();
			await downloads.FillMissingMetadataAsync(album, _songs);
			await UpdateDownloadStateAsync();
			Status = "";
		}
		catch (Exception ex)
		{
			Status = Formats.Error(ex.Message);
		}
		finally
		{
			IsLoading = false;
		}
	}
}
