using Bard.App.ViewModels;

namespace Bard.App;

public partial class SubsonicAlbumPage : ContentPage
{
	private readonly SubsonicAlbumViewModel _viewModel;

	public SubsonicAlbumPage(SubsonicAlbumViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = _viewModel = viewModel;
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		_viewModel.Attach();
	}

	protected override void OnDisappearing()
	{
		_viewModel.Detach();
		base.OnDisappearing();
	}
}
