using Bard.App.Resources.Strings;
namespace Bard.App.Controls;

/// <summary>
/// Zahnrad oben rechts, das zur Einstellungsseite führt – auf jeder Hauptseite gleich.
/// </summary>
public class SettingsToolbarItem : ToolbarItem
{
	public SettingsToolbarItem()
	{
		Text = AppResources.Settings;
		// Kleiner als der Standard (30): Das gefüllte Zahnrad wirkt neben Symbolen aus Linien (Jahresrückblick) sonst klobig.
		var icon = new FontImageSource { FontFamily = Icons.FontFamily, Glyph = Icons.Settings, Size = 26 };
		icon.SetAppThemeColor(FontImageSource.ColorProperty, ToolbarIconColor.Light, ToolbarIconColor.Dark);
		IconImageSource = icon;
		Command = new Command(async () => await Shell.Current.GoToAsync(nameof(SettingsPage)));
	}
}
