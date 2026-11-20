namespace Bard.App.Controls;

/// <summary>
/// Farbe der Symbole oben in der Titelleiste, passend zu Shell.ForegroundColor in Styles.xaml.
/// </summary>
internal static class ToolbarIconColor
{
	public static Color Light => (Color)Application.Current!.Resources["Primary"];

	public static Color Dark => Colors.White;
}
