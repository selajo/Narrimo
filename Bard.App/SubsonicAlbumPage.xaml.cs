using Bard.App.ViewModels;

namespace Bard.App;

public partial class SubsonicAlbumPage : ContentPage
{
	public SubsonicAlbumPage(SubsonicAlbumViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
	}
}
