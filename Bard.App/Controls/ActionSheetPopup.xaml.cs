using CommunityToolkit.Maui.Views;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.Controls;

/// <summary>
/// Eine Zeile im <see cref="ActionSheetPopup"/>. <see cref="IsDestructive"/> färbt sie rot (z. B. "Löschen").
/// </summary>
public partial class SheetAction(string text, string icon, bool isDestructive = false)
{
	public string Text { get; } = text;

	public string Icon { get; } = icon;

	public bool IsDestructive { get; } = isDestructive;

	public Color Color { get; private set; } = Colors.Gray;

	public Color? TextColor { get; private set; }

	internal Action<SheetAction>? OnSelected { get; set; }

	internal void ApplyColors()
	{
		Color = ConfirmPopup.Resource(IsDestructive ? "Error" : "Accent");
		TextColor = IsDestructive ? Color : null;
	}

	[RelayCommand]
	private void Select() => OnSelected?.Invoke(this);
}

/// <summary>
/// Auswahl von unten (Bottom Sheet), z. B. nach langem Drücken. Liefert den Text der gewählten Aktion oder null.
/// Siehe <see cref="Services.Dialogs"/>.
/// </summary>
public partial class ActionSheetPopup : Popup<string>
{
	public ActionSheetPopup(string title, IReadOnlyList<SheetAction> actions)
	{
		Title = title;
		Actions = actions;
		foreach (var action in actions)
		{
			action.ApplyColors();
			action.OnSelected = async selected => await CloseAsync(selected.Text);
		}

		InitializeComponent();
		BindingContext = this;

		// HorizontalOptions="Fill" allein reicht nicht: das Popup würde nur so breit wie sein Inhalt.
		WidthRequest = ScreenWidth - Margin.HorizontalThickness;
	}

	public string Title { get; }

	public IReadOnlyList<SheetAction> Actions { get; }

	internal static double ScreenWidth => DeviceDisplay.MainDisplayInfo.Width / DeviceDisplay.MainDisplayInfo.Density;

	private async void OnCancelClicked(object? sender, EventArgs e) => await CloseAsync(null!);
}
