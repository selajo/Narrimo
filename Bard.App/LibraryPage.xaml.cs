using Bard.App.ViewModels;

namespace Bard.App;

public partial class LibraryPage : ContentPage
{
	private readonly LibraryViewModel _viewModel;

	public LibraryPage(LibraryViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = _viewModel = viewModel;
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		_viewModel.IsVisible = true;
		await _viewModel.EnsureLoadedAsync();
	}

	protected override void OnDisappearing()
	{
		base.OnDisappearing();
		_viewModel.IsVisible = false;
	}

	/// <summary>
	/// Cover im Album-Raster quadratisch halten: Breite einer Spalte abzüglich der Abstände.
	/// </summary>
	protected override void OnSizeAllocated(double width, double height)
	{
		base.OnSizeAllocated(width, height);
		if (width > 0)
		{
			_viewModel.AlbumCoverSize = (width - 2 * AlbumList.Margin.Left) / 2 - 12;
		}
	}
}
