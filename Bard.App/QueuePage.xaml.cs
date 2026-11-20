using Bard.App.Services;
using Bard.App.ViewModels;

namespace Bard.App;

public partial class QueuePage : ContentPage
{
	// Mindesthöhen in dp (eher zu knapp geschätzt: dann bleibt unten nur etwas mehr Luft als nötig).
	private const double MinBottomSpace = 24;
	private const double TrackRowHeight = 60;
	private const double HeaderHeight = 36;
	private const double HeaderWithInfoHeight = 48;

	private readonly QueueViewModel _viewModel;

	/// <summary>
	/// Soll oben stehen, sobald die Android-Liste da ist (beim ersten Öffnen kommt die Liste erst nach den Zeilen).
	/// </summary>
	private object? _pendingTopRow;

	/// <summary>
	/// Scrollposition vor dem Neuaufbau der Liste (oberste sichtbare Zeile und deren Abstand zum oberen Rand).
	/// </summary>
	private (int Position, int Offset)? _savedScroll;

	public QueuePage(QueueViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = _viewModel = viewModel;
		Loaded += (_, _) => ThemeService.UpdateModalStatusBar(this);
		_viewModel.Refreshing += (_, _) => SaveScroll();
		_viewModel.Refreshed += OnRefreshed;
		QueueList.SizeChanged += (_, _) => UpdateBottomSpace();
#if ANDROID
		QueueList.HandlerChanged += OnListHandlerChanged;
#endif
	}

	private static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(280);
	private bool _isClosing;

	/// <summary>
	/// Die Seite öffnet ohne System-Animation und mit durchsichtigem Hintergrund; den Inhalt schieben wir selbst hoch.
	/// Grund: Der erste Frame mit den Listenzeilen braucht gut 250 ms. Bei der System-Animation fiel er in die Animation,
	/// deren Anfang dann übersprungen wurde – die Seite sprang nur noch auf. Füllt man die Liste erst danach, ploppt
	/// stattdessen der Inhalt auf. So startet die Animation erst, wenn die Zeilen gezeichnet sind, und alles gleitet zusammen.
	/// </summary>
	protected override void OnAppearing()
	{
		base.OnAppearing();
		Sheet.TranslationY = Math.Max(Height, DeviceDisplay.MainDisplayInfo.Height); // bis zum Hereinschieben unten außerhalb
		_viewModel.Attach();
		_ = SlideInAsync();
	}

	private async Task SlideInAsync()
	{
		// Warten, bis der teure erste Frame durch ist: erst gelayoutet, dann noch einmal hinten anstellen.
		while (Sheet.Height <= 0)
		{
			await Task.Delay(16);
		}

		await Task.Delay(32);
		Sheet.TranslationY = Sheet.Height;
		await Sheet.TranslateToAsync(0, 0, (uint)SlideDuration.TotalMilliseconds, Easing.CubicOut);
		// Cover erst danach: sie einzusetzen kostet ebenfalls Frames.
		_viewModel.EnableCovers();
	}

	private async void OnCloseClicked(object? sender, EventArgs e) => await CloseAsync();

	protected override bool OnBackButtonPressed()
	{
		_ = CloseAsync();
		return true;
	}

	private async Task CloseAsync()
	{
		if (_isClosing)
		{
			return;
		}

		_isClosing = true;
		Sheet.CancelAnimations();
		await Sheet.TranslateToAsync(0, Sheet.Height, (uint)SlideDuration.TotalMilliseconds, Easing.CubicIn);
		await Shell.Current.GoToAsync("..", animate: false);
	}

	/// <summary>
	/// Beim Öffnen und bei jedem Titelwechsel steht "Jetzt läuft" oben, "Zuvor" erreicht man durch Hochscrollen.
	/// Sonst (z. B. nach dem Umsortieren) bleibt die Liste, wo sie war – das Neuaufbauen allein setzt sie auf den Anfang zurück.
	/// </summary>
	private void OnRefreshed(object? sender, bool currentChanged)
	{
		UpdateBottomSpace();
		if (currentChanged && _viewModel.CurrentHeader is { } header)
		{
			_pendingTopRow = header;
			ScrollPendingRowToTop();
		}
		else
		{
			RestoreScroll();
		}
	}

	private void SaveScroll()
	{
		_savedScroll = null;
#if ANDROID
		if (LayoutManager is { } layout && layout.FindFirstVisibleItemPosition() is >= 0 and var position)
		{
			_savedScroll = (position, layout.FindViewByPosition(position)?.Top ?? 0);
		}
#endif
	}

	private void RestoreScroll()
	{
#if ANDROID
		if (_savedScroll is { } saved && LayoutManager is { } layout)
		{
			layout.ScrollToPositionWithOffset(saved.Position, saved.Offset);
		}
#endif
		_savedScroll = null;
	}

#if ANDROID
	private AndroidX.RecyclerView.Widget.LinearLayoutManager? LayoutManager =>
		(QueueList.Handler?.PlatformView as AndroidX.RecyclerView.Widget.RecyclerView)?.GetLayoutManager()
			as AndroidX.RecyclerView.Widget.LinearLayoutManager;
#endif

	private void ScrollPendingRowToTop()
	{
		if (_pendingTopRow is not { } row)
		{
			return;
		}

#if ANDROID
		// MAUIs ScrollTo(…, Start) ohne Animation macht auf Android nur sichtbar – steht die Zeile schon
		// irgendwo im Bild, passiert nichts. Der LayoutManager setzt sie verlässlich an den oberen Rand,
		// auch wenn die Liste noch nicht fertig gelayoutet ist.
		if (LayoutManager is { } layout)
		{
			_pendingTopRow = null;
			layout.ScrollToPositionWithOffset(_viewModel.Rows.IndexOf(row), 0);
		}
#else
		_pendingTopRow = null;
		Dispatcher.Dispatch(() => QueueList.ScrollTo(row, position: ScrollToPosition.Start, animate: false));
#endif
	}

	private void UpdateBottomSpace()
	{
		var count = _viewModel.UpcomingCount;
		var belowTop = HeaderHeight + TrackRowHeight + (count > 0 ? HeaderWithInfoHeight + count * TrackRowHeight : 0);
		BottomSpace.HeightRequest = Math.Max(MinBottomSpace, QueueList.Height - belowTop);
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
			ScrollPendingRowToTop();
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
