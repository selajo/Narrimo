using System.Collections.ObjectModel;
using Bard.Core.Audiobooks;
using Bard.Core.Downloads;
using Bard.Core.Library;
using Bard.Core.Models;
using Bard.Core.Playback;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein Titel in der lokalen Bibliothek. Antippen spielt ihn, langes Drücken bietet Löschen an
/// (funktioniert offline; bei fremden Dateien fragt Android per Systemdialog nach).
/// </summary>
public partial class TrackItem(Track track, Func<TrackItem, Task> play, Func<TrackItem, Task> showActions)
{
	public Track Track { get; } = track;

	public bool IsBardDownload { get; } = track.Folder is { } folder && DownloadManager.IsBardDownloadFolder(folder);

	[RelayCommand]
	private Task PlayAsync() => play(this);

	[RelayCommand]
	private Task ShowActionsAsync() => showActions(this);
}

public partial class LibraryViewModel(
	ILocalLibrary library,
	IPlayer player,
	AudiobookProgressTracker tracker,
	DownloadManager downloads) : ObservableObject
{
	private const string DeleteDownloadAction = "Download löschen";
	private const string DeleteFileAction = "Vom Gerät löschen";

	private bool _loaded;

	public ObservableCollection<TrackItem> Tracks { get; } = [];

	[ObservableProperty]
	public partial string Status { get; set; } = "";

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	/// <summary>
	/// Lädt die Bibliothek beim ersten Anzeigen der Seite.
	/// </summary>
	public Task EnsureLoadedAsync() => _loaded ? Task.CompletedTask : LoadAsync();

	[RelayCommand]
	private async Task LoadAsync()
	{
		if (!await library.RequestAccessAsync())
		{
			Status = "Ohne Berechtigung kann keine lokale Musik angezeigt werden.";
			return;
		}

		try
		{
			IsLoading = true;
			var tracks = await library.GetTracksAsync();
			Tracks.Clear();
			foreach (var track in tracks)
			{
				Tracks.Add(new TrackItem(track, PlayAsync, ShowActionsAsync));
			}

			UpdateStatus();
			_loaded = true;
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

	private async Task PlayAsync(TrackItem item)
	{
		await tracker.StopTrackingAsync();
		await player.PlayAsync(item.Track);
		await Shell.Current.GoToAsync(nameof(PlayerPage));
	}

	private async Task ShowActionsAsync(TrackItem item)
	{
		var deleteAction = item.IsBardDownload ? DeleteDownloadAction : DeleteFileAction;
		var action = await Shell.Current.DisplayActionSheetAsync(item.Track.Title, "Abbrechen", null, deleteAction);
		if (action != deleteAction)
		{
			return;
		}

		try
		{
			// Bei fremden Dateien zeigt Android selbst einen Bestätigungsdialog.
			await downloads.DeleteLocalFileAsync(item.Track.StreamUri);
			Tracks.Remove(item);
			UpdateStatus();
		}
		catch (OperationCanceledException)
		{
			// Im Systemdialog abgelehnt: nichts zu tun.
		}
		catch (Exception ex)
		{
			Status = $"Löschen fehlgeschlagen: {ex.Message}";
		}
	}

	private void UpdateStatus() =>
		Status = Tracks.Count == 0 ? "Keine Musik auf dem Gerät gefunden." : $"{Tracks.Count} Titel";
}
