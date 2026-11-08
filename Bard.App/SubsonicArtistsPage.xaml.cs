using Bard.App.ViewModels;

namespace Bard.App;

public partial class SubsonicArtistsPage : ContentPage
{
	private readonly SubsonicArtistsViewModel _viewModel;

	public SubsonicArtistsPage(SubsonicArtistsViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = _viewModel = viewModel;
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await _viewModel.RefreshAsync();
	}
}
