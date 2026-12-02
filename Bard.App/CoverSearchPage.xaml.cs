using Bard.App.ViewModels;

namespace Bard.App;

public partial class CoverSearchPage : ContentPage
{
	private readonly CoverSearchViewModel _viewModel;

	public CoverSearchPage(CoverSearchViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = _viewModel = viewModel;
	}

	protected override void OnDisappearing()
	{
		_viewModel.CancelSearch();
		base.OnDisappearing();
	}

	protected override void OnSizeAllocated(double width, double height)
	{
		base.OnSizeAllocated(width, height);
		if (width > 0)
		{
			_viewModel.CoverSize = (width - 2 * ResultList.Margin.Left) / 2 - 12;
		}
	}
}
