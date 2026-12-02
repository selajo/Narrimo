using Bard.App.Controls;
using Bard.App.Services;
using Bard.Core.Audiobooks;
using Bard.Core.Downloads;
using Bard.Core.Library;
using Bard.Core.Models;
using Bard.Core.Playback;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Bard.App.Resources.Strings;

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

/// <summary>
/// Ein Album im Raster der Bibliothek und auf der Künstlerseite. Antippen öffnet es, lange drücken ändert das Cover.
/// </summary>
public partial class LocalAlbumItem(LocalAlbum album, Func<LocalAlbumItem, Task> open, CoverService covers) : ObservableObject
{
	public LocalAlbum Album { get; } = album;

	public string TrackCountText { get; } = Formats.TrackCount(album.Tracks.Count);

	/// <summary>
	/// Wird nach dem Laden der Liste im Hintergrund nachgereicht.
	/// </summary>
	[ObservableProperty]
	public partial ImageSource? Cover { get; set; }

	public bool Matches(string query) =>
		Album.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
		|| Album.Artist.Contains(query, StringComparison.CurrentCultureIgnoreCase);

	[RelayCommand]
	private Task OpenAsync() => open(this);

	/// <summary>
	/// Cover im Internet suchen oder ein Bild vom Gerät nehmen, eingebettet in alle Titel des Albums.
	/// </summary>
	/// <param name="alsoShow">Zusätzlich aufgerufen, z. B. damit die Albumseite das neue Cover gleich zeigt.</param>
	public Task ChangeCoverAsync(Action<ImageSource>? alsoShow = null) =>
		covers.ChangeAsync(new CoverTarget(
			Album.Title,
			Album.Artist,
			Album.Tracks.Select(t => t.StreamUri).ToList(),
			IsAudiobook: false,
			cover =>
			{
				// Gleich anzeigen statt auf Androids neues Vorschaubild zu warten.
				var source = ImageSource.FromStream(() => new MemoryStream(cover.Data));
				Cover = source;
				alsoShow?.Invoke(source);
			}));

	/// <summary>
	/// Lange drücken im Album-Raster.
	/// </summary>
	[RelayCommand]
	private Task ShowActionsAsync() => ChangeCoverAsync();
}

/// <summary>
/// Ein Künstler in der Bibliothek. Antippen öffnet seine Alben.
/// </summary>
public partial class LocalArtistItem(LocalArtist artist, IReadOnlyList<LocalAlbumItem> albums, Func<LocalArtistItem, Task> open) : ObservableObject
{
	public LocalArtist Artist { get; } = artist;

	public IReadOnlyList<LocalAlbumItem> Albums { get; } = albums;

	public string Initial { get; } = artist.Name[..1].ToUpperInvariant();

	/// <summary>
	/// Z. B. "2 Alben · 18 Titel".
	/// </summary>
	public string Summary { get; } = $"{Formats.AlbumCount(albums.Count)} · {Formats.TrackCount(artist.Tracks.Count())}";

	/// <summary>
	/// Cover des ersten Albums, das eins hat; solange es fehlt, ist <see cref="Initial"/> zu sehen.
	/// </summary>
	[ObservableProperty]
	public partial ImageSource? Cover { get; set; }

	[RelayCommand]
	private Task OpenAsync() => open(this);
}

/// <summary>
/// Was die Bibliothek gerade auflistet.
/// </summary>
public enum LibraryView
{
	Tracks,
	Artists,
	Albums,
}

public partial class LibraryViewModel : ObservableObject
{
	private static string PlayNextAction => AppResources.ActionPlayNext;
	private static string AddToPlaylistAction => AppResources.AddToPlaylist;
	private static string DeleteDownloadAction => AppResources.ActionDeleteDownload;
	private static string DeleteFileAction => AppResources.ActionDeleteFromDevice;

	/// <summary>
	/// Kantenlänge der Vorschaubilder in Pixeln. Reicht für das Album-Raster; die Titelliste nutzt dasselbe Bild.
	/// </summary>
	private const int CoverSize = 400;

