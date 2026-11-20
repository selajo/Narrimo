using Bard.App.Services;
using Bard.Core.Subsonic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Bard.App.Resources.Strings;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein Künstler in der Übersicht. Antippen öffnet seine Alben.
/// </summary>
public partial class ArtistItem(SubsonicArtist artist, Uri? image, Func<ArtistItem, Task> open)
{
	public SubsonicArtist Artist { get; } = artist;

	/// <summary>
	/// Künstlerbild vom Server; solange es lädt (oder fehlt), ist der Anfangsbuchstabe zu sehen.
	/// </summary>
	public Uri? Image { get; } = image;

	public string Initial { get; } = artist.Name.Length > 0 ? artist.Name[..1].ToUpperInvariant() : "?";

	public string AlbumCountText { get; } = Formats.AlbumCount(artist.AlbumCount);

	[RelayCommand]
	private Task OpenAsync() => open(this);
}

/// <summary>
/// Ein Abschnitt der Künstlerliste (z. B. "A") für die gruppierte CollectionView.
/// </summary>
public sealed class ArtistGroup(string name, IEnumerable<ArtistItem> artists) : List<ArtistItem>(artists)
{
	public string Name { get; } = name;
}

public partial class SubsonicArtistsViewModel(SubsonicAccount account) : ObservableObject
{
	/// <summary>
	/// Kantenlänge der Künstlerbilder in Pixeln (48 dp auf einem Bildschirm mit hoher Dichte).
	/// </summary>
	private const int ImageSize = 144;

	private SubsonicClient? _loadedFrom;
	private List<ArtistGroup> _allGroups = [];

	/// <summary>
	/// Die angezeigten Abschnitte, also nach <see cref="SearchText"/> gefiltert.
	/// </summary>
	[ObservableProperty]
	public partial List<ArtistGroup> Groups { get; set; } = [];

	[ObservableProperty]
	public partial string SearchText { get; set; } = "";

	/// <summary>
	/// Zeile über der Liste: Anzahl der Künstler oder Suchtreffer.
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

	partial void OnSearchTextChanged(string value) => ApplyFilter();

	[RelayCommand]
	private async Task LoadAsync()
	{
		var client = await account.GetClientAsync();
		NeedsServer = client is null;
		if (client is null)
		{
			_allGroups = [];
			ApplyFilter();
			EmptyText = AppResources.NoServerYet;
			IsLoading = false;
			return;
		}

		try
		{
			IsLoading = true;
			var index = await client.GetArtistIndexAsync();
			_allGroups = index
				.Select(section => new ArtistGroup(section.Name, section.Artists.Select(artist => new ArtistItem(
					artist,
					artist.CoverArt is { } coverArt ? client.GetCoverArtUri(coverArt, ImageSize) : null,
					OpenArtistAsync))))
				.ToList();
			_loadedFrom = client;
			ApplyFilter();
		}
		catch (Exception ex)
		{
			Status = "";
			EmptyText = Formats.Error(ex.Message);
		}
		finally
		{
			IsLoading = false;
		}
	}

	private void ApplyFilter()
	{
		var query = SearchText.Trim();
		var total = _allGroups.Sum(g => g.Count);
		Groups = query.Length == 0
			? _allGroups
			: _allGroups
				.Select(g => new ArtistGroup(g.Name, g.Where(a => a.Artist.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase))))
				.Where(g => g.Count > 0)
				.ToList();

		if (query.Length > 0)
		{
			Status = string.Format(AppResources.SearchCountArtists, Groups.Sum(g => g.Count), total);
			EmptyText = string.Format(AppResources.NoMatches, query);
		}
		else
		{
			Status = total == 0 ? "" : Formats.ArtistCount(total);
			EmptyText = AppResources.ServerReturnedNoArtists;
		}
	}

	private Task OpenArtistAsync(ArtistItem item) =>
		Shell.Current.GoToAsync(nameof(SubsonicArtistPage), new ShellNavigationQueryParameters { ["Artist"] = item.Artist });

	[RelayCommand]
	private Task OpenDownloadsAsync() => Shell.Current.GoToAsync(nameof(DownloadsPage));

	[RelayCommand]
	private Task OpenSettingsAsync() => Shell.Current.GoToAsync(nameof(SettingsPage));
}
