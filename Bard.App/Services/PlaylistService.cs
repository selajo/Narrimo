using System.IO.Compression;
using System.Text;
using Bard.App.Controls;
using Bard.App.Resources.Strings;
using Bard.Core.Downloads;
using Bard.Core.Library;
using Bard.Core.Models;
using Bard.Core.Playlists;
using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Storage;

namespace Bard.App.Services;

/// <summary>
/// Alles rund um Playlisten, was mehrere Seiten brauchen: Titel zum Abspielen auflösen, "Zur Playlist hinzufügen",
/// Anlegen/Umbenennen/Löschen mit Rückfrage sowie Teilen, Export und Import als M3U8.
/// </summary>
public sealed class PlaylistService(IPlaylistStore store, ILocalLibrary library, SubsonicAccount account, DownloadManager downloads)
{
	public IPlaylistStore Store => store;

	/// <summary>
	/// Eine Playlist wurde angelegt, geändert oder gelöscht.
	/// </summary>
	public event EventHandler? Changed;

	/// <summary>
	/// Macht aus den Einträgen abspielbare Titel – in derselben Reihenfolge, null für Titel, die gerade nicht verfügbar sind
	/// (lokale Datei gelöscht, Subsonic-Titel weder heruntergeladen noch ein Server eingerichtet).
	/// </summary>
	public async Task<IReadOnlyList<Track?>> ResolveAsync(IReadOnlyList<PlaylistEntry> entries)
	{
		var local = entries.Any(e => e.LocalPath is not null)
			? (await LocalTracksAsync()).ToDictionary(t => t.Id)
			: [];
		var client = entries.Any(e => e.SubsonicSongId is not null) ? await account.GetClientAsync() : null;

		var tracks = new List<Track?>();
		foreach (var entry in entries)
		{
			if (entry.LocalPath is not null)
			{
				tracks.Add(local.GetValueOrDefault(entry.TrackId));
				continue;
			}

			if (entry.SubsonicSongId is not { } songId)
			{
				tracks.Add(null);
				continue;
			}

			var track = new Track(
				entry.TrackId,
				entry.Title,
				entry.Artist,
				entry.Album,
				entry.Duration,
				client?.GetStreamUri(songId) ?? new Uri($"about:blank#{songId}"),
				TrackSource.Subsonic,
				CoverUri: entry.CoverArtId is { } coverArt ? client?.GetCoverArtUri(coverArt, 512) : null,
				Genre: entry.Genre,
				Year: entry.Year);

			// Heruntergeladen geht immer, gestreamt nur mit Server.
			var resolved = await downloads.ResolveAsync(track);
			tracks.Add(resolved.Source == TrackSource.Downloaded || client is not null ? resolved : null);
		}

		return tracks;
	}

	/// <summary>
	/// "Zur Playlist hinzufügen": Playlist auswählen (oder eine neue anlegen) und die Titel anhängen.
	/// Titel, die schon drin sind, kommen nicht doppelt hinein.
	/// </summary>
	public async Task AddToPlaylistAsync(IReadOnlyList<Track> tracks)
	{
		if (tracks.Count == 0)
		{
			return;
		}

		var playlists = await store.GetAllAsync();
		var actions = new List<SheetAction> { new(AppResources.NewPlaylistEllipsis, Icons.Add) };
		actions.AddRange(playlists.Select(p => new SheetAction(p.Playlist.Name, Icons.QueueMusic, tag: p.Playlist)));

		var chosen = await Dialogs.ChooseActionAsync(AppResources.AddToPlaylist, actions);
		if (chosen is null)
		{
			return;
		}

		var playlist = chosen.Tag as Playlist ?? await CreateAsync();
		if (playlist is null)
		{
			return;
		}

		var added = await store.AddAsync(playlist.Id, tracks.Select(PlaylistEntry.FromTrack));
		Changed?.Invoke(this, EventArgs.Empty);
		await ToastAsync(added switch
		{
			0 => string.Format(AppResources.AlreadyInPlaylist, playlist.Name),
			1 => string.Format(AppResources.AddedOneToPlaylist, playlist.Name),
			_ => string.Format(AppResources.AddedToPlaylist, added, playlist.Name),
		});
	}

