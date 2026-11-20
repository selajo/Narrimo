using Bard.App.ViewModels;

namespace Bard.App;

public partial class PlaylistsPage : ContentPage
{
	private readonly PlaylistsViewModel _viewModel;

	public PlaylistsPage(PlaylistsViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = _viewModel = viewModel;
	}

	/// <summary>
	/// Bei jedem Anzeigen neu laden: Anzahl und Dauer ändern sich, wenn woanders Titel hinzugefügt wurden.
	/// </summary>
	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await _viewModel.LoadAsync();
	}
}
