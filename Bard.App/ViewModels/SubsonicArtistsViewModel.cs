using System.Collections.ObjectModel;
using Bard.App.Services;
using Bard.Core.Subsonic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

public partial class SubsonicArtistsViewModel(SubsonicAccount account) : ObservableObject
{
	private SubsonicClient? _loadedFrom;

	public ObservableCollection<SubsonicArtist> Artists { get; } = [];

	[ObservableProperty]
	public partial string Status { get; set; } = "";

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	[ObservableProperty]
	public partial bool NeedsServer { get; set; }

	/// <summary>
	/// Lädt neu, wenn sich der Server geändert hat (oder noch nichts geladen ist).
	/// </summary>
	public async Task RefreshAsync()
	{
		if (await account.GetClientAsync() != _loadedFrom || _loadedFrom is null)
		{
			await LoadAsync();
		}
	}

	[RelayCommand]
	private async Task LoadAsync()
	{
		var client = await account.GetClientAsync();
		NeedsServer = client is null;
		if (client is null)
		{
			Status = "Noch kein Subsonic-Server eingerichtet.";
			IsLoading = false;
			return;
		}

		try
		{
			IsLoading = true;
			Status = "";
			var artists = await client.GetArtistsAsync();
			Artists.Clear();
			foreach (var artist in artists)
			{
				Artists.Add(artist);
			}

			_loadedFrom = client;
			Status = artists.Count == 0 ? "Der Server hat keine Künstler geliefert." : "";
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
	private Task OpenArtistAsync(SubsonicArtist artist) =>
		Shell.Current.GoToAsync(nameof(SubsonicArtistPage), new ShellNavigationQueryParameters { ["Artist"] = artist });

	[RelayCommand]
	private Task OpenDownloadsAsync() => Shell.Current.GoToAsync(nameof(DownloadsPage));

	[RelayCommand]
	private Task OpenSettingsAsync() => Shell.Current.GoToAsync(nameof(SettingsPage));
}
