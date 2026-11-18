using Bard.App.ViewModels;

namespace Bard.App;

public partial class DownloadsPage : ContentPage
{
	private readonly DownloadsViewModel _viewModel;

	public DownloadsPage(DownloadsViewModel viewModel)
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
