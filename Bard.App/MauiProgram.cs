using Bard.App.Services;
using Bard.App.ViewModels;
using Bard.Core.Audiobooks;
using Bard.Core.Backup;
using Bard.Core.Downloads;
using Bard.Core.History;
using Bard.Core.Library;
using Bard.Core.Lyrics;
using Bard.Core.Playback;
using Bard.Core.Playlists;
using CommunityToolkit.Maui;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bard.App;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.UseMauiCommunityToolkit()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
				fonts.AddFont("MaterialIcons-Regular.ttf", Icons.FontFamily);
			});

		builder.Services.AddSingleton<HttpClient>();
		builder.Services.AddSingleton<IAudiobookProgressStore>(_ =>
			new SqliteAudiobookProgressStore(Path.Combine(FileSystem.AppDataDirectory, "bard.db")));
		builder.Services.AddSingleton<AudiobookProgressTracker>();
		builder.Services.AddSingleton<ISavedQueueStore>(_ =>
			new JsonSavedQueueStore(Path.Combine(FileSystem.AppDataDirectory, "queue.json")));
		builder.Services.AddSingleton<QueueKeeper>();
		builder.Services.AddSingleton<SubsonicAccount>();
		builder.Services.AddSingleton<IDownloadStore>(_ =>
			new SqliteDownloadStore(Path.Combine(FileSystem.AppDataDirectory, "bard.db")));
		// Eigene Datenbank, damit der Cache nicht in die Android-Sicherung wandert (siehe Platforms/Android/Resources/xml).
		builder.Services.AddSingleton<ILyricsStore>(_ =>
			new SqliteLyricsStore(Path.Combine(FileSystem.AppDataDirectory, "lyrics.db"), Path.Combine(FileSystem.AppDataDirectory, "bard.db")));
		builder.Services.AddSingleton(services =>
		{
			var account = services.GetRequiredService<SubsonicAccount>();
			return new LyricsProvider(
				services.GetRequiredService<ILyricsStore>(),
				services.GetRequiredService<IDownloadStore>(),
				services.GetRequiredService<IAudioFileOpener>(),
				account.GetClientAsync);
		});
		builder.Services.AddSingleton(services =>
		{
			var downloads = ActivatorUtilities.CreateInstance<DownloadManager>(services);
			downloads.FilesChanged += (_, _) => WeakReferenceMessenger.Default.Send(new LocalFilesChanged());
			return downloads;
		});
		builder.Services.AddSingleton<IPlayHistoryStore>(_ =>
			new SqlitePlayHistoryStore(Path.Combine(FileSystem.AppDataDirectory, "bard.db")));
		builder.Services.AddSingleton<IPlaylistStore>(_ =>
			new SqlitePlaylistStore(Path.Combine(FileSystem.AppDataDirectory, "bard.db")));
		builder.Services.AddSingleton<PlaylistService>();
		builder.Services.AddSingleton(_ => new AppBackup(Path.Combine(FileSystem.AppDataDirectory, "bard.db")));
		builder.Services.AddSingleton<BackupService>();
		builder.Services.AddSingleton<PlaylistCoverService>();
		// MusicBrainz verlangt einen User-Agent mit App-Name, Version und Kontakt (hier: die Projektseite).
		builder.Services.AddSingleton(services => new MusicBrainzCoverSearch(
			services.GetRequiredService<HttpClient>(),
			$"Narrimo/{AppInfo.VersionString} ( https://github.com/selajo/Narrimo )"));
		builder.Services.AddSingleton<LocalCoverWriter>();
		builder.Services.AddSingleton<CoverService>();
		// Hörbuch-Kapitel zählen nicht für den Jahresrückblick.
		builder.Services.AddSingleton(services =>
		{
			var audiobooks = services.GetRequiredService<AudiobookProgressTracker>();
			return new PlayHistoryTracker(
				services.GetRequiredService<IPlayer>(),
				services.GetRequiredService<IPlayHistoryStore>(),
				track => audiobooks.CurrentBook?.IndexOfTrack(track.Id) >= 0);
		});

#if ANDROID
		builder.Services.AddSingleton<IPlayer, Playback.AndroidPlayer>();
		builder.Services.AddSingleton<ILocalLibrary, Library.AndroidLocalLibrary>();
		builder.Services.AddSingleton<IFolderCovers, Library.AndroidFolderCovers>();
		builder.Services.AddSingleton<IAudioFileOpener, Library.AndroidAudioFileOpener>();
		builder.Services.AddSingleton<IMediaFileWriter, Downloads.AndroidMediaFileWriter>();
		builder.Services.AddSingleton<IImageConverter, Downloads.AndroidImageConverter>();
		builder.Services.AddSingleton<IDownloadNotifications, Downloads.AndroidDownloadNotifications>();
		builder.Services.AddSingleton<ILyricsCacheNotifications, Downloads.AndroidLyricsCacheNotifications>();

		// Android unterstreicht Such- und Eingabefelder; das passt nicht zum abgerundeten Hintergrund (Style "InputField").
		Microsoft.Maui.Handlers.SearchBarHandler.Mapper.AppendToMapping("NoUnderline", (handler, _) =>
			handler.PlatformView.FindViewById(Resource.Id.search_plate)?.SetBackgroundColor(Android.Graphics.Color.Transparent));
		Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("NoUnderline", (handler, _) =>
			handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent));
#endif
		// iOS: hier später Implementierungen von IPlayer, ILocalLibrary, IFolderCovers, IAudioFileOpener, IMediaFileWriter, IImageConverter, IDownloadNotifications und ILyricsCacheNotifications registrieren.

		builder.Services.AddSingleton<PlayerViewModel>();
		builder.Services.AddTransient<PlayerPage>();
		builder.Services.AddTransient<QueueViewModel>();
		builder.Services.AddTransient<QueuePage>();
		builder.Services.AddTransient<AudiobooksViewModel>();
		builder.Services.AddTransient<AudiobooksPage>();
		builder.Services.AddTransient<LibraryViewModel>();
		builder.Services.AddTransient<LibraryPage>();
		builder.Services.AddTransient<LocalArtistViewModel>();
		builder.Services.AddTransient<LocalArtistPage>();
		builder.Services.AddTransient<LocalAlbumViewModel>();
		builder.Services.AddTransient<LocalAlbumPage>();
		builder.Services.AddTransient<CoverSearchViewModel>();
		builder.Services.AddTransient<CoverSearchPage>();
		builder.Services.AddTransient<SubsonicArtistsViewModel>();
		builder.Services.AddTransient<SubsonicArtistsPage>();
		builder.Services.AddTransient<SubsonicArtistViewModel>();
		builder.Services.AddTransient<SubsonicArtistPage>();
		builder.Services.AddTransient<SubsonicAlbumViewModel>();
		builder.Services.AddTransient<SubsonicAlbumPage>();
		builder.Services.AddTransient<DownloadsViewModel>();
		builder.Services.AddTransient<DownloadsPage>();
		builder.Services.AddTransient<DownloadedAlbumViewModel>();
		builder.Services.AddTransient<DownloadedAlbumPage>();
		builder.Services.AddTransient<SettingsViewModel>();
		builder.Services.AddTransient<SettingsPage>();
		builder.Services.AddTransient<YearInReviewViewModel>();
		builder.Services.AddTransient<YearInReviewPage>();
		builder.Services.AddTransient<PlaylistsViewModel>();
		builder.Services.AddTransient<PlaylistsPage>();
		builder.Services.AddTransient<PlaylistViewModel>();
		builder.Services.AddTransient<PlaylistPage>();

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
