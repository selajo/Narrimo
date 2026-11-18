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

	public string Subtitle { get; } = album.Year is { } year ? $"{year} · {album.SongCount} Titel" : $"{album.SongCount} Titel";

	/// <summary>
	/// Z. B. "3/12 heruntergeladen" oder "lädt 40 %"; leer, wenn nichts heruntergeladen ist.
	/// </summary>
	[ObservableProperty]
	public partial string DownloadInfo { get; set; } = "";

	/// <summary>
	/// True, wenn alle Titel heruntergeladen sind (Häkchen auf dem Cover).
	/// </summary>
	[ObservableProperty]
	public partial bool IsDownloaded { get; set; }

	[RelayCommand]
	private Task OpenAsync() => open(this);

	[RelayCommand]
	private Task ShowActionsAsync() => showActions(this);
}

public partial class SubsonicArtistViewModel(
	SubsonicAccount account,
	IPlayer player,
	AudiobookProgressTracker tracker,
	DownloadManager downloads,
	IDownloadNotifications notifications) : ObservableObject, IQueryAttributable
{
	private const string DownloadAction = "Album herunterladen";
	private const string DeleteAction = "Download löschen";

	public ObservableCollection<AlbumItem> Albums { get; } = [];

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Initial))]
	public partial string Title { get; set; } = "";

	/// <summary>
	/// Künstlerbild vom Server; solange es lädt (oder fehlt), ist <see cref="Initial"/> zu sehen.
	/// </summary>
	[ObservableProperty]
	public partial Uri? Image { get; set; }

	public string Initial => Title.Length > 0 ? Title[..1].ToUpperInvariant() : "";

	[ObservableProperty]
	public partial string AlbumCountText { get; set; } = "";

	/// <summary>
	/// Kantenlänge der Cover im Album-Raster; die Seite setzt sie passend zur Bildschirmbreite.
	/// </summary>
	[ObservableProperty]
	public partial double AlbumCoverSize { get; set; } = 160;

	[ObservableProperty]
	public partial string Status { get; set; } = "";

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	public async void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("Artist", out var value) && value is SubsonicArtist artist)
		{
			Title = artist.Name;
			AlbumCountText = artist.AlbumCount == 1 ? "1 Album" : $"{artist.AlbumCount} Alben";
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

	[RelayCommand]
	private Task PlayAllAsync() => PlayArtistAsync(shuffle: false);

	[RelayCommand]
	private Task ShuffleAsync() => PlayArtistAsync(shuffle: true);

	/// <summary>
	/// Spielt alle Alben nacheinander (oder alle Titel gemischt) – heruntergeladene Titel aus der lokalen Datei.
	/// </summary>
	private async Task PlayArtistAsync(bool shuffle)
	{
		if (Albums.Count == 0 || await account.GetClientAsync() is not { } client)
		{
			return;
		}

		try
		{
			IsLoading = true;
			var queue = new List<Track>();
			foreach (var item in Albums)
			{
				var songs = (await client.GetAlbumSongsAsync(item.Album.Id))
					.OrderBy(s => s.DiscNumber ?? 1)
					.ThenBy(s => s.Track ?? int.MaxValue);
				foreach (var song in songs)
				{
					queue.Add(await downloads.ResolveAsync(client.ToTrack(song)));
				}
			}

			if (shuffle)
			{
				Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(queue));
			}

			await tracker.StopTrackingAsync();
			await player.PlayAsync(queue);
			await Shell.Current.GoToAsync(nameof(PlayerPage));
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

	private Task OpenAlbumAsync(AlbumItem item) =>
		Shell.Current.GoToAsync(nameof(SubsonicAlbumPage), new ShellNavigationQueryParameters { ["Album"] = item.Album });

	private async Task ShowAlbumActionsAsync(AlbumItem item)
	{
		List<SheetAction> actions = [];
		if (item.DownloadedCount < item.Album.SongCount)
		{
			actions.Add(new SheetAction(DownloadAction, Icons.Download));
		}

		if (item.DownloadedCount > 0)
		{
			actions.Add(new SheetAction(DeleteAction, Icons.Delete, isDestructive: true));
		}

		var action = await Dialogs.ChooseAsync(item.Album.Name, [.. actions]);
		try
		{
			if (action == DownloadAction && await account.GetClientAsync() is { } client)
			{
				await notifications.RequestPermissionAsync();
				var songs = await client.GetAlbumSongsAsync(item.Album.Id);
				_ = downloads.DownloadAlbumAsync(client, item.Album, songs);
			}
			else if (action == DeleteAction
				&& await Dialogs.ConfirmAsync("Download löschen?", $"Alle heruntergeladenen Titel von „{item.Album.Name}“ werden vom Gerät gelöscht.", "Löschen", isDestructive: true))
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
		// Auch einzelne Titel melden ihr Album, damit die Karte im Raster den Fortschritt zeigt.
		var item = Albums.FirstOrDefault(a => a.Album.Id == status.AlbumId);
		if (item is not null && status.IsActive)
		{
			MainThread.BeginInvokeOnMainThread(() => item.DownloadInfo = ActiveInfo(status));
		}
		else if (!status.IsActive)
		{
			MainThread.BeginInvokeOnMainThread(() => _ = UpdateDownloadInfoAsync());
		}
	}

	private static string ActiveInfo(DownloadStatus status) => (status.Phase, status.IsSongJob) switch
	{
		(DownloadPhase.Queued, _) => "wartet auf Download",
		(_, true) => $"lädt Titel · {status.Fraction:P0}",
		_ => $"lädt {status.Fraction:P0}",
	};

	private async Task UpdateDownloadInfoAsync()
	{
		var downloaded = (await downloads.GetDownloadedAlbumsAsync()).ToDictionary(a => a.AlbumId, a => a.Tracks.Count);
		foreach (var item in Albums)
		{
			item.DownloadedCount = downloaded.GetValueOrDefault(item.Album.Id);
			item.IsDownloaded = item.DownloadedCount >= item.Album.SongCount;
			item.DownloadInfo = item.DownloadedCount switch
			{
				0 => "",
				var n when n >= item.Album.SongCount => "Heruntergeladen",
				var n => $"{n}/{item.Album.SongCount} heruntergeladen",
			};
		}

		// Laufende Downloads (z. B. vor dem Öffnen der Seite gestartet) haben Vorrang.
		foreach (var active in downloads.ActiveDownloads)
		{
			if (Albums.FirstOrDefault(a => a.Album.Id == active.AlbumId) is { } item)
			{
				item.DownloadInfo = ActiveInfo(active);
			}
		}
	}

	private async Task LoadAsync(SubsonicArtist artist)
	{
		if (await account.GetClientAsync() is not { } client)
		{
			return;
		}

		try
		{
			IsLoading = true;
			Image = artist.CoverArt is { } artistArt ? client.GetCoverArtUri(artistArt, 400) : null;
			var albums = await client.GetArtistAlbumsAsync(artist.Id);
			Albums.Clear();
			foreach (var album in albums.OrderBy(a => a.Year ?? int.MaxValue).ThenBy(a => a.Name))
			{
				var cover = album.CoverArt is { } coverArt ? client.GetCoverArtUri(coverArt, 480) : null;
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
