using Bard.App.ViewModels;

namespace Bard.App;

public partial class ServerSettingsPage : ContentPage
{
	public ServerSettingsPage(ServerSettingsViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = viewModel;
	}
}
