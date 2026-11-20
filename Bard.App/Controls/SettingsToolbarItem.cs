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
		IconImageSource = new FontImageSource { FontFamily = Icons.FontFamily, Glyph = Icons.Settings, Color = Colors.White };
		Command = new Command(async () => await Shell.Current.GoToAsync(nameof(SettingsPage)));
	}
}
