using Bard.App.ViewModels;

namespace Bard.App;

public partial class PlaylistPage : ContentPage
{
	private readonly PlaylistViewModel _viewModel;

	public PlaylistPage(PlaylistViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = _viewModel = viewModel;
#if ANDROID
		TrackList.HandlerChanged += OnListHandlerChanged;
#endif
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		_viewModel.Attach();
	}

	protected override async void OnDisappearing()
	{
		_viewModel.Detach();
		base.OnDisappearing();
		await _viewModel.SaveOrderAsync();
	}

	/// <summary>
	/// Kommt auf Android nach jedem einzelnen Platzwechsel, nicht erst beim Loslassen – deshalb nur vormerken
	/// und beim Loslassen speichern (wie in der <see cref="QueuePage"/>).
	/// </summary>
	private void OnReorderCompleted(object? sender, EventArgs e)
	{
		_viewModel.NoteReorder();
#if !ANDROID
		_ = _viewModel.SaveOrderAsync();
#endif
	}

#if ANDROID
	private void OnListHandlerChanged(object? sender, EventArgs e)
	{
		if (TrackList.Handler?.PlatformView is Android.Views.View list)
		{
			list.Touch += OnListTouch;
		}
	}

	private void OnListTouch(object? sender, Android.Views.View.TouchEventArgs e)
	{
		e.Handled = false; // nur mithören, Scrollen und Ziehen laufen normal weiter
		if (e.Event?.Action is Android.Views.MotionEventActions.Up or Android.Views.MotionEventActions.Cancel)
		{
			_ = _viewModel.SaveOrderAsync();
		}
	}
#endif
}
