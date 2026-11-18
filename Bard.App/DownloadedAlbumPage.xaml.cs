using Bard.App.ViewModels;

namespace Bard.App;

public partial class DownloadedAlbumPage : ContentPage
{
	private readonly DownloadedAlbumViewModel _viewModel;

	public DownloadedAlbumPage(DownloadedAlbumViewModel viewModel)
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
