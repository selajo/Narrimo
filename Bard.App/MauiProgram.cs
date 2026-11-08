using Bard.App.ViewModels;
using Bard.Core.Audiobooks;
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
#endif
		// iOS: hier später eine AVPlayer-Implementierung von IPlayer registrieren.

		builder.Services.AddTransient<MainViewModel>();
		builder.Services.AddTransient<MainPage>();

#if DEBUG
		builder.Logging.AddDebug();
#endif

		return builder.Build();
	}
}
