using Bard.App.Resources.Strings;
namespace Bard.App.Controls;

/// <summary>
/// Symbol oben in der Bibliothek, das zum Jahresrückblick führt.
/// </summary>
public class YearInReviewToolbarItem : ToolbarItem
{
	public YearInReviewToolbarItem()
	{
		Text = AppResources.YearInReview;
		var icon = new FontImageSource { FontFamily = Icons.FontFamily, Glyph = Icons.Insights };
		icon.SetAppThemeColor(FontImageSource.ColorProperty, ToolbarIconColor.Light, ToolbarIconColor.Dark);
		IconImageSource = icon;
		Command = new Command(async () => await Shell.Current.GoToAsync(nameof(YearInReviewPage)));
	}
}
