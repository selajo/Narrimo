using Bard.App.ViewModels;

namespace Bard.App;

public partial class SubsonicArtistPage : ContentPage
{
	private readonly SubsonicArtistViewModel _viewModel;

	public SubsonicArtistPage(SubsonicArtistViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = _viewModel = viewModel;
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await _viewModel.AttachAsync();
	}

	protected override void OnDisappearing()
	{
		_viewModel.Detach();
		base.OnDisappearing();
	}
}
