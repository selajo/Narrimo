using Bard.App.ViewModels;

namespace Bard.App;

public partial class LocalAlbumPage : ContentPage
{
	private readonly LocalAlbumViewModel _viewModel;

	public LocalAlbumPage(LocalAlbumViewModel viewModel)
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
