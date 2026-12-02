using Bard.App.Resources.Strings;
using Bard.App.Services;
using Bard.Core.Downloads;
using Bard.Core.History;
using Bard.Core.Lyrics;
using Bard.Core.Playback;

namespace Bard.App;

public partial class App : Application
{
	// downloadNotifications und playHistory werden nur angefordert, damit sie ab dem Start
	// auf Download- bzw. Player-Ereignisse hören.
	public App(
		IDownloadNotifications downloadNotifications,
		PlayHistoryTracker playHistory,
		DownloadManager downloads,
		LyricsProvider lyrics,
		SubsonicAccount account,
		ILyricsCacheNotifications lyricsNotifications,
		QueueKeeper queue,
		IPlayer player)
	{
		// Sonst bleibt der Player bei einer fehlenden Datei einfach stumm stehen; er springt selbst weiter.
		player.PlaybackFailed += (_, track) => MainThread.BeginInvokeOnMainThread(() =>
			_ = PlaylistService.ToastAsync(string.Format(AppResources.PlaybackFailed, track?.Title ?? AppResources.UnknownTitle)));
		LanguageService.Apply();
		InitializeComponent();
		ThemeService.Apply();
		RequestedThemeChanged += (_, e) => ThemeService.UpdateStatusBar(e.RequestedTheme);
		// Die Warteschlange vom letzten Mal pausiert laden (auf dem UI-Thread, wie der Player es verlangt).
		_ = queue.RestoreAsync();
		_ = Task.Run(() => CompleteDownloadsAsync(downloads, lyrics, account, lyricsNotifications));
	}

	/// <summary>
	/// Nach einem Sprachwechsel: Das neu erzeugte Fenster öffnet gleich wieder die Einstellungen.
	/// </summary>
	internal static bool OpenSettingsInNextWindow { get; set; }

	protected override Window CreateWindow(IActivationState? activationState)
	{
		var shell = new AppShell();
		var window = new Window(shell);
		window.Created += (_, _) => ThemeService.UpdateStatusBar(RequestedTheme);
		if (OpenSettingsInNextWindow)
		{
			OpenSettingsInNextWindow = false;
			shell.Dispatcher.Dispatch(() => _ = shell.GoToAsync(nameof(SettingsPage), animate: false));
		}

		return window;
	}

	/// <summary>
	/// Im Hintergrund nach dem Start: gefundene Dateien aus Music/Narrimo (und dem alten Music/Bard) ihren Subsonic-Titeln zuordnen und dann
	/// die Songtexte für Downloads nachtragen, die noch keinen haben, damit sie offline da sind.
	/// Kurz warten, damit der Start nicht gebremst wird. Den Fortschritt zeigt eine Benachrichtigung – aber nur,
	/// wenn es überhaupt etwas nachzutragen gibt.
	/// </summary>
	private static async Task CompleteDownloadsAsync(
		DownloadManager downloads, LyricsProvider lyrics, SubsonicAccount account, ILyricsCacheNotifications notifications)
	{
		try
		{
			await Task.Delay(TimeSpan.FromSeconds(5));
			if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet || await account.GetClientAsync() is not { } client)
			{
				return;
			}

			try
			{
				var relinked = await downloads.RelinkFoundFilesAsync(client);
				System.Diagnostics.Debug.WriteLine($"Gefundene Dateien zugeordnet: {relinked}");
			}
			catch (Exception ex) when (ex is HttpRequestException or Core.Subsonic.SubsonicException or System.Text.Json.JsonException)
			{
				// Dann eben nur die schon zugeordneten Downloads.
				System.Diagnostics.Debug.WriteLine($"Zuordnen fehlgeschlagen: {ex.Message}");
			}

			var result = await lyrics.CacheDownloadsAsync(client, new ImmediateProgress<LyricsCacheResult>(notifications.ShowProgress));
			if (result.Total > 0)
			{
				notifications.ShowResult(result);
			}
		}
		catch (Exception ex)
		{
			// Nur ein Komfort im Hintergrund – darf die App nie stören.
			System.Diagnostics.Debug.WriteLine($"Downloads vervollständigen fehlgeschlagen: {ex}");
		}
	}

	/// <summary>
	/// Meldet sofort und in der richtigen Reihenfolge (Progress&lt;T&gt; würde ohne SynchronizationContext
	/// über den Thread-Pool melden, dann kann "3 von 10" nach "4 von 10" ankommen).
	/// </summary>
	private sealed class ImmediateProgress<T>(Action<T> report) : IProgress<T>
	{
		public void Report(T value) => report(value);
	}
}
