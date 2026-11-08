using System.Collections.ObjectModel;
using Bard.App.Services;
using Bard.Core.Audiobooks;
using Bard.Core.Models;
using Bard.Core.Playback;
using Bard.Core.Subsonic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

public sealed record SongItem(Track Track, string Number, string Duration);

public partial class SubsonicAlbumViewModel(
	SubsonicAccount account,
	IPlayer player,
	AudiobookProgressTracker tracker) : ObservableObject, IQueryAttributable
{
	public ObservableCollection<SongItem> Songs { get; } = [];

	[ObservableProperty]
	public partial string Title { get; set; } = "";

	[ObservableProperty]
	public partial string? Artist { get; set; }

	[ObservableProperty]
	public partial Uri? Cover { get; set; }

	[ObservableProperty]
	public partial string Status { get; set; } = "";

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	public async void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("Album", out var value) && value is SubsonicAlbum album)
		{
			Title = album.Name;
			Artist = album.Artist;
			await LoadAsync(album);
		}
	}

	/// <summary>
	/// Spielt das ganze Album ab dem angetippten Titel.
	/// </summary>
	[RelayCommand]
	private async Task PlayAsync(SongItem item)
	{
		var queue = Songs.Select(s => s.Track).ToList();
		await tracker.StopTrackingAsync();
		await player.PlayAsync(queue, queue.IndexOf(item.Track));
	}

	private async Task LoadAsync(SubsonicAlbum album)
	{
		if (await account.GetClientAsync() is not { } client)
		{
			return;
		}

		try
		{
			IsLoading = true;
			Cover = album.CoverArt is { } coverArt ? client.GetCoverArtUri(coverArt, 512) : null;

			var songs = await client.GetAlbumSongsAsync(album.Id);
			Songs.Clear();
			foreach (var song in songs.OrderBy(s => s.DiscNumber ?? 1).ThenBy(s => s.Track ?? int.MaxValue))
			{
				var duration = song.Duration is { } seconds ? TimeSpan.FromSeconds(seconds).ToString(@"m\:ss") : "";
				Songs.Add(new SongItem(client.ToTrack(song), song.Track?.ToString() ?? "", duration));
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
