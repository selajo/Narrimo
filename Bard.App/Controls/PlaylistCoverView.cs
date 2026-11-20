namespace Bard.App.Controls;

/// <summary>
/// Automatisches Playlist-Cover: vier Bilder als 2×2-Mosaik, ein einzelnes Bild oder – ohne Cover – das Playlist-Symbol.
/// Rundung und Hintergrund kommen vom umgebenden Border.
/// </summary>
public class PlaylistCoverView : ContentView
{
	public static readonly BindableProperty CoversProperty = BindableProperty.Create(
		nameof(Covers), typeof(IReadOnlyList<ImageSource>), typeof(PlaylistCoverView),
		propertyChanged: (view, _, _) => ((PlaylistCoverView)view).Rebuild());

	public static readonly BindableProperty IconSizeProperty = BindableProperty.Create(
		nameof(IconSize), typeof(double), typeof(PlaylistCoverView), 26d,
		propertyChanged: (view, _, _) => ((PlaylistCoverView)view).Rebuild());

	public PlaylistCoverView() => Rebuild();

	public IReadOnlyList<ImageSource>? Covers
	{
		get => (IReadOnlyList<ImageSource>?)GetValue(CoversProperty);
		set => SetValue(CoversProperty, value);
	}

	/// <summary>
	/// Größe des Platzhalter-Symbols.
	/// </summary>
	public double IconSize
	{
		get => (double)GetValue(IconSizeProperty);
		set => SetValue(IconSizeProperty, value);
	}

	private void Rebuild()
	{
		var covers = Covers ?? [];
		if (covers.Count == 0)
		{
			var icon = new Label
			{
				Text = Icons.QueueMusic,
				FontFamily = Icons.FontFamily,
				FontSize = IconSize,
				HorizontalOptions = LayoutOptions.Center,
				VerticalOptions = LayoutOptions.Center,
			};
			icon.SetAppThemeColor(Label.TextColorProperty, Resource("Primary"), Resource("AccentDark"));
			Content = icon;
			return;
		}

		if (covers.Count < 4)
		{
			Content = Tile(covers[0]);
			return;
		}

		var grid = new Grid
		{
			RowDefinitions = [new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Star)],
			ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)],
		};
		for (var i = 0; i < 4; i++)
		{
			grid.Add(Tile(covers[i]), i % 2, i / 2);
		}

		Content = grid;
	}

	private static Image Tile(ImageSource source) => new() { Source = source, Aspect = Aspect.AspectFill };

	private static Color Resource(string key) =>
		Application.Current?.Resources.TryGetValue(key, out var value) == true && value is Color color ? color : Colors.Gray;
}
