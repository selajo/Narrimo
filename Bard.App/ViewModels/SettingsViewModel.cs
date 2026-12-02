using Bard.App.Services;
using Bard.Core.Library;
using Bard.Core.Subsonic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Bard.App.Resources.Strings;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein Feld in einem Umschalter, z. B. Design (System, Hell, Dunkel) oder Sprache (System, Deutsch, English).
/// </summary>
public partial class SegmentOption(string name, string icon, object value, Action<SegmentOption> select) : ObservableObject
{
	public string Name { get; } = name;

	/// <summary>
	/// Leer für Felder ohne Symbol.
	/// </summary>
	public string Icon { get; } = icon;

	public object Value { get; } = value;

	[ObservableProperty]
	public partial bool IsSelected { get; set; }

	[RelayCommand]
	private void Select() => select(this);
}

public partial class SettingsViewModel : ObservableObject
{
	private readonly SubsonicAccount _account;
	private readonly IFolderCovers _folderCovers;
	private readonly BackupService _backup;

	public SettingsViewModel(SubsonicAccount account, IFolderCovers folderCovers, BackupService backup)
	{
		_account = account;
		_folderCovers = folderCovers;
		_backup = backup;
		CoverFolder = folderCovers.GrantedFolderName;
		ThemeOptions =
		[
			new SegmentOption(AppResources.ThemeSystem, Icons.BrightnessAuto, AppTheme.Unspecified, SelectTheme),
			new SegmentOption(AppResources.ThemeLight, Icons.LightMode, AppTheme.Light, SelectTheme),
			new SegmentOption(AppResources.ThemeDark, Icons.DarkMode, AppTheme.Dark, SelectTheme),
		];
		// Sprachnamen absichtlich nicht übersetzt: jeder soll seine eigene Sprache wiederfinden.
		LanguageOptions =
		[
			new SegmentOption(AppResources.LanguageSystem, Icons.Language, LanguageService.FollowSystem, SelectLanguage),
			new SegmentOption("Deutsch", "", LanguageService.German, SelectLanguage),
			new SegmentOption("English", "", LanguageService.English, SelectLanguage),
		];
		MarkSelected(ThemeOptions, ThemeService.Current);
		MarkSelected(LanguageOptions, LanguageService.Current);
		_ = LoadAsync();
	}

	public IReadOnlyList<SegmentOption> ThemeOptions { get; }

	public IReadOnlyList<SegmentOption> LanguageOptions { get; }

	public string Version { get; } = $"Narrimo {AppInfo.VersionString} ({AppInfo.BuildString})";

	private void SelectTheme(SegmentOption option)
	{
		ThemeService.Set((AppTheme)option.Value);
		MarkSelected(ThemeOptions, ThemeService.Current);
	}

	/// <summary>
	/// Texte stehen schon beim Aufbau der Seiten fest. Deshalb wird die Oberfläche neu aufgebaut
	/// und die Einstellungen gleich wieder geöffnet; die Wiedergabe läuft dabei weiter.
	/// Absichtlich nicht async: Am Ende einer async-Methode setzt .NET die Kultur auf den alten Wert zurück.
	/// </summary>
	private void SelectLanguage(SegmentOption option)
	{
		if (option.IsSelected)
		{
			return;
		}

		LanguageService.Set((string)option.Value);
		MarkSelected(LanguageOptions, LanguageService.Current);
#if ANDROID
		// Die Activity neu erzeugen statt nur die Shell auszutauschen: Eine zur Laufzeit ausgetauschte Shell legt den
		// Seiteninhalt unter Android hinter die Tab-Leiste, der Mini-Player ist dann verdeckt. Das neue Fenster
		// (App.CreateWindow) öffnet die Einstellungen gleich wieder.
		if (Platform.CurrentActivity is { } activity)
		{
			App.OpenSettingsInNextWindow = true;
			activity.Recreate();
			return;
		}
#endif
		if (Application.Current?.Windows.FirstOrDefault() is { } window)
		{
			var shell = new AppShell();
			window.Page = shell;
			shell.Dispatcher.Dispatch(() => _ = shell.GoToAsync(nameof(SettingsPage), animate: false));
		}
	}

	private static void MarkSelected(IEnumerable<SegmentOption> options, object current)
	{
		foreach (var option in options)
		{
			option.IsSelected = option.Value.Equals(current);
		}
	}

	/// <summary>
	/// Vorab-Singles in das Album ihres Ordners einsortieren.
	/// </summary>
	public bool MergeSingles
	{
		get => LibraryOptions.MergeSingles;
		set
		{
			LibraryOptions.MergeSingles = value;
			OnPropertyChanged();
		}
	}

	/// <summary>
	/// Freigegebener Ordner für Cover-Bilder; null, solange keiner freigegeben ist.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(CoverFolderText), nameof(PickCoverFolderText))]
	public partial string? CoverFolder { get; set; }

	public string CoverFolderText => CoverFolder is null ? AppResources.NoFolderGranted : string.Format(AppResources.FolderGranted, CoverFolder);

	public string PickCoverFolderText => CoverFolder is null ? AppResources.GrantFolder : AppResources.ChooseOtherFolder;

	[RelayCommand]
	private async Task PickCoverFolderAsync()
	{
		if (await _folderCovers.PickFolderAsync())
		{
			CoverFolder = _folderCovers.GrantedFolderName;
		}
	}

	[RelayCommand]
	private Task BackupAsync() => _backup.SaveAsync();

	[RelayCommand]
	private Task RestoreAsync() => _backup.RestoreAsync();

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
			Status = AppResources.EnterFullAddress;
			IsStatusError = true;
			return;
		}

		try
		{
			IsStatusError = false;
			Status = AppResources.Connecting;
			await _account.ConnectAsync(new SubsonicCredentials(serverUrl, Username.Trim(), Password));
			Status = AppResources.Connected;
		}
		catch (Exception ex)
		{
			Status = Formats.Error(ex.Message);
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
