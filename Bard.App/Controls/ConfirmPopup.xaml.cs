using CommunityToolkit.Maui.Views;

namespace Bard.App.Controls;

/// <summary>
/// Dialog in der Mitte des Bildschirms: Rückfrage mit zwei Knöpfen oder (ohne <paramref name="cancelText"/>) ein Hinweis mit "OK".
/// Liefert true, wenn bestätigt wurde. Siehe <see cref="Services.Dialogs"/>.
/// </summary>
public partial class ConfirmPopup : Popup<bool>
{
	public ConfirmPopup(string title, string message, string acceptText, string? cancelText, string icon, bool isDestructive)
	{
		Title = title;
		Message = message;
		AcceptText = acceptText;
		CancelText = cancelText ?? "";
		Icon = icon;
		IconColor = Resource(isDestructive ? "Error" : "Accent");

		InitializeComponent();
		BindingContext = this;
		WidthRequest = Math.Min(ActionSheetPopup.ScreenWidth - Margin.HorizontalThickness, 400);

		if (cancelText is null)
		{
			// Nur ein Knopf: über die ganze Breite.
			CancelButton.IsVisible = false;
			Grid.SetColumn(AcceptButton, 0);
			Grid.SetColumnSpan(AcceptButton, 2);
		}

		if (isDestructive)
		{
			AcceptButton.BackgroundColor = Resource("Error");
			AcceptButton.TextColor = IsDark ? Resource("Background") : Colors.White;
		}
	}

	public string Title { get; }

	public string Message { get; }

	public string AcceptText { get; }

	public string CancelText { get; }

	public string Icon { get; }

	public Color IconColor { get; }

	/// <summary>
	/// Farbe aus Colors.xaml, im dunklen Design die "…Dark"-Variante.
	/// </summary>
	internal static Color Resource(string key) =>
		Application.Current!.Resources.TryGetValue(IsDark ? $"{key}Dark" : key, out var value) && value is Color color ? color : Colors.Gray;

	private static bool IsDark => Application.Current?.RequestedTheme == AppTheme.Dark;

	private async void OnAcceptClicked(object? sender, EventArgs e) => await CloseAsync(true);

	private async void OnCancelClicked(object? sender, EventArgs e) => await CloseAsync(false);
}
