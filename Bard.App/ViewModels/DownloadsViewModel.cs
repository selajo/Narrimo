using System.Collections.ObjectModel;
using Bard.App.Services;
using Bard.Core.Downloads;
using Bard.Core.Library;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Bard.App.Resources.Strings;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein heruntergeladenes Album in der Übersicht. Antippen öffnet es, langes Drücken bietet Löschen an.
/// </summary>
public partial class DownloadedAlbumItem(DownloadedAlbum album, Func<DownloadedAlbumItem, Task> open, Func<DownloadedAlbumItem, Task> delete) : ObservableObject
{
	public DownloadedAlbum Album { get; } = album;

	public string Subtitle { get; } = $"{album.Artist ?? AppResources.UnknownArtist} · {Formats.TrackCount(album.Tracks.Count)}";

	public string Size { get; } = DownloadsViewModel.FormatSize(album.SizeBytes);

	/// <summary>
	/// Aus der ersten heruntergeladenen Datei gelesen (geht also auch offline); wird im Hintergrund nachgereicht.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNoCover))]
	public partial ImageSource? Cover { get; set; }

	public bool HasNoCover => Cover is null;

	[RelayCommand]
	private Task OpenAsync() => open(this);

	[RelayCommand]
	private Task DeleteAsync() => delete(this);
}

/// <summary>
/// Ein laufender oder wartender Download im Bereich "Läuft gerade". Wird bei jedem Fortschritt aktualisiert.
/// </summary>
public partial class ActiveDownloadItem(string id, Action<ActiveDownloadItem> cancel) : ObservableObject
{
	public string Id { get; } = id;

	[ObservableProperty]
	public partial string Name { get; set; } = "";

	/// <summary>
	/// Z. B. "Album · 3/12 Titel · 45,3 / 120,8 MB" oder "Titel · wartet".
	/// </summary>
	[ObservableProperty]
	public partial string ProgressText { get; set; } = "";

	[ObservableProperty]
	public partial double Fraction { get; set; }

	public void Update(DownloadStatus status)
	{
		Name = status.Name;
		Fraction = status.Fraction;
		var kind = status.IsSongJob ? AppResources.DownloadKindTrack : AppResources.DownloadKindAlbum;
		ProgressText = $"{kind} · {(status.Phase is DownloadQueued ? AppResources.Waiting : Formats.DownloadProgress(status))}";
	}

	[RelayCommand]
	private void Cancel() => cancel(this);
}

public partial class DownloadsViewModel(DownloadManager downloads, ILocalLibrary library, SubsonicAccount account) : ObservableObject
{
	/// <summary>
	/// Kantenlänge der Vorschaubilder in Pixeln (groß genug auch für die Albumseite).
	/// </summary>
	public const int CoverSize = 480;

	/// <summary>
	/// Cover je Album, damit sie beim erneuten Anzeigen der Seite nicht neu gelesen werden.
	/// </summary>
	private readonly Dictionary<string, byte[]?> _covers = [];

	private CancellationTokenSource? _coverLoading;

	public ObservableCollection<DownloadedAlbumItem> Albums { get; } = [];

	/// <summary>
	/// Laufende und wartende Downloads, der laufende zuerst.
	/// </summary>
	public ObservableCollection<ActiveDownloadItem> Active { get; } = [];

	[ObservableProperty]
	public partial bool HasActive { get; set; }

	/// <summary>
	/// Belegter Speicher, groß in der Karte oben, z. B. "447,8 MB".
	/// </summary>
	[ObservableProperty]
	public partial string TotalSize { get; set; } = "";

