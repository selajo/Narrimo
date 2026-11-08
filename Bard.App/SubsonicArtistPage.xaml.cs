using Bard.App.ViewModels;

namespace Bard.App;

public partial class SubsonicArtistPage : ContentPage
{
	public SubsonicArtistPage(SubsonicArtistViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
	}
}