	private readonly ILocalLibrary _library;
	private readonly IPlayer _player;
	private readonly AudiobookProgressTracker _tracker;
	private readonly DownloadManager _downloads;
	private readonly PlaylistService _playlists;
	private readonly CoverService _covers;
	private List<TrackItem> _allTracks = [];
	private List<LocalAlbumItem> _allAlbums = [];
	private List<LocalArtistItem> _allArtists = [];
	private CancellationTokenSource? _coverLoading;
	private bool _loaded;

	// Downloads sind dazugekommen oder gelöscht worden, während die Seite nicht zu sehen war: beim nächsten Anzeigen neu laden.
	private bool _stale;

	// Löscht die Bibliothek selbst eine Datei, nimmt sie den Titel schon selbst aus der Liste; kein Neuladen nötig.
	private bool _deletingOwnFile;

	public LibraryViewModel(ILocalLibrary library, IPlayer player, AudiobookProgressTracker tracker, DownloadManager downloads, PlaylistService playlists, CoverService covers)
	{
		_covers = covers;
		_library = library;
		_player = player;
		_tracker = tracker;
		_downloads = downloads;
		_playlists = playlists;
		_player.TrackChanged += (_, _) => MainThread.BeginInvokeOnMainThread(UpdateCurrentTrack);
		WeakReferenceMessenger.Default.Register<LibraryViewModel, LibraryOptionsChanged>(this, static (vm, _) => MainThread.BeginInvokeOnMainThread(vm.RegroupAlbums));
		// Die Nachricht kommt synchron aus DownloadManager.FilesChanged, deshalb ist _deletingOwnFile hier noch gesetzt.
		WeakReferenceMessenger.Default.Register<LibraryViewModel, LocalFilesChanged>(this, static (vm, _) =>
		{
			if (!vm._deletingOwnFile)
			{
				MainThread.BeginInvokeOnMainThread(vm.OnLocalFilesChanged);
			}
		});
	}

	/// <summary>
	/// Von der Seite gesetzt (OnAppearing bis OnDisappearing). Ist sie zu sehen, lädt sie bei neuen oder gelöschten
	/// Downloads sofort neu, sonst erst beim nächsten Anzeigen.
	/// </summary>
	public bool IsVisible { get; set; }

	private void OnLocalFilesChanged()
	{
		if (!_loaded)
		{
			return;
		}

		if (IsVisible)
		{
			_ = LoadAsync();
		}
		else
		{
			_stale = true;
		}
	}

