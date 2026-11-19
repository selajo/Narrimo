using Bard.App.ViewModels;

namespace Bard.App;

public partial class PlayerPage : ContentPage
{
	public PlayerPage(PlayerViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
	}

	/// <summary>
	/// Cover quadratisch und so groß wie möglich: volle Breite, aber höchstens gut 40 % der Höhe,
	/// damit darunter Titel, Steuerung und "Als nächstes" Platz haben.
	/// </summary>
	protected override void OnSizeAllocated(double width, double height)
	{
		base.OnSizeAllocated(width, height);
		if (width > 0 && height > 0)
		{
			var size = Math.Min(width - 48, height * 0.42);
			CoverFrame.WidthRequest = size;
			CoverFrame.HeightRequest = size;
		}
	}
}
