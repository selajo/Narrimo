namespace Bard.App.Services;

/// <summary>
/// Hell, Dunkel oder wie das System – gespeichert in den Preferences und beim Start angewendet.
/// </summary>
public static class ThemeService
{
	private const string ThemeKey = "Theme";

	public static AppTheme Current => (AppTheme)Preferences.Get(ThemeKey, (int)AppTheme.Unspecified);

	/// <summary>
	/// AppTheme.Unspecified bedeutet: der Systemeinstellung folgen.
	/// </summary>
	public static void Set(AppTheme theme)
	{
		Preferences.Set(ThemeKey, (int)theme);
		Apply();
	}

	public static void Apply()
	{
		if (Application.Current is { } app)
		{
			app.UserAppTheme = Current;
		}
	}

	/// <summary>
	/// Statusleiste in der Farbe der Titelleiste ("Background" bzw. "BarDark"), mit dunklen Symbolen im hellen
	/// und hellen im dunklen Design. Android nimmt sonst fest colorPrimaryDark aus colors.xml.
	/// </summary>
	public static void UpdateStatusBar(AppTheme theme)
	{
#if ANDROID
		var dark = theme == AppTheme.Dark;
		if (Application.Current?.Resources.TryGetValue(dark ? "BarDark" : "Background", out var value) == true
			&& value is Color color)
		{
			CommunityToolkit.Maui.Core.Platform.StatusBar.SetColor(color);
			CommunityToolkit.Maui.Core.Platform.StatusBar.SetStyle(
				dark ? CommunityToolkit.Maui.Core.StatusBarStyle.LightContent : CommunityToolkit.Maui.Core.StatusBarStyle.DarkContent);
		}
#endif
	}

	/// <summary>
	/// Modale Seiten (Player, Warteschlange) liegen unter Android in einem eigenen Fenster ohne Titelleiste:
	/// Dort scheint der Seitenhintergrund durch die Statusleiste, die Symbole müssen im hellen Design also dunkel sein.
	/// Aufrufen, wenn die Seite geladen ist (Loaded) – bei OnAppearing hat sie noch keine Android-Ansicht.
	/// </summary>
	public static void UpdateModalStatusBar(Page page)
	{
#if ANDROID
		if (OperatingSystem.IsAndroidVersionAtLeast(30) && page.Handler?.PlatformView is Android.Views.View view)
		{
			var lightIcons = Application.Current?.RequestedTheme == AppTheme.Dark;
			view.WindowInsetsController?.SetSystemBarsAppearance(
				lightIcons ? 0 : (int)Android.Views.WindowInsetsControllerAppearance.LightStatusBars,
				(int)Android.Views.WindowInsetsControllerAppearance.LightStatusBars);
		}
#endif
	}
}
