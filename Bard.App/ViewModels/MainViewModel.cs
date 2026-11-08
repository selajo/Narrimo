using Bard.Core.Audiobooks;
using Bard.Core.Models;
using Bard.Core.Playback;
using Bard.Core.Subsonic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

/// <summary>
/// Vorläufige Testseite: Subsonic-Verbindung prüfen und einen Titel abspielen.
/// </summary>
public partial class MainViewModel : ObservableObject
{
	private readonly HttpClient _http;
	private readonly IPlayer _player;
	private readonly AudiobookProgressTracker _tracker;

	public MainViewModel(HttpClient http, IPlayer player, AudiobookProgressTracker tracker)
	{
		_http = http;
		_player = player;
		_tracker = tracker;
		_player.StateChanged += (_, _) => PlayerState = _player.State.ToString();

		ServerUrl = Preferences.Get(nameof(ServerUrl), "");
		Username = Preferences.Get(nameof(Username), "");
		_ = LoadPasswordAsync();
	}

	[ObservableProperty]
	public partial string ServerUrl { get; set; }

	[ObservableProperty]
	public partial string Username { get; set; }

	[ObservableProperty]
	public partial string Password { get; set; } = "";

	[ObservableProperty]
	public partial string Status { get; set; } = "";

	/// <summary>
	/// Subsonic-Song-ID oder eine direkte URL (https://…, file://…, content://…).
	/// </summary>
	[ObservableProperty]
	public partial string SongIdOrUrl { get; set; } = "";

	[ObservableProperty]
	public partial string PlayerState { get; set; } = nameof(PlaybackState.Idle);

	[RelayCommand]
	private async Task PingAsync()
	{
		try
		{
			Status = "Verbinde …";
			await CreateClient().PingAsync();
			await SaveCredentialsAsync();
			Status = "Verbunden ✓";
		}
		catch (Exception ex)
		{
			Status = $"Fehler: {ex.Message}";
		}
	}

	[RelayCommand]
	private async Task PlayAsync()
	{
		try
		{
			var input = SongIdOrUrl.Trim();
			var track = Uri.TryCreate(input, UriKind.Absolute, out var uri)
				? new Track(input, uri.Segments.LastOrDefault() ?? input, null, null, null, uri, TrackSource.Local)
				: new Track(input, $"Subsonic {input}", null, null, null, CreateClient().GetStreamUri(input), TrackSource.Subsonic);

			await _tracker.StopTrackingAsync();
			await _player.PlayAsync(track);
		}
		catch (Exception ex)
		{
			Status = $"Fehler: {ex.Message}";
		}
	}

	[RelayCommand]
	private Task TogglePauseAsync() =>
		_player.State == PlaybackState.Playing ? _player.PauseAsync() : _player.ResumeAsync();

	private SubsonicClient CreateClient() =>
		new(_http, new SubsonicCredentials(new Uri(ServerUrl), Username, Password));

	private async Task SaveCredentialsAsync()
	{
		Preferences.Set(nameof(ServerUrl), ServerUrl);
		Preferences.Set(nameof(Username), Username);
		await SecureStorage.SetAsync(nameof(Password), Password);
	}

	private async Task LoadPasswordAsync()
	{
		Password = await SecureStorage.GetAsync(nameof(Password)) ?? "";
	}
}
