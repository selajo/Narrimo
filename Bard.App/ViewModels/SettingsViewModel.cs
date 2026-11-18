using Bard.App.Services;
using Bard.Core.Library;
using Bard.Core.Subsonic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein Feld im Design-Umschalter (System, Hell, Dunkel).
/// </summary>
public partial class ThemeOption(string name, string icon, AppTheme theme, Action<ThemeOption> select) : ObservableObject
{
	public string Name { get; } = name;

	public string Icon { get; } = icon;

	public AppTheme Theme { get; } = theme;

	[ObservableProperty]
	public partial bool IsSelected { get; set; }

	[RelayCommand]
	private void Select() => select(this);
}

public partial class SettingsViewModel : ObservableObject
{
	private readonly SubsonicAccount _account;
	private readonly IFolderCovers _folderCovers;

	public SettingsViewModel(SubsonicAccount account, IFolderCovers folderCovers)
	{
		_account = account;
		_folderCovers = folderCovers;
		CoverFolder = folderCovers.GrantedFolderName;
		ThemeOptions =
		[
			new ThemeOption("System", Icons.BrightnessAuto, AppTheme.Unspecified, SelectTheme),
			new ThemeOption("Hell", Icons.LightMode, AppTheme.Light, SelectTheme),
			new ThemeOption("Dunkel", Icons.DarkMode, AppTheme.Dark, SelectTheme),
		];
		MarkSelectedTheme();
		_ = LoadAsync();
	}

	public IReadOnlyList<ThemeOption> ThemeOptions { get; }

	public string Version { get; } = $"Bard {AppInfo.VersionString} ({AppInfo.BuildString})";

	private void SelectTheme(ThemeOption option)
	{
		ThemeService.Set(option.Theme);
		MarkSelectedTheme();
	}

	private void MarkSelectedTheme()
	{
		foreach (var option in ThemeOptions)
		{
			option.IsSelected = option.Theme == ThemeService.Current;
		}
	}

	/// <summary>
	/// Freigegebener Ordner für Cover-Bilder; null, solange keiner freigegeben ist.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CoverFolderText), nameof(PickCoverFolderText))]
	public partial string? CoverFolder { get; set; }

	public string CoverFolderText => CoverFolder is null ? "Kein Ordner freigegeben" : $"Freigegeben: {CoverFolder}";

	public string PickCoverFolderText => CoverFolder is null ? "Ordner freigeben" : "Anderen Ordner wählen";

	[RelayCommand]
	private async Task PickCoverFolderAsync()
	{
		if (await _folderCovers.PickFolderAsync())
		{
			CoverFolder = _folderCovers.GrantedFolderName;
		}
	}

	[ObservableProperty]
	public partial string ServerUrl { get; set; } = "";

	[ObservableProperty]
	public partial string Username { get; set; } = "";

	[ObservableProperty]
	public partial string Password { get; set; } = "";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(PasswordToggleIcon))]
	public partial bool IsPasswordHidden { get; set; } = true;

	public string PasswordToggleIcon => IsPasswordHidden ? Icons.Visibility : Icons.VisibilityOff;

	[ObservableProperty]
	public partial string Status { get; set; } = "";

	/// <summary>
	/// True, wenn <see cref="Status"/> einen Fehler meldet (wird dann rot angezeigt).
	/// </summary>
	[ObservableProperty]
	public partial bool IsStatusError { get; set; }

	[RelayCommand]
	private void TogglePassword() => IsPasswordHidden = !IsPasswordHidden;

	[RelayCommand]
	private async Task ConnectAsync()
	{
		if (!Uri.TryCreate(ServerUrl.Trim(), UriKind.Absolute, out var serverUrl))
		{
			Status = "Bitte eine vollständige Adresse eingeben, z. B. https://music.example.com";
			IsStatusError = true;
			return;
		}

		try
		{
			IsStatusError = false;
			Status = "Verbinde …";
			await _account.ConnectAsync(new SubsonicCredentials(serverUrl, Username.Trim(), Password));
			Status = "Verbunden ✓";
		}
		catch (Exception ex)
		{
			Status = $"Fehler: {ex.Message}";
			IsStatusError = true;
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