	/// <summary>
	/// Fragt nach dem Namen und legt eine leere Playlist an; null, wenn abgebrochen wurde.
	/// </summary>
	public async Task<Playlist?> CreateAsync()
	{
		var name = await Dialogs.PromptAsync(AppResources.NewPlaylist, AppResources.Create, Icons.PlaylistAdd, placeholder: AppResources.PlaylistNamePlaceholder);
		if (name is null)
		{
			return null;
		}

		var playlist = await store.CreateAsync(name);
		Changed?.Invoke(this, EventArgs.Empty);
		return playlist;
	}

	/// <summary>
	/// Fragt nach dem neuen Namen; liefert ihn oder null, wenn abgebrochen wurde.
	/// </summary>
	public async Task<string?> RenameAsync(Playlist playlist)
	{
		var name = await Dialogs.PromptAsync(AppResources.RenamePlaylist, AppResources.Save, Icons.Edit, playlist.Name);
		if (name is null || name == playlist.Name)
		{
			return null;
		}

		await store.RenameAsync(playlist.Id, name);
		playlist.Name = name;
		Changed?.Invoke(this, EventArgs.Empty);
		return name;
	}

	/// <summary>
	/// "Cover ändern": Album-Mosaik oder Titelbild; die aktuelle Wahl ist abgehakt. True, wenn sich etwas geändert hat.
	/// </summary>
	public async Task<bool> ChooseCoverAsync(Playlist playlist)
	{
		var current = playlist.CoverStyle;
		var mosaic = new SheetAction(AppResources.CoverMosaic, current == PlaylistCoverStyle.Mosaic ? Icons.Check : Icons.GridView);
		var generated = new SheetAction(AppResources.CoverGenerated, current == PlaylistCoverStyle.Generated ? Icons.Check : Icons.Palette);

		var chosen = await Dialogs.ChooseActionAsync(AppResources.ChangeCover, [mosaic, generated]);
		var style = chosen == mosaic ? PlaylistCoverStyle.Mosaic
			: chosen == generated ? PlaylistCoverStyle.Generated
			: current;
		if (style == current)
		{
			return false;
		}

		await store.SetCoverAsync(playlist.Id, style, playlist.CoverVariant);
		playlist.CoverStyle = style;
		Changed?.Invoke(this, EventArgs.Empty);
		return true;
	}

	/// <summary>
	/// Neue Farbvariante des Titelbilds (wird gespeichert).
	/// </summary>
	public async Task NextCoverVariantAsync(Playlist playlist)
	{
		playlist.CoverVariant++;
		await store.SetCoverAsync(playlist.Id, playlist.CoverStyle, playlist.CoverVariant);
	}

	/// <summary>
	/// Löscht nach Rückfrage; true, wenn gelöscht wurde. Die Titel selbst bleiben, wo sie sind.
	/// </summary>
	public async Task<bool> DeleteAsync(Playlist playlist)
	{
		if (!await Dialogs.ConfirmAsync(AppResources.DeletePlaylistTitle, string.Format(AppResources.ConfirmDeletePlaylist, playlist.Name), AppResources.Delete, isDestructive: true))
		{
			return false;
		}

		await store.DeleteAsync(playlist.Id);
		Changed?.Invoke(this, EventArgs.Empty);
		return true;
	}

	/// <summary>
	/// Teilen über das System-Menü: als lesbare Titelliste (z. B. für Messenger) oder als M3U8-Datei (für andere Player).
	/// </summary>
	public async Task ShareAsync(Playlist playlist)
	{
		var asText = new SheetAction(AppResources.ShareAsText, Icons.Share);
		var asFile = new SheetAction(AppResources.ShareAsM3u, Icons.QueueMusic);
		var chosen = await Dialogs.ChooseActionAsync(string.Format(AppResources.SharePlaylistTitle, playlist.Name), [asText, asFile]);
		if (chosen is null)
		{
			return;
		}

		var entries = await store.GetEntriesAsync(playlist.Id);
		if (chosen == asText)
		{
			await Share.Default.RequestAsync(new ShareTextRequest { Title = playlist.Name, Text = AsText(playlist.Name, entries) });
			return;
		}

		var path = Path.Combine(ShareDirectory(), M3uPlaylist.FileName(playlist.Name));
		await File.WriteAllTextAsync(path, await ToM3uAsync(playlist.Name, entries), new UTF8Encoding(false));
		await Share.Default.RequestAsync(new ShareFileRequest { Title = playlist.Name, File = new ShareFile(path, M3uPlaylist.MimeType) });
	}

