using System.Collections.ObjectModel;
using Bard.App.Controls;
using Bard.App.Resources.Strings;
using Bard.App.Services;
using Bard.Core.Audiobooks;
using Bard.Core.Library;
using Bard.Core.Models;
using Bard.Core.Playback;
using Bard.Core.Playlists;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein Titel auf der Playlist-Seite. Antippen spielt die Playlist ab hier, der Knopf rechts öffnet die Aktionen
/// (langes Drücken ist dem Umsortieren vorbehalten).
/// </summary>
public partial class PlaylistTrackItem(PlaylistEntry entry, Track? track, Func<PlaylistTrackItem, Task> play, Func<PlaylistTrackItem, Task> showActions)
	: ObservableObject
{
	public PlaylistEntry Entry { get; } = entry;

	/// <summary>
	/// Der abspielbare Titel; null, wenn er gerade nicht verfügbar ist (Datei gelöscht, kein Server).
	/// </summary>
	public Track? Track { get; } = track;

	public bool IsAvailable => Track is not null;

	public string Subtitle { get; } = track is null
		? AppResources.TrackUnavailable
		: string.Join(" · ", new[] { entry.Artist, entry.Album }.Where(s => !string.IsNullOrWhiteSpace(s)));

	public string DurationText { get; } = entry.Duration is { } duration ? PlayerViewModel.Format(duration) : "";

	/// <summary>
	/// Vom Server oder aus der Datei; wird im Hintergrund nachgereicht.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNoCover))]
	public partial ImageSource? Cover { get; set; }

	public bool HasNoCover => Cover is null;

	[ObservableProperty]
	public partial bool IsCurrent { get; set; }

	[RelayCommand]
	private Task PlayAsync() => play(this);

	[RelayCommand]
	private Task ShowActionsAsync() => showActions(this);
}

