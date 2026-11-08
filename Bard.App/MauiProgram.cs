using Bard.App.ViewModels;
using Bard.Core.Audiobooks;
using Bard.Core.Library;
using Bard.Core.Playback;
using Microsoft.Extensions.Logging;

namespace Bard.App;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder
			.UseMauiApp<App>()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
			});

		builder.Services.AddSingleton<HttpClient>();
		builder.Services.AddSingleton<IAudiobookProgressStore>(_ =>
			new SqliteAudiobookProgressStore(Path.Combine(FileSystem.AppDataDirectory, "bard.db")));
		builder.Services.AddSingleton<AudiobookProgressTracker>();

#if ANDROID
		builder.Services.AddSingleton<IPlayer, Playback.AndroidPlayer>();
		builder.Services.AddSingleton<ILocalLibrary, Library.AndroidLocalLibrary>();
#endif
		// iOS: hier später Implementierungen von IPlayer und ILocalLibrary registrieren.

		builder.Services.AddTransient<AudiobooksViewModel>();
		builder.Services.AddTransient<AudiobooksPage>();
		builder.Services.AddTransient<LibraryViewModel>();
		builder.Services.AddTransient<LibraryPage>();
		builder.Services.AddTransient<MainViewModel>();
		builder.Services.AddTransient<MainPage>();

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
