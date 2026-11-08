using Bard.App.Services;
using Bard.Core.Subsonic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
	private static readonly AppTheme[] ThemeOptions = [AppTheme.Unspecified, AppTheme.Light, AppTheme.Dark];

	private readonly SubsonicAccount _account;

	public SettingsViewModel(SubsonicAccount account)
	{
		_account = account;
		ThemeIndex = Math.Max(0, Array.IndexOf(ThemeOptions, ThemeService.Current));
		_ = LoadAsync();
	}

	/// <summary>
	/// Reihenfolge passend zu <see cref="ThemeOptions"/>.
	/// </summary>
	public IReadOnlyList<string> ThemeNames { get; } = ["System", "Hell", "Dunkel"];

	[ObservableProperty]
	public partial int ThemeIndex { get; set; }

	partial void OnThemeIndexChanged(int value)
	{
		if (value >= 0 && value < ThemeOptions.Length)
		{
			ThemeService.Set(ThemeOptions[value]);
		}
	}

	[ObservableProperty]
	public partial string ServerUrl { get; set; } = "";

	[ObservableProperty]
	public partial string Username { get; set; } = "";

	[ObservableProperty]
	public partial string Password { get; set; } = "";

	[ObservableProperty]
	public partial string Status { get; set; } = "";

	[RelayCommand]
	private async Task ConnectAsync()
	{
		if (!Uri.TryCreate(ServerUrl.Trim(), UriKind.Absolute, out var serverUrl))
		{
			Status = "Bitte eine vollständige Adresse eingeben, z. B. https://music.example.com";
			return;
		}

		try
		{
			Status = "Verbinde …";
			await _account.ConnectAsync(new SubsonicCredentials(serverUrl, Username.Trim(), Password));
			Status = "Verbunden ✓";
		}
		catch (Exception ex)
		{
			Status = $"Fehler: {ex.Message}";
		}
	}

	private async Task LoadAsync()
	{
		if (await _account.LoadCredentialsAsync() is { } credentials)
		{
			ServerUrl = credentials.ServerUrl.ToString();
			Username = credentials.Username;
			Password = credentials.Password;
		}
	}
}
