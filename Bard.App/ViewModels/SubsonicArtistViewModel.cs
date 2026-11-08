using System.Collections.ObjectModel;
using Bard.App.Services;
using Bard.Core.Subsonic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

public sealed record AlbumItem(SubsonicAlbum Album, Uri? Cover, string Subtitle);

public partial class SubsonicArtistViewModel(SubsonicAccount account) : ObservableObject, IQueryAttributable
{
	public ObservableCollection<AlbumItem> Albums { get; } = [];

	[ObservableProperty]
	public partial string Title { get; set; } = "";

	[ObservableProperty]
	public partial string Status { get; set; } = "";

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	public async void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("Artist", out var value) && value is SubsonicArtist artist)
		{
			Title = artist.Name;
			await LoadAsync(artist);
		}
	}

	[RelayCommand]
	private Task OpenAlbumAsync(AlbumItem item) =>
		Shell.Current.GoToAsync(nameof(SubsonicAlbumPage), new ShellNavigationQueryParameters { ["Album"] = item.Album });

	private async Task LoadAsync(SubsonicArtist artist)
	{
		if (await account.GetClientAsync() is not { } client)
		{
			return;
		}

		try
		{
			IsLoading = true;
			var albums = await client.GetArtistAlbumsAsync(artist.Id);
			Albums.Clear();
			foreach (var album in albums.OrderBy(a => a.Year ?? int.MaxValue).ThenBy(a => a.Name))
			{
				var cover = album.CoverArt is { } coverArt ? client.GetCoverArtUri(coverArt, 160) : null;
				var subtitle = album.Year is { } year ? $"{year} · {album.SongCount} Titel" : $"{album.SongCount} Titel";
				Albums.Add(new AlbumItem(album, cover, subtitle));
			}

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
