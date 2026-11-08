using Bard.App.ViewModels;

namespace Bard.App.Controls;

/// <summary>
/// Leiste unten auf jeder Seite mit dem aktuellen Titel. Holt sich den gemeinsamen PlayerViewModel selbst,
/// damit die Seiten ihn nicht durchreichen müssen.
/// </summary>
public partial class MiniPlayer : ContentView
{
	public MiniPlayer()
	{
		InitializeComponent();
		BindingContext = IPlatformApplication.Current!.Services.GetRequiredService<PlayerViewModel>();
	}
}
