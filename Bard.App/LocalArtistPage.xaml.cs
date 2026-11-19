using Bard.App.ViewModels;

namespace Bard.App;

public partial class LocalArtistPage : ContentPage
{
	private readonly LocalArtistViewModel _viewModel;

	public LocalArtistPage(LocalArtistViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = _viewModel = viewModel;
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
