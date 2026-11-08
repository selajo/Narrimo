using Bard.App.Services;

namespace Bard.App;

public partial class App : Application
{
	// downloadNotifications wird nur angefordert, damit es ab dem Start auf Download-Ereignisse hört.
	public App(IDownloadNotifications downloadNotifications)
	{
		InitializeComponent();
		ThemeService.Apply();
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		return new Window(new AppShell());
	}
}