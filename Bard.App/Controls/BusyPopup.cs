using CommunityToolkit.Maui.Views;

namespace Bard.App.Controls;

/// <summary>
/// Sperre mit Ladekreis und kurzem Text, solange etwas Längeres läuft (z. B. ein Cover einbetten).
/// Lässt sich nicht wegtippen. Siehe <see cref="Services.Dialogs.RunBusyAsync{T}"/>.
/// </summary>
public sealed class BusyPopup : Popup
{
	public BusyPopup(string text)
	{
		Padding = new Thickness(24);
		Margin = new Thickness(48, 0);
		HorizontalOptions = LayoutOptions.Center;
		VerticalOptions = LayoutOptions.Center;
		CanBeDismissedByTappingOutsideOfPopup = false;
		// Wie die anderen Dialoge: hell "Background", dunkel "SurfaceDark".
		var backgroundKey = Application.Current?.RequestedTheme == AppTheme.Dark ? "SurfaceDark" : "Background";
		BackgroundColor = Application.Current!.Resources.TryGetValue(backgroundKey, out var value) && value is Color color ? color : Colors.White;
		Content = new HorizontalStackLayout
		{
			Spacing = 16,
			Children =
			{
				new ActivityIndicator { IsRunning = true, Color = ConfirmPopup.Resource("Accent"), WidthRequest = 28, HeightRequest = 28 },
				new Label { Text = text, FontSize = 15, VerticalOptions = LayoutOptions.Center },
			},
		};
	}
}
