using Bard.Core.Audiobooks;
using Bard.Core.Playback;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

/// <summary>
/// Die Alben eines Künstlers aus der lokalen Bibliothek. Die Einträge (samt Cover) kommen fertig von der Bibliothek.
/// </summary>
public partial class LocalArtistViewModel(IPlayer player, AudiobookProgressTracker tracker) : ObservableObject, IQueryAttributable
{
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Albums), nameof(Title))]
	public partial LocalArtistItem? Artist { get; set; }

	public IReadOnlyList<LocalAlbumItem> Albums => Artist?.Albums ?? [];

	public string Title => Artist?.Artist.Name ?? "";

	/// <summary>
	/// Kantenlänge der Cover im Album-Raster; die Seite setzt sie passend zur Bildschirmbreite.
	/// </summary>
	[ObservableProperty]
	public partial double AlbumCoverSize { get; set; } = 160;

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		if (query.TryGetValue("Artist", out var value) && value is LocalArtistItem artist)
		{
			Artist = artist;
		}
	}

	[RelayCommand]
	private Task PlayAllAsync() => PlayArtistAsync(shuffle: false);

	[RelayCommand]
	private Task ShuffleAsync() => PlayArtistAsync(shuffle: true);

	/// <summary>
	/// Spielt alle Alben nacheinander (oder per Zufallswiedergabe gemischt).
	/// </summary>
	private async Task PlayArtistAsync(bool shuffle)
	{
		var queue = Artist?.Artist.Tracks.ToList() ?? [];
		if (queue.Count == 0)
		{
			return;
		}

		await tracker.StopTrackingAsync();
		await player.SetShuffleAsync(shuffle);
		await player.PlayAsync(queue, shuffle ? Random.Shared.Next(queue.Count) : 0);
		await Shell.Current.GoToAsync(nameof(PlayerPage));
	}
}