/// <summary>
/// Eine Playlist: abspielen, umsortieren (lange drücken und ziehen), Titel entfernen, umbenennen, teilen, exportieren, löschen.
/// </summary>
public partial class PlaylistViewModel(
	PlaylistService playlists,
	PlaylistCoverService covers,
	ILocalLibrary library,
	IPlayer player,
	AudiobookProgressTracker tracker) : ObservableObject, IQueryAttributable
{
	private const int CoverSize = 160;

	private Playlist? _playlist;
	private CancellationTokenSource? _coverLoading;
	private bool _orderChanged;

	public ObservableCollection<PlaylistTrackItem> Tracks { get; } = [];

	[ObservableProperty]
	public partial string Title { get; set; } = "";

	/// <summary>
	/// Z. B. "12 Titel · 43 min" oder "12 Titel · 43 min · 2 nicht verfügbar".
	/// </summary>
	[ObservableProperty]
	public partial string Summary { get; set; } = "";

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	/// <summary>
	/// Automatisches Cover, dasselbe wie auf der angetippten Kachel; Antippen würfelt neu.
	/// </summary>
	[ObservableProperty]
	public partial IReadOnlyList<ImageSource>? Covers { get; set; }

	/// <summary>
	/// Album-Mosaik oder Titelbild.
	/// </summary>
	[ObservableProperty]
	public partial PlaylistCoverStyle CoverStyle { get; set; }

	/// <summary>
	/// Variante des Titelbilds.
	/// </summary>
	[ObservableProperty]
	public partial int CoverVariant { get; set; }

	/// <summary>
	/// Farben aus den Album-Covern für das Titelbild.
	/// </summary>
	[ObservableProperty]
	public partial IReadOnlyList<Hsl>? Palette { get; set; }

	/// <summary>
	/// True, sobald die Titel geladen sind; vorher zeigt die leere Liste noch keinen Hinweis.
	/// </summary>
	[ObservableProperty]
	public partial bool IsLoaded { get; set; }

	public async void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("PlaylistId", out var value) && value is int id)
		{
			Covers = covers.GetLast(id);
			Palette = covers.GetLastPalette(id);
			_playlist = await playlists.Store.GetAsync(id);
			Title = _playlist?.Name ?? "";
			CoverStyle = _playlist?.CoverStyle ?? PlaylistCoverStyle.Mosaic;
			CoverVariant = _playlist?.CoverVariant ?? 0;
			await LoadAsync();
			if (Covers is null)
			{
				await ShuffleMosaicAsync();
			}

			await UpdatePaletteAsync();
		}
	}

	/// <summary>
	/// Beim Anzeigen der Seite: den gerade gespielten Titel mitverfolgen.
	/// </summary>
	public void Attach()
	{
		player.TrackChanged += OnTrackChanged;
		UpdateCurrentTrack();
	}

	public void Detach() => player.TrackChanged -= OnTrackChanged;

	[RelayCommand]
	private async Task LoadAsync()
	{
		if (_playlist is null)
		{
			return;
		}

		try
		{
			IsLoading = true;
			var entries = await playlists.Store.GetEntriesAsync(_playlist.Id);
			var tracks = await playlists.ResolveAsync(entries);
			Tracks.Clear();
			for (var i = 0; i < entries.Count; i++)
			{
				Tracks.Add(new PlaylistTrackItem(entries[i], tracks[i], PlayAsync, ShowActionsAsync));
			}

			UpdateSummary();
			UpdateCurrentTrack();

			_coverLoading?.Cancel();
			_coverLoading = new CancellationTokenSource();
			_ = LoadCoversAsync(Tracks.ToList(), _coverLoading.Token);
		}
		catch (Exception ex)
		{
			Summary = Formats.Error(ex.Message);
		}
		finally
		{
			IsLoading = false;
			IsLoaded = true;
		}
	}

	/// <summary>
	/// Antippen des großen Covers: beim Mosaik neue zufällige Alben, beim Titelbild die nächste Farbvariante.
	/// </summary>
	[RelayCommand]
	private async Task ShuffleCoverAsync()
	{
		if (_playlist?.CoverStyle == PlaylistCoverStyle.Generated)
		{
			await playlists.NextCoverVariantAsync(_playlist);

			// Neue Variante wählt auch andere Alben für die Farben; erst die Farben holen, dann umschalten, damit es nicht zweimal wechselt.
			await UpdatePaletteAsync();
			CoverVariant = _playlist.CoverVariant;
		}
		else
		{
			await ShuffleMosaicAsync();
		}
	}

	/// <summary>
	/// Beim Titelbild die Farben aus den Album-Covern der Playlist holen.
	/// </summary>
	private async Task UpdatePaletteAsync()
	{
		if (_playlist is not { CoverStyle: PlaylistCoverStyle.Generated })
		{
			return;
		}

		try
		{
			Palette = await covers.GetPaletteAsync(_playlist, Tracks.Select(t => t.Entry).ToList());
		}
		catch (Exception)
		{
			// Dann bleiben die bisherigen Farben.
		}
	}

	/// <summary>
	/// Neue zufällige Alben für das Mosaik. Auch bei einem Titelbild gemerkt, falls zurück auf das Mosaik gewechselt wird.
	/// </summary>
	private async Task ShuffleMosaicAsync()
	{
		if (_playlist is null)
		{
			return;
		}

		try
		{
			Covers = await covers.ShuffleAsync(_playlist.Id, Tracks.Select(t => t.Entry).ToList());
		}
		catch (Exception)
		{
			// Dann bleibt das bisherige Cover.
		}
	}

	[RelayCommand]
	private Task PlayAllAsync() => PlayFromAsync(null, shuffle: false);

	[RelayCommand]
	private Task ShuffleAsync() => PlayFromAsync(null, shuffle: true);

	private Task PlayAsync(PlaylistTrackItem item) => PlayFromAsync(item, shuffle: null);

	/// <summary>
	/// Spielt alle verfügbaren Titel; ab <paramref name="start"/>, sonst vom Anfang bzw. bei Zufall von irgendwo.
	/// </summary>
	/// <param name="shuffle">Zufallswiedergabe ein- oder ausschalten; null lässt sie, wie sie ist.</param>
	private async Task PlayFromAsync(PlaylistTrackItem? start, bool? shuffle)
	{
		if (start is { IsAvailable: false })
		{
			await PlaylistService.ToastAsync(AppResources.TrackUnavailableHint);
			return;
		}

		var available = Tracks.Where(t => t.IsAvailable).ToList();
		if (available.Count == 0)
		{
			await PlaylistService.ToastAsync(AppResources.PlaylistNothingToPlay);
			return;
		}

		var startIndex = start is not null ? available.IndexOf(start) : shuffle == true ? Random.Shared.Next(available.Count) : 0;
		await tracker.StopTrackingAsync();
		if (shuffle is { } enabled)
		{
			await player.SetShuffleAsync(enabled);
		}

		await player.PlayAsync(available.Select(t => t.Track!).ToList(), startIndex);
	}

	/// <summary>
	/// Knopf oben rechts: Umbenennen, Teilen, Exportieren, Löschen.
	/// </summary>
	[RelayCommand]
	private async Task ShowMenuAsync()
	{
		if (_playlist is null)
		{
			return;
		}

		var rename = new SheetAction(AppResources.Rename, Icons.Edit);
		var cover = new SheetAction(AppResources.ChangeCover, Icons.Image);
		var share = new SheetAction(AppResources.Share, Icons.Share);
		var export = new SheetAction(AppResources.SaveAsM3u, Icons.SaveAlt);
		var delete = new SheetAction(AppResources.DeletePlaylist, Icons.Delete, isDestructive: true);

		var chosen = await Dialogs.ChooseActionAsync(_playlist.Name, [rename, cover, share, export, delete]);
		if (chosen == rename)
		{
			if (await playlists.RenameAsync(_playlist) is { } name)
			{
				Title = name;
			}
		}
		else if (chosen == cover)
		{
			if (await playlists.ChooseCoverAsync(_playlist))
			{
				await UpdatePaletteAsync();
				CoverStyle = _playlist.CoverStyle;
			}
		}
		else if (chosen == share)
		{
			await playlists.ShareAsync(_playlist);
		}
		else if (chosen == export)
		{
			await playlists.ExportAsync(_playlist);
		}
		else if (chosen == delete && await playlists.DeleteAsync(_playlist))
		{
			await Shell.Current.GoToAsync("..");
		}
	}

	private async Task ShowActionsAsync(PlaylistTrackItem item)
	{
		var playNext = new SheetAction(AppResources.ActionPlayNext, Icons.PlaylistPlay);
		var addToOther = new SheetAction(AppResources.AddToPlaylist, Icons.PlaylistAdd);
		var remove = new SheetAction(AppResources.RemoveFromPlaylist, Icons.PlaylistRemove, isDestructive: true);

		var chosen = await Dialogs.ChooseActionAsync(item.Entry.Title, item.IsAvailable ? [playNext, addToOther, remove] : [remove]);
		if (chosen == playNext)
		{
			await player.PlayNextWithHintAsync(item.Track!);
		}
		else if (chosen == addToOther)
		{
			await playlists.AddToPlaylistAsync([item.Track!]);
		}
		else if (chosen == remove)
		{
			await playlists.Store.RemoveAsync(item.Entry.Id);
			Tracks.Remove(item);
			UpdateSummary();

			// Der Titel kann im Mosaik gewesen sein oder Farben für das Titelbild geliefert haben.
			await ShuffleMosaicAsync();
			await UpdatePaletteAsync();
		}
	}

	/// <summary>
	/// Die Liste meldet jeden einzelnen Platzwechsel beim Ziehen; gespeichert wird erst beim Loslassen (<see cref="SaveOrderAsync"/>).
	/// </summary>
	public void NoteReorder() => _orderChanged = true;

	public async Task SaveOrderAsync()
	{
		if (!_orderChanged || _playlist is null)
		{
			return;
		}

		_orderChanged = false;
		await playlists.Store.ReorderAsync(_playlist.Id, Tracks.Select(t => t.Entry.Id).ToList());
	}

	private void UpdateSummary()
	{
		var count = Tracks.Count;
		var duration = TimeSpan.FromTicks(Tracks.Sum(t => t.Entry.Duration?.Ticks ?? 0));
		var unavailable = Tracks.Count(t => !t.IsAvailable);
		Summary = count == 0
			? ""
			: string.Join(" · ", new[]
			{
				Formats.TrackCount(count),
				Formats.ShortDuration(duration),
				unavailable > 0 ? string.Format(AppResources.UnavailableCount, unavailable) : null,
			}.Where(s => s is not null));
	}

	private void OnTrackChanged(object? sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(UpdateCurrentTrack);

	private void UpdateCurrentTrack()
	{
		var currentId = player.CurrentTrack?.Id;
		foreach (var item in Tracks)
		{
			item.IsCurrent = item.Entry.TrackId == currentId;
		}
	}

	/// <summary>
	/// Subsonic-Cover kommen vom Server; lokale Cover werden je Album nur einmal gelesen.
	/// Zwischengespeichert werden die Bytes, nicht die ImageSource: Lädt dieselbe ImageSource in mehreren Zeilen
	/// gleichzeitig, bricht MAUI den vorigen Ladevorgang ab und eine Zeile bleibt leer.
	/// </summary>
	private async Task LoadCoversAsync(IReadOnlyList<PlaylistTrackItem> items, CancellationToken cancellationToken)
	{
		var fileCovers = new Dictionary<string, byte[]?>();
		try
		{
			foreach (var item in items)
			{
				if (item.Track is not { } track)
				{
					continue;
				}

				if (track.CoverUri is { } coverUri)
				{
					item.Cover = ImageSource.FromUri(coverUri);
					continue;
				}

				if (track.Source == TrackSource.Subsonic)
				{
					continue;
				}

				var albumKey = $"{track.Folder}|{track.Album}";
				if (!fileCovers.TryGetValue(albumKey, out var bytes))
				{
					bytes = await library.GetCoverThumbnailAsync(track, CoverSize, cancellationToken);
					fileCovers[albumKey] = bytes;
				}

				item.Cover = bytes is null ? null : ImageSource.FromStream(() => new MemoryStream(bytes));
			}
		}
		catch (Exception)
		{
			// Neu geladen oder Cover nicht lesbar: dann bleibt der Platzhalter.
		}
	}
}
