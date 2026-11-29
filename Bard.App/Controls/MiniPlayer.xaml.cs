using System.ComponentModel;
using Bard.App.ViewModels;

namespace Bard.App.Controls;

/// <summary>
/// Leiste unten auf jeder Seite mit dem aktuellen Titel. Holt sich den gemeinsamen PlayerViewModel selbst,
/// damit die Seiten ihn nicht durchreichen müssen.
/// </summary>
public partial class MiniPlayer : ContentView
{
	private readonly PlayerViewModel _player;

	public MiniPlayer()
	{
		InitializeComponent();
		_player = IPlatformApplication.Current!.Services.GetRequiredService<PlayerViewModel>();
		BindingContext = _player;

		// Nur abonnieren, solange die Leiste angezeigt wird: Der PlayerViewModel lebt so lange wie die App
		// und hielte sonst jede je erzeugte Seite fest.
		Loaded += (_, _) =>
		{
			_player.PropertyChanged += OnPlayerPropertyChanged;
			CoverImage.Source = _player.CreateCover();
		};
		Unloaded += (_, _) => _player.PropertyChanged -= OnPlayerPropertyChanged;
	}

	/// <summary>
	/// Eigene ImageSource statt Bindung an PlayerViewModel.Cover: Den Mini-Player gibt es auf mehreren Seiten zugleich,
	/// und dieselbe ImageSource gleichzeitig geladen bricht in MAUI den vorigen Ladevorgang ab.
	/// </summary>
	private void OnPlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName == nameof(PlayerViewModel.Cover))
		{
			CoverImage.Source = _player.CreateCover();
		}
	}
}
