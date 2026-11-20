using Bard.Core.Downloads;
using Bard.Core.Library;
using Bard.Core.Models;
using Bard.Core.Playlists;

namespace Bard.App.Services;

/// <summary>
/// Erzeugt das automatische Cover einer Playlist aus den Covern zufällig gewählter Alben (siehe <see cref="PlaylistCovers"/>).
/// Album-Cover werden zwischengespeichert, damit neues Würfeln sofort geht; das zuletzt gewürfelte Cover je Playlist
/// bleibt gemerkt, damit die Playlist-Seite dasselbe zeigt wie die Kachel, die angetippt wurde.
/// </summary>
public sealed class PlaylistCoverService(ILocalLibrary library, SubsonicAccount account, DownloadManager downloads)
{
	/// <summary>
	/// Kantenlänge der Vorschaubilder in Pixeln; reicht für das große Cover auf der Playlist-Seite.
	/// </summary>
	private const int CoverSize = 400;

	/// <summary>
	/// Bei sehr großen Playlisten nicht ewig nach Covern suchen, wenn viele Alben keins haben.
	/// </summary>
	private const int MaxAlbumsTried = 40;

	private static readonly TimeSpan LocalTracksLifetime = TimeSpan.FromMinutes(1);

	private readonly Dictionary<string, ImageSource?> _albumCovers = [];
	private readonly Dictionary<int, IReadOnlyList<ImageSource>> _lastCovers = [];
	private Dictionary<string, Track>? _localTracks;
	private DateTime _localTracksLoadedAt;

	/// <summary>
	/// Das zuletzt gewürfelte Cover der Playlist, oder null, wenn es noch keins gibt.
	/// </summary>
	public IReadOnlyList<ImageSource>? GetLast(int playlistId) => _lastCovers.GetValueOrDefault(playlistId);

	/// <summary>
	/// Würfelt neu: vier Cover für das Mosaik, ein einzelnes oder (ohne Cover) eine leere Liste.
	/// </summary>
	public async Task<IReadOnlyList<ImageSource>> ShuffleAsync(int playlistId, IReadOnlyList<PlaylistEntry> entries, CancellationToken cancellationToken = default)
	{
		var found = new List<ImageSource>();
		foreach (var entry in PlaylistCovers.ShuffledAlbums(entries, Random.Shared).Take(MaxAlbumsTried))
		{
			if (await GetAlbumCoverAsync(entry, cancellationToken) is { } cover)
			{
				found.Add(cover);
				if (found.Count == PlaylistCovers.MosaicCount)
				{
					break;
				}
			}
		}

		var covers = PlaylistCovers.Choose(found);
		_lastCovers[playlistId] = covers;
		return covers;
	}

	/// <summary>
	/// Cover des Albums, zu dem der Titel gehört: vom Server, aus dem Download oder aus der lokalen Datei.
	/// </summary>
	private async Task<ImageSource?> GetAlbumCoverAsync(PlaylistEntry entry, CancellationToken cancellationToken)
	{
		var key = PlaylistCovers.AlbumKey(entry);
		if (_albumCovers.TryGetValue(key, out var cached))
		{
			return cached;
		}

		ImageSource? cover = null;
		try
		{
			if (entry.SubsonicSongId is not null)
			{
				var client = entry.CoverArtId is not null ? await account.GetClientAsync() : null;
				if (client is not null)
				{
					cover = ImageSource.FromUri(client.GetCoverArtUri(entry.CoverArtId!, CoverSize));
				}
				else
				{
					// Ohne Server: vielleicht ist der Titel heruntergeladen, dann aus der Datei.
					var stub = new Track(entry.TrackId, entry.Title, entry.Artist, entry.Album, null, new Uri("about:blank"), TrackSource.Subsonic);
					var resolved = await downloads.ResolveAsync(stub);
					cover = resolved.Source == TrackSource.Downloaded ? await ThumbnailAsync(resolved, cancellationToken) : null;
				}
			}
			else if (entry.LocalPath is not null && (await LocalTracksAsync()).TryGetValue(entry.TrackId, out var track))
			{
				cover = await ThumbnailAsync(track, cancellationToken);
			}
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception)
		{
			// Cover nicht lesbar: dann eben ein anderes Album.
		}

		_albumCovers[key] = cover;
		return cover;
	}

	private async Task<ImageSource?> ThumbnailAsync(Track track, CancellationToken cancellationToken) =>
		await library.GetCoverThumbnailAsync(track, CoverSize, cancellationToken) is { } bytes
			? ImageSource.FromStream(() => new MemoryStream(bytes))
			: null;

	/// <summary>
	/// Die lokale Bibliothek nur gelegentlich neu abfragen – beim Würfeln mehrerer Playlisten hintereinander nicht jedes Mal.
	/// </summary>
	private async Task<Dictionary<string, Track>> LocalTracksAsync()
	{
		if (_localTracks is null || DateTime.UtcNow - _localTracksLoadedAt > LocalTracksLifetime)
		{
			var tracks = await library.RequestAccessAsync() ? await library.GetTracksAsync() : [];
			_localTracks = tracks.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
			_localTracksLoadedAt = DateTime.UtcNow;
		}

		return _localTracks;
	}
}
