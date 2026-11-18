using Bard.App.ViewModels;

namespace Bard.App;

public partial class DownloadedAlbumPage : ContentPage
{
	public DownloadedAlbumPage(DownloadedAlbumViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
	}
}
