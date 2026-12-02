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
/// Ein Titel auf der lokalen Albumseite. Antippen spielt das Album ab diesem Titel.
/// </summary>
public partial class LocalAlbumTrackItem(Track track, string number, string? artist, Func<LocalAlbumTrackItem, Task> play, Func<LocalAlbumTrackItem, Task> showActions) : ObservableObject
{
	public Track Track { get; } = track;

	public string Number { get; } = number;

	/// <summary>
	/// Nur gesetzt, wenn der Titel von einem anderen Künstler als das Album ist (Sampler, Gastauftritte).
	/// </summary>
	public string? Artist { get; } = artist;

	public string DurationText { get; } = track.Duration is { } duration ? PlayerViewModel.Format(duration) : "";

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
/// Ein Album aus der lokalen Bibliothek, Titel in Album-Reihenfolge.
/// </summary>
public partial class LocalAlbumViewModel(ILocalLibrary library, IPlayer player, AudiobookProgressTracker tracker, PlaylistService playlists, LocalCoverWriter coverWriter)
	: ObservableObject, IQueryAttributable
{
	private LocalAlbumItem? _item;

	private static string PlayNextAction => AppResources.ActionPlayNext;
	private static string AddToPlaylistAction => AppResources.AddToPlaylist;

	/// <summary>
	/// Kantenlänge des großen Covers in Pixeln (200 dp auf einem Bildschirm mit hoher Dichte).
	/// </summary>
	private const int CoverSize = 600;

	[ObservableProperty]
	public partial List<LocalAlbumTrackItem> Tracks { get; set; } = [];

	[ObservableProperty]
	public partial string Title { get; set; } = "";

	[ObservableProperty]
	public partial string Artist { get; set; } = "";

	/// <summary>
	/// Z. B. "11 Titel · 43 min".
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
		if (!query.TryGetValue("Album", out var value) || value is not LocalAlbumItem item)
		{
			return;
		}

		_item = item;
		var album = item.Album;
		Title = album.Title;
		Artist = album.Artist;
		Summary = $"{item.TrackCountText} · {Formats.ShortDuration(album.Duration)}";
		var useTags = TagNumbersFitOrder(album.Tracks);
		Tracks = album.Tracks
			.Select((t, i) => new LocalAlbumTrackItem(
				t,
				(useTags ? t.TrackNumber ?? i + 1 : i + 1).ToString(),
				t.Artist is { } artist && !artist.Equals(album.Artist, StringComparison.CurrentCultureIgnoreCase) ? artist : null,
				PlayAsync,
				ShowActionsAsync))
			.ToList();
		UpdateCurrentTrack();

		// Erst das kleine Cover aus der Liste, dann ein schärferes nachladen.
		Cover = item.Cover;
		try
		{
			if (await library.GetAlbumCoverAsync(album.CoverTracks, CoverSize) is { } cover)
			{
				Cover = ImageSource.FromStream(() => new MemoryStream(cover));
			}
		}
		catch (Exception)
		{
			// Dann bleibt das kleine Cover.
		}
	}

	[RelayCommand]
	private Task PlayAllAsync() => Tracks.Count == 0 ? Task.CompletedTask : PlayQueueAsync(0, shuffle: false);

	[RelayCommand]
	private Task ShuffleAsync() => Tracks.Count == 0 ? Task.CompletedTask : PlayQueueAsync(Random.Shared.Next(Tracks.Count), shuffle: true);

	private Task PlayAsync(LocalAlbumTrackItem item) => PlayQueueAsync(Tracks.IndexOf(item));

	/// <param name="shuffle">Zufallswiedergabe ein- oder ausschalten; null lässt sie, wie sie ist.</param>
	private async Task PlayQueueAsync(int startIndex, bool? shuffle = null)
	{
		await tracker.StopTrackingAsync();
		if (shuffle is { } enabled)
		{
			await player.SetShuffleAsync(enabled);
		}

		await player.PlayAsync(Tracks.Select(t => t.Track).ToList(), startIndex);
	}

	/// <summary>
	/// Knopf oben rechts: das ganze Album zu einer Playlist hinzufügen.
	/// </summary>
	[RelayCommand]
	private Task AddAlbumToPlaylistAsync() => playlists.AddToPlaylistAsync(Tracks.Select(t => t.Track).ToList());

	/// <summary>
	/// Knopf oben rechts: im Internet ein Cover suchen und in die Dateien des Albums einbetten.
	/// </summary>
	[RelayCommand]
	private Task SearchCoverAsync()
	{
		if (_item is null)
		{
			return Task.CompletedTask;
		}

		return Shell.Current.GoToAsync(nameof(CoverSearchPage), new Dictionary<string, object>
		{
			["Album"] = _item.Album.Title,
			["Artist"] = _item.Album.Artist,
			["Apply"] = new Func<CoverImage, Task<bool>>(ApplyCoverAsync),
		});
	}

	/// <returns>True, wenn das Cover in mindestens einer Datei gelandet ist.</returns>
	private async Task<bool> ApplyCoverAsync(CoverImage cover)
	{
		var files = Tracks.Select(t => t.Track.StreamUri).ToList();
		var result = await coverWriter.EmbedAsync(files, cover);
		if (result.Embedded == 0)
		{
			await Dialogs.AlertAsync(
				AppResources.CoverNotSavedTitle,
				result.Denied > 0 ? AppResources.CoverWriteDenied : AppResources.CoverUnsupportedFiles);
			return false;
		}

		// Gleich anzeigen, hier und im Album-Raster der Bibliothek, statt auf Androids neues Vorschaubild zu warten.
		var source = ImageSource.FromStream(() => new MemoryStream(cover.Data));
		Cover = source;
		if (_item is not null)
		{
			_item.Cover = source;
		}

		if (result.Denied > 0)
		{
			await Dialogs.AlertAsync(AppResources.CoverNotSavedTitle, string.Format(AppResources.CoverPartiallySaved, result.Embedded, files.Count));
		}
		else
		{
			await PlaylistService.ToastAsync(AppResources.CoverSaved);
		}

		return true;
	}

	private async Task ShowActionsAsync(LocalAlbumTrackItem item)
	{
		var action = await Dialogs.ChooseAsync(
			item.Track.Title,
			new SheetAction(PlayNextAction, Icons.PlaylistPlay),
			new SheetAction(AddToPlaylistAction, Icons.PlaylistAdd));
		if (action == PlayNextAction)
		{
			await player.PlayNextWithHintAsync(item.Track);
		}
		else if (action == AddToPlaylistAction)
		{
			await playlists.AddToPlaylistAsync([item.Track]);
		}
	}

	/// <summary>
	/// Die Titelnummern aus den Tags passen, solange sie je CD aufsteigen. Bei eingeordneten Singles
	/// (Einstellung "Singles ins Album einsortieren") stünde dort sonst mitten im Album eine 1.
	/// </summary>
	private static bool TagNumbersFitOrder(IReadOnlyList<Track> tracks) =>
		tracks.Zip(tracks.Skip(1)).All(p =>
			(p.First.DiscNumber ?? 1) != (p.Second.DiscNumber ?? 1)
			|| (p.First.TrackNumber is { } a && p.Second.TrackNumber is { } b && a < b)
			|| p.Second.TrackNumber is null);

	private void OnTrackChanged(object? sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(UpdateCurrentTrack);

	private void UpdateCurrentTrack()
	{
		var currentId = player.CurrentTrack?.Id;
		foreach (var item in Tracks)
		{
			item.IsCurrent = item.Track.Id == currentId;
		}
	}
}
