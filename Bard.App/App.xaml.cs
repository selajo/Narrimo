using Bard.App.Services;
using Bard.Core.History;

namespace Bard.App;

public partial class App : Application
{
	// downloadNotifications und playHistory werden nur angefordert, damit sie ab dem Start
	// auf Download- bzw. Player-Ereignisse hören.
	public App(IDownloadNotifications downloadNotifications, PlayHistoryTracker playHistory)
	{
		LanguageService.Apply();
		InitializeComponent();
		ThemeService.Apply();
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		return new Window(new AppShell());
	}
}