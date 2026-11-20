using Bard.App.Controls;
using CommunityToolkit.Maui;
using CommunityToolkit.Maui.Extensions;
using Microsoft.Maui.Controls.Shapes;
using Bard.App.Resources.Strings;

namespace Bard.App.Services;

/// <summary>
/// Eigene Dialoge im Stil der App statt der Android-Standarddialoge (DisplayAlert/DisplayActionSheet).
/// </summary>
public static class Dialogs
{
	private static readonly Color Overlay = Color.FromRgba(0, 0, 0, 0.5);

	/// <summary>
	/// Rückfrage mit zwei Knöpfen. True, wenn <paramref name="accept"/> gewählt wurde.
	/// </summary>
	public static async Task<bool> ConfirmAsync(string title, string message, string accept, bool isDestructive = false)
	{
		var popup = new ConfirmPopup(title, message, accept, AppResources.Cancel, isDestructive ? Icons.Delete : Icons.Info, isDestructive);
		var result = await Shell.Current.CurrentPage.ShowPopupAsync<bool>(popup, Options(new RoundRectangle { CornerRadius = 28 }));
		return result.Result;
	}

	/// <summary>
	/// Hinweis mit nur einem "OK"-Knopf, z. B. bei Fehlern.
	/// </summary>
	public static Task AlertAsync(string title, string message) =>
		Shell.Current.CurrentPage.ShowPopupAsync<bool>(
			new ConfirmPopup(title, message, AppResources.Ok, null, Icons.Error, isDestructive: true),
			Options(new RoundRectangle { CornerRadius = 28 }));

	/// <summary>
	/// Auswahl von unten. Liefert den Text der gewählten Aktion oder null, wenn abgebrochen wurde.
	/// </summary>
	public static async Task<string?> ChooseAsync(string title, params SheetAction[] actions) =>
		(await ChooseActionAsync(title, actions))?.Text;

	/// <summary>
	/// Auswahl von unten. Liefert die gewählte Aktion selbst (samt <see cref="SheetAction.Tag"/>) oder null.
	/// </summary>
	public static async Task<SheetAction?> ChooseActionAsync(string title, IReadOnlyList<SheetAction> actions)
	{
		var result = await Shell.Current.CurrentPage.ShowPopupAsync<SheetAction>(
			new ActionSheetPopup(title, actions),
			Options(new RoundRectangle { CornerRadius = 28 }));
		return result.Result;
	}

	/// <summary>
	/// Eingabe eines kurzen Textes, z. B. eines Namens. Liefert den Text oder null, wenn abgebrochen wurde.
	/// </summary>
	public static async Task<string?> PromptAsync(string title, string accept, string icon, string? initialText = null, string? placeholder = null)
	{
		var result = await Shell.Current.CurrentPage.ShowPopupAsync<string>(
			new PromptPopup(title, accept, icon, initialText, placeholder),
			Options(new RoundRectangle { CornerRadius = 28 }));
		return string.IsNullOrWhiteSpace(result.Result) ? null : result.Result;
	}

	private static PopupOptions Options(Shape shape)
	{
		shape.StrokeThickness = 0;
		return new PopupOptions { Shape = shape, Shadow = null, PageOverlayColor = Overlay };
	}
}