	/// <summary>
	/// Nach einer geänderten Einstellung: Alben neu bilden und Cover der dabei neu entstandenen Alben nachladen.
	/// </summary>
	private void RegroupAlbums()
	{
		if (!_loaded)
		{
			return;
		}

		BuildGroups();
		ApplyFilter();
		_coverLoading?.Cancel();
		_coverLoading = new CancellationTokenSource();
		_ = LoadCoversAsync(_coverLoading.Token);
	}

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsTracksView), nameof(IsArtistsView), nameof(IsAlbumsView))]
	[NotifyCanExecuteChangedFor(nameof(PlayAllCommand), nameof(ShuffleCommand))]
	public partial LibraryView View { get; set; }

	public bool IsTracksView => View == LibraryView.Tracks;

	public bool IsArtistsView => View == LibraryView.Artists;

	public bool IsAlbumsView => View == LibraryView.Albums;

	/// <summary>
	/// Die angezeigten Titel, also nach <see cref="SearchText"/> gefiltert.
	/// </summary>
	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(PlayAllCommand), nameof(ShuffleCommand))]
	public partial List<TrackItem> Tracks { get; set; } = [];

	/// <summary>
	/// Die angezeigten Künstler, nach Name gefiltert.
	/// </summary>
	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(PlayAllCommand), nameof(ShuffleCommand))]
	public partial List<LocalArtistItem> Artists { get; set; } = [];

	/// <summary>
	/// Die angezeigten Alben, nach Album oder Künstler gefiltert.
	/// </summary>
	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(PlayAllCommand), nameof(ShuffleCommand))]
	public partial List<LocalAlbumItem> Albums { get; set; } = [];

	/// <summary>
	/// Kantenlänge der Cover im Album-Raster; die Seite setzt sie passend zur Bildschirmbreite.
	/// </summary>
	[ObservableProperty]
	public partial double AlbumCoverSize { get; set; } = 160;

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
	public Task EnsureLoadedAsync() => _loaded && !_stale ? Task.CompletedTask : LoadAsync();

	partial void OnSearchTextChanged(string value) => ApplyFilter();

	partial void OnViewChanged(LibraryView value) => ApplyFilter();

	[RelayCommand]
	private void ShowView(LibraryView view) => View = view;

	[RelayCommand]
	private async Task LoadAsync()
	{
		if (!await _library.RequestAccessAsync())
		{
			Status = "";
			EmptyText = AppResources.NoLocalMusicPermission;
			return;
		}

		try
		{
			IsLoading = true;
			var tracks = await _library.GetTracksAsync();
			_allTracks = tracks.Select(t => new TrackItem(t, PlayAsync, ShowActionsAsync)).ToList();
			_allAlbums = [];
			BuildGroups();
			ApplyFilter();
			UpdateCurrentTrack();
			_loaded = true;
			_stale = false;

			_coverLoading?.Cancel();
			_coverLoading = new CancellationTokenSource();
			_ = LoadCoversAsync(_coverLoading.Token);

			// Downloads, die die App nicht (mehr) kennt (z. B. nach einer Neuinstallation), gleich wieder aufnehmen,
			// damit Download-Übersicht und Subsonic-Seiten sie zeigen. Fehler stören die Bibliothek nicht.
			_ = Task.Run(async () =>
			{
				try
				{
					await _downloads.AdoptLocalFilesAsync(tracks);
				}
				catch (Exception)
				{
				}
			});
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

	[RelayCommand(CanExecute = nameof(HasTracks))]
	private Task PlayAllAsync() => PlayQueueAsync(VisibleTracks(), 0, shuffle: false);

	[RelayCommand(CanExecute = nameof(HasTracks))]
	private Task ShuffleAsync()
	{
		var queue = VisibleTracks();
		return PlayQueueAsync(queue, Random.Shared.Next(queue.Count), shuffle: true);
	}

	private bool HasTracks() => View switch
	{
		LibraryView.Artists => Artists.Count > 0,
		LibraryView.Albums => Albums.Count > 0,
		_ => Tracks.Count > 0,
	};

	/// <summary>
	/// Alles, was die aktuelle Ansicht zeigt – bei Künstlern und Alben in Album-Reihenfolge.
	/// </summary>
	private List<Track> VisibleTracks() => View switch
	{
		LibraryView.Artists => Artists.SelectMany(a => a.Artist.Tracks).ToList(),
		LibraryView.Albums => Albums.SelectMany(a => a.Album.Tracks).ToList(),
		_ => Tracks.Select(i => i.Track).ToList(),
	};

	private Task OpenArtistAsync(LocalArtistItem item) =>
		Shell.Current.GoToAsync(nameof(LocalArtistPage), new ShellNavigationQueryParameters { ["Artist"] = item });

	private Task OpenAlbumAsync(LocalAlbumItem item) =>
		Shell.Current.GoToAsync(nameof(LocalAlbumPage), new ShellNavigationQueryParameters { ["Album"] = item });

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
	}

	private async Task ShowActionsAsync(TrackItem item)
	{
		var deleteAction = item.IsBardDownload ? DeleteDownloadAction : DeleteFileAction;
		var action = await Dialogs.ChooseAsync(
			item.Track.Title,
			new SheetAction(PlayNextAction, Icons.PlaylistPlay),
			new SheetAction(AddToPlaylistAction, Icons.PlaylistAdd),
			new SheetAction(deleteAction, Icons.Delete, isDestructive: true));
		if (action == PlayNextAction)
		{
			await _player.PlayNextWithHintAsync(item.Track);
			return;
		}

		if (action == AddToPlaylistAction)
		{
			await _playlists.AddToPlaylistAsync([item.Track]);
			return;
		}

		if (action != deleteAction)
		{
			return;
		}

		try
		{
			// Bei fremden Dateien zeigt Android selbst einen Bestätigungsdialog.
			_deletingOwnFile = true;
			try
			{
				await _downloads.DeleteLocalFileAsync(item.Track.StreamUri);
			}
			finally
			{
				_deletingOwnFile = false;
			}

			_allTracks.Remove(item);
			BuildGroups();
			ApplyFilter();
		}
		catch (OperationCanceledException)
		{
			// Im Systemdialog abgelehnt: nichts zu tun.
		}
		catch (Exception ex)
		{
			Status = string.Format(AppResources.DeleteFailedWithError, ex.Message);
		}
	}

	/// <summary>
	/// Fasst die Titel zu Alben und Künstlern zusammen; schon geladene Cover bleiben erhalten.
	/// </summary>
	private void BuildGroups()
	{
		var covers = _allAlbums.Where(a => a.Cover is not null).ToDictionary(a => a.Album.Id, a => a.Cover);
		var albums = LibraryGrouper.GroupAlbums(_allTracks.Select(i => i.Track), LibraryOptions.MergeSingles);
		_allAlbums = albums.Select(a => new LocalAlbumItem(a, OpenAlbumAsync, _covers) { Cover = covers.GetValueOrDefault(a.Id) }).ToList();

		var albumItems = _allAlbums.ToDictionary(a => a.Album.Id);
		_allArtists = LibraryGrouper.GroupArtists(albums)
			.Select(artist =>
			{
				var items = artist.Albums.Select(a => albumItems[a.Id]).ToList();
				return new LocalArtistItem(artist, items, OpenArtistAsync) { Cover = items.FirstOrDefault(a => a.Cover is not null)?.Cover };
			})
			.ToList();
	}

	private void ApplyFilter()
	{
		var query = SearchText.Trim();
		var searching = query.Length > 0;
		Tracks = searching ? _allTracks.Where(i => i.Matches(query)).ToList() : [.. _allTracks];
		Artists = searching
			? _allArtists.Where(a => a.Artist.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList()
			: [.. _allArtists];
		Albums = searching ? _allAlbums.Where(a => a.Matches(query)).ToList() : [.. _allAlbums];

		if (searching)
		{
			Status = View switch
			{
				LibraryView.Artists => string.Format(AppResources.SearchCountArtists, Artists.Count, _allArtists.Count),
				LibraryView.Albums => string.Format(AppResources.SearchCountAlbums, Albums.Count, _allAlbums.Count),
				_ => string.Format(AppResources.SearchCountTracks, Tracks.Count, _allTracks.Count),
			};
			EmptyText = string.Format(AppResources.NoMatches, query);
		}
		else
		{
			Status = _allTracks.Count == 0 ? "" : View switch
			{
				LibraryView.Artists => Formats.ArtistCount(_allArtists.Count),
				LibraryView.Albums => Formats.AlbumCount(_allAlbums.Count),
				_ => $"{Formats.TrackCount(_allTracks.Count)} · {FormatTotal(_allTracks)}",
			};
			EmptyText = AppResources.NoLocalMusic;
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
	/// Titel eines Albums teilen sich meist das Cover, deshalb wird es nur einmal pro Album gelesen
	/// (aus dem ersten Titel, der eins hat) und an alle Titel des Albums und an den Künstler weitergereicht.
	/// </summary>
	private async Task LoadCoversAsync(CancellationToken cancellationToken)
	{
		var trackItems = _allTracks.ToDictionary(i => i.Track.Id);
		var artistOfAlbum = _allArtists
			.SelectMany(artist => artist.Albums.Select(album => (album, artist)))
			.ToDictionary(p => p.album, p => p.artist);
		try
		{
			foreach (var album in _allAlbums.ToList())
			{
				var cover = await _library.GetAlbumCoverAsync(album.Album.CoverTracks, CoverSize, cancellationToken);
				if (cover is null)
				{
					continue;
				}

				var source = ImageSource.FromStream(() => new MemoryStream(cover));
				album.Cover = source;
				foreach (var track in album.Album.Tracks)
				{
					if (trackItems.TryGetValue(track.Id, out var item))
					{
						item.Cover = source;
					}
				}

				if (artistOfAlbum.TryGetValue(album, out var artist))
				{
					artist.Cover ??= source;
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
		return total.TotalHours >= 1
			? string.Format(AppResources.DurationHoursMinutes, (int)total.TotalHours, total.Minutes)
			: string.Format(AppResources.DurationMinutes, total.Minutes);
	}
}
