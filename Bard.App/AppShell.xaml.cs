namespace Bard.App;

public partial class AppShell : Shell
{
	public AppShell()
	{
		InitializeComponent();

		Routing.RegisterRoute(nameof(SubsonicArtistPage), typeof(SubsonicArtistPage));
		Routing.RegisterRoute(nameof(SubsonicAlbumPage), typeof(SubsonicAlbumPage));
		Routing.RegisterRoute(nameof(LocalArtistPage), typeof(LocalArtistPage));
		Routing.RegisterRoute(nameof(LocalAlbumPage), typeof(LocalAlbumPage));
		Routing.RegisterRoute(nameof(CoverSearchPage), typeof(CoverSearchPage));
		Routing.RegisterRoute(nameof(SettingsPage), typeof(SettingsPage));
		Routing.RegisterRoute(nameof(PlayerPage), typeof(PlayerPage));
		Routing.RegisterRoute(nameof(QueuePage), typeof(QueuePage));
		Routing.RegisterRoute(nameof(DownloadsPage), typeof(DownloadsPage));
		Routing.RegisterRoute(nameof(DownloadedAlbumPage), typeof(DownloadedAlbumPage));
		Routing.RegisterRoute(nameof(YearInReviewPage), typeof(YearInReviewPage));
		Routing.RegisterRoute(nameof(PlaylistPage), typeof(PlaylistPage));
	}
}
