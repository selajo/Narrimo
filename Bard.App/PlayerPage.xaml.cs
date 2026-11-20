using System.ComponentModel;
using Bard.App.Services;
using Bard.App.ViewModels;

namespace Bard.App;

public partial class PlayerPage : ContentPage
{
	private readonly PlayerViewModel _viewModel;

	public PlayerPage(PlayerViewModel viewModel)
	{
		InitializeComponent();
		BindingContext = _viewModel = viewModel;
		Loaded += (_, _) => ThemeService.UpdateModalStatusBar(this);
	}

	// Das ViewModel lebt länger als die Seite; deshalb nur abonnieren, solange sie sichtbar ist.
	protected override void OnAppearing()
	{
		base.OnAppearing();
		_viewModel.PropertyChanged += OnViewModelPropertyChanged;
		UpdateCoverSize();
		_ = ShowLyricsListWhenPlayingAsync();
	}

	/// <summary>
	/// Die Songtext-Liste erst aufbauen, wenn der Titel läuft: Viele Zeilen zu messen und zu zeichnen belegt den
	/// UI-Thread, über den Media3 den Start meldet – mit sichtbarem Songtext begann ein Titel sonst gut 0,2 s später.
	/// </summary>
	private async Task ShowLyricsListWhenPlayingAsync()
	{
		LyricsView.IsVisible = false;
		var waited = TimeSpan.Zero;
		while (_viewModel.IsStarting && waited < PlayerViewModel.MaxLyricsWait)
		{
			await Task.Delay(PlayerViewModel.LyricsPollInterval);
			waited += PlayerViewModel.LyricsPollInterval;
		}

		LyricsView.IsVisible = true;
		ScrollToCurrentLine(animate: false);
	}

	protected override void OnDisappearing()
	{
		_viewModel.PropertyChanged -= OnViewModelPropertyChanged;
		base.OnDisappearing();
	}

	protected override void OnSizeAllocated(double width, double height)
	{
		base.OnSizeAllocated(width, height);
		UpdateCoverSize();
	}

	private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		switch (e.PropertyName)
		{
			case nameof(PlayerViewModel.IsLyricsVisible) or nameof(PlayerViewModel.IsLyricsSynced):
				UpdateCoverSize();
				ScrollToCurrentLine(animate: false);
				break;
			case nameof(PlayerViewModel.LyricsLines):
				ScrollToCurrentLine(animate: false);
				break;
			case nameof(PlayerViewModel.CurrentLyricsIndex):
				ScrollToCurrentLine(animate: true);
				break;
		}
	}

	/// <summary>
	/// Cover quadratisch und so groß wie möglich: volle Breite, aber höchstens gut 40 % der Höhe,
	/// damit darunter Titel, Steuerung und "Als nächstes" Platz haben. Der Songtext erscheint in genau
	/// diesem Rahmen, damit beim Umschalten nichts verrutscht.
	/// </summary>
	private void UpdateCoverSize()
	{
		var (width, height) = (Width, Height);
		if (width <= 0 || height <= 0)
		{
			return;
		}

		var size = Math.Min(width - 48, height * 0.42);
		CoverFrame.WidthRequest = size;
		CoverFrame.HeightRequest = size;

		// Mitlaufender Text: Platz oben/unten, damit jede Zeile in die Mitte rücken kann. Reiner Text beginnt oben.
		var space = _viewModel.IsLyricsSynced ? size * 0.4 : 20;
		LyricsTopSpace.HeightRequest = space;
		LyricsBottomSpace.HeightRequest = space;
	}

	private void ScrollToCurrentLine(bool animate)
	{
		if (!_viewModel.IsLyricsVisible || _viewModel.LyricsLines.Count == 0)
		{
			return;
		}

		var index = Math.Max(0, _viewModel.CurrentLyricsIndex);
		// Erst nach dem Layout scrollen, sonst landet die Liste nach dem Neuladen an der falschen Stelle.
		Dispatcher.Dispatch(() =>
		{
			if (index < _viewModel.LyricsLines.Count)
			{
				LyricsView.ScrollTo(index, position: index == 0 && !_viewModel.IsLyricsSynced ? ScrollToPosition.Start : ScrollToPosition.Center, animate: animate);
			}
		});
	}

	private async void OnLyricsLineTapped(object? sender, TappedEventArgs e)
	{
		if ((sender as BindableObject)?.BindingContext is LyricsLineItem line)
		{
			await _viewModel.SeekToLineAsync(line);
		}
	}
}