	/// <summary>
	/// Z. B. "2 Alben · 15 Titel".
	/// </summary>
	[ObservableProperty]
	public partial string Summary { get; set; } = "";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasAlbums))]
	public partial bool IsEmpty { get; set; }

	public bool HasAlbums => !IsEmpty;

	/// <summary>
	/// Fehlermeldung; leer, wenn alles geklappt hat.
	/// </summary>
	[ObservableProperty]
	public partial string Error { get; set; } = "";

	[ObservableProperty]
	public partial bool IsLoading { get; set; }

	/// <summary>
	/// Ergebnis von "Fehlende Cover laden", z. B. "12 Cover nachgetragen".
	/// </summary>
	[ObservableProperty]
	public partial string CoverInfo { get; set; } = "";

	public static string FormatSize(long bytes) =>
		bytes >= 1024L * 1024 * 1024 ? $"{bytes / 1024d / 1024 / 1024:0.0} GB" : $"{bytes / 1024d / 1024:0.0} MB";


	/// <summary>
	/// Beim Anzeigen der Seite: Downloads laden und laufende mitverfolgen.
	/// </summary>
	public async Task AttachAsync()
	{
		downloads.StatusChanged += OnDownloadStatusChanged;
		SyncActive();
		await LoadAsync();
	}

	public void Detach() => downloads.StatusChanged -= OnDownloadStatusChanged;

	private void OnDownloadStatusChanged(object? sender, DownloadStatus status) =>
		MainThread.BeginInvokeOnMainThread(() =>
		{
			SyncActive();
			if (!status.IsActive)
			{
				// Fertig, abgebrochen oder fehlgeschlagen: Alben und Speicher neu zählen.
				_ = LoadAsync();
			}
		});

	/// <summary>
	/// Gleicht <see cref="Active"/> mit dem DownloadManager ab; vorhandene Einträge werden aktualisiert statt ersetzt,
	/// damit die Fortschrittsbalken nicht flackern.
	/// </summary>
	private void SyncActive()
	{
		var current = downloads.ActiveDownloads;
		for (var i = Active.Count - 1; i >= 0; i--)
		{
			if (current.All(s => s.Id != Active[i].Id))
			{
				Active.RemoveAt(i);
			}
		}

		for (var i = 0; i < current.Count; i++)
		{
			var item = Active.FirstOrDefault(a => a.Id == current[i].Id);
			if (item is null)
			{
				item = new ActiveDownloadItem(current[i].Id, a => downloads.Cancel(a.Id));
				Active.Insert(Math.Min(i, Active.Count), item);
			}
			else if (Active.IndexOf(item) is var index && index != i)
			{
				Active.Move(index, i);
			}

			item.Update(current[i]);
		}

		HasActive = Active.Count > 0;
		IsEmpty = Albums.Count == 0 && !HasActive;
	}

	/// <summary>
	/// Bettet in ältere Downloads das Cover vom Server ein, damit es auch in der Bibliothek
	/// und auf dem Sperrbildschirm zu sehen ist.
	/// </summary>
	[RelayCommand]
	private async Task EmbedMissingCoversAsync()
	{
		if (await account.GetClientAsync() is not { } client)
		{
			CoverInfo = AppResources.CoversNeedServer;
			return;
		}

		try
		{
			Error = "";
			CoverInfo = AppResources.CoversLoading;
			var result = await downloads.EmbedMissingCoversAsync(client);
			var embedded = result.Embedded switch
			{
				0 when result.Denied == 0 => AppResources.CoversNoneMissing,
				0 => null,
				1 => AppResources.CoversEmbeddedOne,
				_ => string.Format(AppResources.CoversEmbeddedMany, result.Embedded),
			};
			var denied = result.Denied > 0 ? string.Format(AppResources.CoversDenied, result.Denied) : null;
			CoverInfo = string.Join(" ", new[] { embedded, denied }.Where(s => s is not null));

			_covers.Clear();
			await LoadAsync();
		}
		catch (Exception ex)
		{
			CoverInfo = "";
			Error = Formats.Error(ex.Message);
		}
	}

	[RelayCommand]
	public async Task LoadAsync()
	{
		try
		{
			IsLoading = true;
			Error = "";
			await AdoptLocalFilesAsync();
			var albums = await downloads.GetDownloadedAlbumsAsync();
			Albums.Clear();
			foreach (var album in albums)
			{
				Albums.Add(new DownloadedAlbumItem(album, OpenAlbumAsync, DeleteAlbumAsync));
			}

			IsEmpty = albums.Count == 0 && !HasActive;
			TotalSize = FormatSize(albums.Sum(a => a.SizeBytes));
			Summary = $"{Formats.AlbumCount(albums.Count)} · {Formats.TrackCount(albums.Sum(a => a.Tracks.Count))}";

			_coverLoading?.Cancel();
			_coverLoading = new CancellationTokenSource();
			_ = LoadCoversAsync([.. Albums], _coverLoading.Token);
		}
		catch (Exception ex)
		{
			Error = Formats.Error(ex.Message);
		}
		finally
		{
			IsLoading = false;
		}
	}

	/// <summary>
	/// Dateien in Music/Narrimo/ (und dem alten Music/Bard/), die die App nicht (mehr) kennt – etwa nach einer Neuinstallation – mit aufnehmen.
	/// Ohne Leseberechtigung bleibt es bei den bekannten Downloads.
	/// </summary>
	private async Task AdoptLocalFilesAsync()
	{
		try
		{
			if (await library.RequestAccessAsync())
			{
				await downloads.AdoptLocalFilesAsync(await library.GetTracksAsync());
			}
		}
		catch (Exception)
		{
			// Bibliothek nicht lesbar: die bekannten Downloads trotzdem zeigen.
		}
	}

	/// <summary>
	/// Cover aus der ersten Datei des Albums, die eins hat. Auch von der Albumseite genutzt.
	/// </summary>
	public static Task<byte[]?> LoadCoverAsync(ILocalLibrary library, DownloadedAlbum album, CancellationToken cancellationToken = default) =>
		library.GetAlbumCoverAsync(album.Tracks.Select(DownloadManager.ToTrack), CoverSize, cancellationToken);

	private async Task LoadCoversAsync(IReadOnlyList<DownloadedAlbumItem> items, CancellationToken cancellationToken)
	{
		try
		{
			foreach (var item in items)
			{
				if (!_covers.TryGetValue(item.Album.AlbumId, out var cover))
				{
					cover = await LoadCoverAsync(library, item.Album, cancellationToken);
					_covers[item.Album.AlbumId] = cover;
				}

				if (cover is not null)
				{
					item.Cover = ImageSource.FromStream(() => new MemoryStream(cover));
				}
			}
		}
		catch (Exception)
		{
			// Neu geladen oder Cover nicht lesbar: dann bleibt der Platzhalter.
		}
	}

	// Offline-Ansicht: zeigt nur, was auf dem Gerät liegt, ohne den Server zu fragen.
	private Task OpenAlbumAsync(DownloadedAlbumItem item) =>
		Shell.Current.GoToAsync(nameof(DownloadedAlbumPage), new ShellNavigationQueryParameters { ["AlbumId"] = item.Album.AlbumId });

	private async Task DeleteAlbumAsync(DownloadedAlbumItem item)
	{
		var confirmed = await Dialogs.ConfirmAsync(
			AppResources.ConfirmDeleteDownloadTitle, string.Format(AppResources.ConfirmDeleteDownloadedAlbum, item.Album.Name, item.Subtitle, item.Size), AppResources.Delete, isDestructive: true);
		if (!confirmed)
		{
			return;
		}

		try
		{
			await downloads.DeleteAlbumAsync(item.Album.AlbumId);
		}
		catch (OperationCanceledException)
		{
			// Im Systemdialog abgelehnt: nichts zu tun.
		}
		catch (Exception ex)
		{
			await Dialogs.AlertAsync(AppResources.DeleteFailed, ex.Message);
		}

		await LoadAsync();
	}
}
