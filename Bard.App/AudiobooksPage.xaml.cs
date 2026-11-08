using Bard.App.ViewModels;

namespace Bard.App;

public partial class AudiobooksPage : ContentPage
{
	private readonly AudiobooksViewModel _viewModel;

	public AudiobooksPage(AudiobooksViewModel viewModel)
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
