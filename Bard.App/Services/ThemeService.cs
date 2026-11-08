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
}