	/// <summary>
	/// Speichert die Playlist als M3U8-Datei an einem Ort, den der Nutzer im System-Dialog wählt.
	/// </summary>
	public async Task ExportAsync(Playlist playlist)
	{
		var text = await ToM3uAsync(playlist.Name, await store.GetEntriesAsync(playlist.Id));
		using var stream = new MemoryStream(new UTF8Encoding(false).GetBytes(text));
		await SaveFileAsync(M3uPlaylist.FileName(playlist.Name), stream);
	}

	/// <summary>
	/// Sichert alle Playlisten als ZIP mit je einer M3U8-Datei. <see cref="ImportAsync"/> liest das ZIP wieder ein.
	/// </summary>
	public async Task BackupAllAsync()
	{
		var playlists = await store.GetAllAsync();
		if (playlists.Count == 0)
		{
			await ToastAsync(AppResources.NoPlaylistsToBackUp);
			return;
		}

		using var stream = new MemoryStream();
		using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
		{
			var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var summary in playlists)
			{
				var fileName = UniqueName(M3uPlaylist.FileName(summary.Playlist.Name), used);
				await using var entry = zip.CreateEntry(fileName).Open();
				var text = await ToM3uAsync(summary.Playlist.Name, await store.GetEntriesAsync(summary.Playlist.Id));
				await entry.WriteAsync(new UTF8Encoding(false).GetBytes(text));
			}
		}

