using Bard.App.ViewModels;

namespace Bard.App;

public partial class QueuePage : ContentPage
{
	private readonly QueueViewModel _viewModel;

	public QueuePage(QueueViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = _viewModel = viewModel;
#if ANDROID
		QueueList.HandlerChanged += OnListHandlerChanged;
#endif
	}

	protected override void OnAppearing()
	{
		base.OnAppearing();
		_viewModel.Attach();

		// Beim Öffnen den laufenden Titel mittig zeigen: darüber noch ein Stück "Zuvor", darunter "Als nächstes".
		// Erst nach dem Layout, sonst kennt die Liste die Zeilen noch nicht.
		if (_viewModel.Current is { } current)
		{
			Dispatcher.Dispatch(() => QueueList.ScrollTo(current, position: ScrollToPosition.Center, animate: false));
		}
	}

	/// <summary>
	/// Kommt auf Android nach jedem einzelnen Platzwechsel, nicht erst beim Loslassen – deshalb nur vormerken.
	/// </summary>
	private void OnReorderCompleted(object? sender, EventArgs e)
	{
		_viewModel.NoteReorder();
#if !ANDROID
		_ = _viewModel.CommitReorderAsync();
#endif
	}

#if ANDROID
	/// <summary>
	/// Erkennt das Loslassen direkt an der Android-Liste. Die Activity bekommt davon nichts mit, weil MAUI
	/// modale Seiten wie diese in einem eigenen Dialogfenster zeigt. Sobald gezogen wird, nimmt die Liste
	/// alle Berührungen selbst entgegen – das Loslassen kommt also hier an.
	/// </summary>
	private void OnListHandlerChanged(object? sender, EventArgs e)
	{
		if (QueueList.Handler?.PlatformView is Android.Views.View list)
		{
			list.Touch += OnListTouch;
		}
	}

	private void OnListTouch(object? sender, Android.Views.View.TouchEventArgs e)
	{
		e.Handled = false; // nur mithören, Scrollen und Ziehen laufen normal weiter
		if (e.Event?.Action is Android.Views.MotionEventActions.Up or Android.Views.MotionEventActions.Cancel)
		{
			_ = _viewModel.CommitReorderAsync();
		}
	}
#endif

	protected override void OnDisappearing()
	{
		_viewModel.Detach();
		base.OnDisappearing();
	}
}
