using Bard.App.Services;
using Bard.Core.Subsonic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

public partial class ServerSettingsViewModel : ObservableObject
{
	private readonly SubsonicAccount _account;

	public ServerSettingsViewModel(SubsonicAccount account)
	{
		_account = account;
		_ = LoadAsync();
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
