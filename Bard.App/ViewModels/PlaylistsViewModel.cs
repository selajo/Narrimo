using Bard.App.Controls;
using Bard.App.Resources.Strings;
using Bard.App.Services;
using Bard.Core.Audiobooks;
using Bard.Core.Playback;
using Bard.Core.Playlists;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

/// <summary>
/// Eine Playlist in der Übersicht. Antippen öffnet sie, langes Drücken bietet Abspielen, Umbenennen, Teilen usw. an.
/// </summary>
public partial class PlaylistItem(PlaylistSummary summary, Func<PlaylistItem, Task> open, Func<PlaylistItem, Task> showActions) : ObservableObject
{
	public Playlist Playlist { get; } = summary.Playlist;

	/// <summary>
	/// Automatisches Cover (siehe <see cref="PlaylistCoverService"/>); wird im Hintergrund nachgereicht.
	/// </summary>
	[ObservableProperty]
	public partial IReadOnlyList<ImageSource>? Covers { get; set; }

	/// <summary>
	/// Farben aus den Album-Covern für das Titelbild; wird im Hintergrund nachgereicht.
	/// </summary>
	[ObservableProperty]
	public partial IReadOnlyList<Hsl>? Palette { get; set; }

	/// <summary>
	/// Z. B. "12 Titel · 43 min" bzw. "Leer".
	/// </summary>
	public string Summary { get; } = summary.TrackCount == 0
		? AppResources.PlaylistEmptyShort
		: $"{Formats.TrackCount(summary.TrackCount)} · {Formats.ShortDuration(summary.Duration)}";

	[RelayCommand]
	private Task OpenAsync() => open(this);

	[RelayCommand]
	private Task ShowActionsAsync() => showActions(this);
}

/// <summary>
/// Alle Playlisten; von hier aus werden neue angelegt, importiert und alle zusammen gesichert.
/// </summary>
public partial class PlaylistsViewModel(PlaylistService playlists, PlaylistCoverService covers, IPlayer player, AudiobookProgressTracker tracker)
	: ObservableObject
{
	private CancellationTokenSource? _coverLoading;

	[ObservableProperty]
	public partial List<PlaylistItem> Playlists { get; set; } = [];

	/// <summary>
	/// Z. B. "3 Playlisten"; leer, solange es keine gibt.
	/// </summary>
	[ObservableProperty]
	public partial string Status { get; set; } = "";

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	[RelayCommand]
	public async Task LoadAsync()
	{
		try
		{
			IsLoading = true;
			var all = await playlists.Store.GetAllAsync();
			// Erst das zuletzt gewürfelte Cover, damit beim Zurückkehren nichts flackert; neu gewürfelt wird gleich danach.
			Playlists = all
				.Select(s => new PlaylistItem(s, OpenAsync, ShowActionsAsync)
				{
					Covers = covers.GetLast(s.Playlist.Id),
					Palette = covers.GetLastPalette(s.Playlist.Id),
				})
				.ToList();
			Status = all.Count == 0 ? "" : Formats.PlaylistCount(all.Count);

			_coverLoading?.Cancel();
			_coverLoading = new CancellationTokenSource();
			_ = ShuffleCoversAsync(Playlists, _coverLoading.Token);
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

	/// <summary>
	/// Bei jedem Anzeigen der Übersicht zeigt jede Playlist ein neu gewürfeltes Cover.
	/// </summary>
	private async Task ShuffleCoversAsync(IReadOnlyList<PlaylistItem> items, CancellationToken cancellationToken)
	{
		try
		{
			// Mosaik: neue Alben würfeln; Titelbild: Farben aus den Album-Covern holen.
			foreach (var item in items)
			{
				var entries = await playlists.Store.GetEntriesAsync(item.Playlist.Id);
				if (item.Playlist.CoverStyle == PlaylistCoverStyle.Mosaic)
				{
					item.Covers = await covers.ShuffleAsync(item.Playlist.Id, entries, cancellationToken);
				}
				else
				{
					item.Palette = await covers.GetPaletteAsync(item.Playlist, entries, cancellationToken);
				}
			}
		}
		catch (Exception)
		{
			// Neu geladen oder Cover nicht lesbar: dann bleibt, was da ist.
		}
	}

	[RelayCommand]
	private async Task CreateAsync()
	{
		if (await playlists.CreateAsync() is { } playlist)
		{
			await LoadAsync();
			await OpenAsync(playlist);
		}
	}

	[RelayCommand]
	private async Task ImportAsync()
	{
		var created = await playlists.ImportAsync();
		await LoadAsync();
		if (created.Count == 1)
		{
			await OpenAsync(created[0]);
		}
	}

	[RelayCommand]
	private Task BackupAsync() => playlists.BackupAllAsync();

	private Task OpenAsync(PlaylistItem item) => OpenAsync(item.Playlist);

	private static Task OpenAsync(Playlist playlist) =>
		Shell.Current.GoToAsync(nameof(PlaylistPage), new ShellNavigationQueryParameters { ["PlaylistId"] = playlist.Id });

	private async Task ShowActionsAsync(PlaylistItem item)
	{
		var play = new SheetAction(AppResources.Play, Icons.Play);
		var shuffle = new SheetAction(AppResources.Shuffle, Icons.Shuffle);
		var rename = new SheetAction(AppResources.Rename, Icons.Edit);
		var cover = new SheetAction(AppResources.ChangeCover, Icons.Image);
		var share = new SheetAction(AppResources.Share, Icons.Share);
		var export = new SheetAction(AppResources.SaveAsM3u, Icons.SaveAlt);
		var delete = new SheetAction(AppResources.DeletePlaylist, Icons.Delete, isDestructive: true);

		var chosen = await Dialogs.ChooseActionAsync(item.Playlist.Name, [play, shuffle, rename, cover, share, export, delete]);
		if (chosen == play || chosen == shuffle)
		{
			await PlayAsync(item.Playlist, shuffle: chosen == shuffle);
		}
		else if (chosen == cover)
		{
			if (await playlists.ChooseCoverAsync(item.Playlist))
			{
				await LoadAsync();
			}
		}
		else if (chosen == rename)
		{
			if (await playlists.RenameAsync(item.Playlist) is not null)
			{
				await LoadAsync();
			}
		}
		else if (chosen == share)
		{
			await playlists.ShareAsync(item.Playlist);
		}
		else if (chosen == export)
		{
			await playlists.ExportAsync(item.Playlist);
		}
		else if (chosen == delete && await playlists.DeleteAsync(item.Playlist))
		{
			await LoadAsync();
		}
	}

	/// <summary>
	/// Spielt die Playlist direkt aus der Übersicht, ohne sie zu öffnen. Nicht verfügbare Titel werden übersprungen.
	/// </summary>
	private async Task PlayAsync(Playlist playlist, bool shuffle)
	{
		var tracks = (await playlists.ResolveAsync(await playlists.Store.GetEntriesAsync(playlist.Id))).OfType<Core.Models.Track>().ToList();
		if (tracks.Count == 0)
		{
			await PlaylistService.ToastAsync(AppResources.PlaylistNothingToPlay);
			return;
		}

		await tracker.StopTrackingAsync();
		await player.SetShuffleAsync(shuffle);
		await player.PlayAsync(tracks, shuffle ? Random.Shared.Next(tracks.Count) : 0);
		await Shell.Current.GoToAsync(nameof(PlayerPage));
	}
}