		stream.Position = 0;
		await SaveFileAsync($"Narrimo-Playlists-{DateTime.Now:yyyy-MM-dd}.zip", stream);
	}

	/// <summary>
	/// Liest M3U/M3U8-Dateien oder eine Sicherung (ZIP) ein und legt daraus Playlisten an.
	/// Liefert die neuen Playlisten (leer, wenn abgebrochen wurde oder nichts darin war).
	/// </summary>
	public async Task<IReadOnlyList<Playlist>> ImportAsync()
	{
		IEnumerable<FileResult?>? files;
		try
		{
			files = await FilePicker.Default.PickMultipleAsync(new PickOptions
			{
				PickerTitle = AppResources.ImportPlaylist,
				// Android kennt für .m3u8 je nach Dateimanager verschiedene oder gar keine Typen; deshalb alles zeigen und unten prüfen.
				FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
				{
					[DevicePlatform.Android] = ["*/*"],
					[DevicePlatform.iOS] = ["public.m3u-playlist", "public.zip-archive"],
					[DevicePlatform.WinUI] = [".m3u", ".m3u8", ".zip"],
				}),
			});
		}
		catch (Exception ex)
		{
			await Dialogs.AlertAsync(AppResources.ImportFailed, ex.Message);
			return [];
		}

		var playlists = new List<(string Name, string Text)>();
		var skipped = 0;
		foreach (var file in files?.OfType<FileResult>() ?? [])
		{
			try
			{
				await using var stream = await file.OpenReadAsync();
				var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
				if (extension == ".zip")
				{
					using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
					foreach (var entry in zip.Entries.Where(e => IsPlaylistFile(e.Name)))
					{
						await using var entryStream = entry.Open();
						playlists.Add((Path.GetFileNameWithoutExtension(entry.Name), await ReadTextAsync(entryStream)));
					}
				}
				else if (IsPlaylistFile(file.FileName))
				{
					playlists.Add((Path.GetFileNameWithoutExtension(file.FileName), await ReadTextAsync(stream)));
				}
				else
				{
					skipped++;
				}
			}
			catch (Exception)
			{
				skipped++;
			}
		}

		if (playlists.Count == 0)
		{
			if (skipped > 0)
			{
				await Dialogs.AlertAsync(AppResources.ImportFailed, AppResources.ImportNoPlaylistFiles);
			}

			return [];
		}

		var localTracks = await LocalTracksAsync();
		var created = new List<Playlist>();
		var missing = 0;
		foreach (var (fileName, text) in playlists)
		{
			var (name, items) = M3uPlaylist.Parse(text);
			var (entries, notFound) = PlaylistImporter.Match(items, localTracks);
			missing += notFound;

			var playlist = await store.CreateAsync(name ?? fileName);
			await store.AddAsync(playlist.Id, entries, skipDuplicates: false);
			created.Add(playlist);
		}

		Changed?.Invoke(this, EventArgs.Empty);
		if (missing > 0)
		{
			await Dialogs.AlertAsync(
				AppResources.ImportIncompleteTitle,
				string.Format(missing == 1 ? AppResources.ImportMissingOne : AppResources.ImportMissingOther, missing));
		}
		else
		{
			await ToastAsync(created.Count == 1
				? string.Format(AppResources.ImportedOnePlaylist, created[0].Name)
				: string.Format(AppResources.ImportedPlaylists, created.Count));
		}

		return created;
	}

	/// <summary>
	/// Für Änderungen von außen, z. B. nach dem Wiederherstellen einer Sicherung.
	/// </summary>
	public void NotifyChanged() => Changed?.Invoke(this, EventArgs.Empty);

	/// <summary>
	/// Kurzer Hinweis unten am Bildschirm, der von selbst verschwindet.
	/// </summary>
	public static Task ToastAsync(string text) => Toast.Make(text).Show();

	/// <summary>
	/// "Sommer\n\n1. Spiritbox – Holy Roller (3:23)\n2. …" – zum Lesen gedacht, nicht zum Importieren.
	/// </summary>
	private static string AsText(string name, IReadOnlyList<PlaylistEntry> entries)
	{
		var text = new StringBuilder(name).Append("\n\n");
		for (var i = 0; i < entries.Count; i++)
		{
			var entry = entries[i];
			text.Append(i + 1).Append(". ");
			if (!string.IsNullOrWhiteSpace(entry.Artist))
			{
				text.Append(entry.Artist).Append(" – ");
			}

			text.Append(entry.Title);
			if (entry.Duration is { } duration)
			{
				text.Append(" (").Append(ViewModels.PlayerViewModel.Format(duration)).Append(')');
			}

			text.Append('\n');
		}

		return text.ToString();
	}

	private async Task<string> ToM3uAsync(string name, IReadOnlyList<PlaylistEntry> entries) =>
		M3uPlaylist.Write(name, entries, (await account.LoadCredentialsAsync())?.ServerUrl);

	private async Task<IReadOnlyList<Track>> LocalTracksAsync()
	{
		try
		{
			return await library.RequestAccessAsync() ? await library.GetTracksAsync() : [];
		}
		catch (Exception)
		{
			return [];
		}
	}

	/// <summary>
	/// Speichern-Dialog des Systems; meldet Erfolg als Hinweis und Fehler als Dialog (Abbrechen bleibt stumm).
	/// </summary>
	public static async Task SaveFileAsync(string fileName, Stream stream)
	{
		var result = await FileSaver.Default.SaveAsync(fileName, stream);
		if (result.IsSuccessful)
		{
			await ToastAsync(string.Format(AppResources.SavedAs, Path.GetFileName(result.FilePath)));
		}
		else if (result.Exception is { } ex && ex is not OperationCanceledException && !IsCancellation(ex))
		{
			await Dialogs.AlertAsync(AppResources.ExportFailed, ex.Message);
		}
	}

	/// <summary>
	/// Der Speichern-Dialog meldet Abbrechen je nach Version als eigene Ausnahme mit "cancel" im Text.
	/// </summary>
	private static bool IsCancellation(Exception ex) => ex.Message.Contains("cancel", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// M3U ohne "8" ist oft in Latin-1 statt UTF-8 geschrieben (z. B. von älteren Windows-Programmen).
	/// </summary>
	private static async Task<string> ReadTextAsync(Stream stream)
	{
		using var buffer = new MemoryStream();
		await stream.CopyToAsync(buffer);
		var bytes = buffer.ToArray();
		try
		{
			return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
		}
		catch (DecoderFallbackException)
		{
			return Encoding.Latin1.GetString(bytes);
		}
	}

	private static bool IsPlaylistFile(string fileName) =>
		Path.GetExtension(fileName).ToLowerInvariant() is ".m3u" or M3uPlaylist.FileExtension;

	private static string UniqueName(string fileName, HashSet<string> used)
	{
		var candidate = fileName;
		for (var i = 2; !used.Add(candidate); i++)
		{
			candidate = $"{Path.GetFileNameWithoutExtension(fileName)} ({i}){Path.GetExtension(fileName)}";
		}

		return candidate;
	}

	/// <summary>
	/// Eigener Ordner im Cache für Dateien, die geteilt werden; wird bei jedem Teilen geleert.
	/// </summary>
	private static string ShareDirectory()
	{
		var directory = Path.Combine(FileSystem.CacheDirectory, "share");
		if (Directory.Exists(directory))
		{
			Directory.Delete(directory, recursive: true);
		}

		Directory.CreateDirectory(directory);
		return directory;
	}
}
