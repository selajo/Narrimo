using System.Collections.ObjectModel;
using Bard.Core.Audiobooks;
using Bard.Core.Library;
using Bard.Core.Models;
using Bard.Core.Playback;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

public partial class LibraryViewModel(ILocalLibrary library, IPlayer player, AudiobookProgressTracker tracker) : ObservableObject
{
	private bool _loaded;

	public ObservableCollection<Track> Tracks { get; } = [];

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
				Tracks.Add(track);
			}

			Status = tracks.Count == 0 ? "Keine Musik auf dem Gerät gefunden." : $"{tracks.Count} Titel";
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

	[RelayCommand]
	private async Task PlayAsync(Track track)
	{
		await tracker.StopTrackingAsync();
		await player.PlayAsync(track);
		await Shell.Current.GoToAsync(nameof(PlayerPage));
	}
}
