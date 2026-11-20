namespace Bard.App.Controls;

/// <summary>
/// Symbol oben in der Bibliothek, das zum Jahresrückblick führt.
/// </summary>
public class YearInReviewToolbarItem : ToolbarItem
{
	public YearInReviewToolbarItem()
	{
		Text = "Jahresrückblick";
		IconImageSource = new FontImageSource { FontFamily = Icons.FontFamily, Glyph = Icons.Insights, Color = Colors.White };
		Command = new Command(async () => await Shell.Current.GoToAsync(nameof(YearInReviewPage)));
	}
}
