namespace Bard.App;

public partial class AppShell : Shell
{
	public AppShell()
	{
		InitializeComponent();

		Routing.RegisterRoute(nameof(SubsonicArtistPage), typeof(SubsonicArtistPage));
		Routing.RegisterRoute(nameof(SubsonicAlbumPage), typeof(SubsonicAlbumPage));
		Routing.RegisterRoute(nameof(ServerSettingsPage), typeof(ServerSettingsPage));
		Routing.RegisterRoute(nameof(PlayerPage), typeof(PlayerPage));
	}
}
