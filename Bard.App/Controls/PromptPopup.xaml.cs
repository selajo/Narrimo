using Bard.App.Resources.Strings;
using CommunityToolkit.Maui.Views;

namespace Bard.App.Controls;

/// <summary>
/// Dialog mit einem Eingabefeld, z. B. für den Namen einer Playlist. Liefert den eingegebenen Text
/// (ohne Leerzeichen am Rand) oder null, wenn abgebrochen wurde. Siehe <see cref="Services.Dialogs"/>.
/// </summary>
public partial class PromptPopup : Popup<string>
{
	public PromptPopup(string title, string acceptText, string icon, string? initialText, string? placeholder)
	{
		Title = title;
		AcceptText = acceptText;
		CancelText = AppResources.Cancel;
		Icon = icon;
		Placeholder = placeholder ?? "";

		InitializeComponent();
		BindingContext = this;
		WidthRequest = Math.Min(ActionSheetPopup.ScreenWidth - Margin.HorizontalThickness, 400);

		Input.Text = initialText ?? "";
		UpdateAcceptButton();

		// Tastatur gleich zeigen; der Cursor steht am Ende des vorhandenen Namens.
		Opened += (_, _) => Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), () =>
		{
			Input.Focus();
			Input.CursorPosition = Input.Text?.Length ?? 0;
		});
	}

	public string Title { get; }

	public string AcceptText { get; }

	public string CancelText { get; }

	public string Icon { get; }

	public string Placeholder { get; }

	private string Value => Input.Text?.Trim() ?? "";

	private void OnTextChanged(object? sender, TextChangedEventArgs e) => UpdateAcceptButton();

	private void UpdateAcceptButton()
	{
		AcceptButton.IsEnabled = Value.Length > 0;
		AcceptButton.Opacity = AcceptButton.IsEnabled ? 1 : 0.5;
	}

	private async void OnAcceptClicked(object? sender, EventArgs e)
	{
		if (Value.Length > 0)
		{
			Input.Unfocus();
			await CloseAsync(Value);
		}
	}

	private async void OnCancelClicked(object? sender, EventArgs e)
	{
		Input.Unfocus();
		await CloseAsync(null!);
	}
}
