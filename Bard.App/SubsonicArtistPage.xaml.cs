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

	protected override void OnDisappearing()
	{
		_viewModel.Detach();
		base.OnDisappearing();
	}
}
