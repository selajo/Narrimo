using Bard.App.ViewModels;

namespace Bard.App;

public partial class YearInReviewPage : ContentPage
{
	private readonly YearInReviewViewModel _viewModel;

	public YearInReviewPage(YearInReviewViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = _viewModel = viewModel;
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		try
		{
			await _viewModel.LoadAsync();
		}
		catch (Exception ex)
		{
			System.Diagnostics.Debug.WriteLine($"Jahresrückblick konnte nicht geladen werden: {ex}");
		}
	}
}
