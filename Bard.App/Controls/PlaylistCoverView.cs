using Bard.Core.Playlists;

namespace Bard.App.Controls;

/// <summary>
/// Automatisches Playlist-Cover: als Album-Mosaik vier Bilder (2×2) oder ein einzelnes, als Titelbild eine aus dem Namen
/// berechnete Grafik. Hat ein Mosaik (noch) keine Cover, erscheint ebenfalls das Titelbild, ohne Namen das Playlist-Symbol.
/// Rundung und Hintergrund kommen vom umgebenden Border.
/// </summary>
public class PlaylistCoverView : ContentView
{
	public static readonly BindableProperty CoversProperty = Property(nameof(Covers), typeof(IReadOnlyList<ImageSource>), null);

	public static readonly BindableProperty TitleProperty = Property(nameof(Title), typeof(string), "");

	public static readonly BindableProperty CoverStyleProperty = Property(nameof(CoverStyle), typeof(PlaylistCoverStyle), PlaylistCoverStyle.Mosaic);

	public static readonly BindableProperty VariantProperty = Property(nameof(Variant), typeof(int), 0);

	public static readonly BindableProperty PaletteProperty = Property(nameof(Palette), typeof(IReadOnlyList<Hsl>), null);

	public static readonly BindableProperty IconSizeProperty = Property(nameof(IconSize), typeof(double), 26d);

	public PlaylistCoverView() => Rebuild();

	public IReadOnlyList<ImageSource>? Covers
	{
		get => (IReadOnlyList<ImageSource>?)GetValue(CoversProperty);
		set => SetValue(CoversProperty, value);
	}

	/// <summary>
	/// Name der Playlist, für das Titelbild.
	/// </summary>
	public string Title
	{
		get => (string)GetValue(TitleProperty);
		set => SetValue(TitleProperty, value);
	}

	public PlaylistCoverStyle CoverStyle
	{
		get => (PlaylistCoverStyle)GetValue(CoverStyleProperty);
		set => SetValue(CoverStyleProperty, value);
	}

	/// <summary>
	/// Variante des Titelbilds.
	/// </summary>
	public int Variant
	{
		get => (int)GetValue(VariantProperty);
		set => SetValue(VariantProperty, value);
	}

	/// <summary>
	/// Farben aus den Album-Covern für das Titelbild; ohne (oder leer) kommen die Farben aus dem Namen.
	/// </summary>
	public IReadOnlyList<Hsl>? Palette
	{
		get => (IReadOnlyList<Hsl>?)GetValue(PaletteProperty);
		set => SetValue(PaletteProperty, value);
	}

	/// <summary>
	/// Größe des Platzhalter-Symbols.
	/// </summary>
	public double IconSize
	{
		get => (double)GetValue(IconSizeProperty);
		set => SetValue(IconSizeProperty, value);
	}

	private static BindableProperty Property(string name, Type type, object? defaultValue) =>
		BindableProperty.Create(name, type, typeof(PlaylistCoverView), defaultValue,
			propertyChanged: (view, _, _) => ((PlaylistCoverView)view).Rebuild());

	private void Rebuild()
	{
		var covers = Covers ?? [];
		var title = Title ?? "";

		if (CoverStyle == PlaylistCoverStyle.Generated || covers.Count == 0)
		{
			Content = title.Trim().Length > 0
				? new GraphicsView { Drawable = new GeneratedCoverDrawable(GeneratedCover.Create(title, Variant, Palette), title), InputTransparent = true }
				: Placeholder();
			return;
		}

		if (covers.Count < PlaylistCovers.MosaicCount)
		{
			Content = Tile(covers[0]);
			return;
		}

		var grid = new Grid
		{
			RowDefinitions = [new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Star)],
			ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)],
			InputTransparent = true,
		};
		for (var i = 0; i < PlaylistCovers.MosaicCount; i++)
		{
			grid.Add(Tile(covers[i]), i % 2, i / 2);
		}

		Content = grid;
	}

	private Label Placeholder()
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
		return icon;
	}

	private static Image Tile(ImageSource source) => new() { Source = source, Aspect = Aspect.AspectFill, InputTransparent = true };

	private static Color Resource(string key) =>
		Application.Current?.Resources.TryGetValue(key, out var value) == true && value is Color color ? color : Colors.Gray;
}
