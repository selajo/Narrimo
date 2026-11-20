using Bard.Core.Audiobooks;
using Bard.Core.Playback;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Bard.App.Services;

namespace Bard.App.ViewModels;

/// <summary>
/// Gemeinsamer Zustand für Mini-Player und Player-Seite. Singleton, damit alle Seiten dasselbe zeigen.
/// </summary>
public partial class PlayerViewModel : ObservableObject
{
	private readonly IPlayer _player;
	private readonly AudiobookProgressTracker _tracker;
	private readonly PlaylistService _playlists;
	private readonly IDispatcherTimer _timer;
	private string? _coverKey;
	private bool _isSeeking;
	private bool _isSeekingBook;

	public PlayerViewModel(IPlayer player, AudiobookProgressTracker tracker, PlaylistService playlists)
	{
		_player = player;
		_tracker = tracker;
		_playlists = playlists;
		_player.StateChanged += (_, _) => MainThread.BeginInvokeOnMainThread(Refresh);
		_player.TrackChanged += (_, _) => MainThread.BeginInvokeOnMainThread(Refresh);
		_player.QueueChanged += (_, _) => MainThread.BeginInvokeOnMainThread(UpdateQueueInfo);

		// Die Position meldet der Player nicht von selbst, deshalb zweimal pro Sekunde nachfragen.
		_timer = Application.Current!.Dispatcher.CreateTimer();
		_timer.Interval = TimeSpan.FromMilliseconds(500);
		_timer.Tick += (_, _) => UpdatePosition();

		Refresh();
	}

	[ObservableProperty]
	public partial bool HasTrack { get; set; }

	[ObservableProperty]
	public partial string Title { get; set; } = "";

	[ObservableProperty]
	public partial string? Artist { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasCover), nameof(HasNoCover))]
	public partial ImageSource? Cover { get; set; }

	public bool HasCover => Cover is not null;

	/// <summary>
	/// Für den Platzhalter mit Noten-Symbol (XAML kann bool nicht ohne Konverter umkehren).
	/// </summary>
	public bool HasNoCover => Cover is null;

	[ObservableProperty]
	public partial string PlayPauseText { get; set; } = Icons.Play;

	[ObservableProperty]
	public partial string PositionText { get; set; } = "0:00";

	[ObservableProperty]
	public partial string DurationText { get; set; } = "0:00";

	/// <summary>
	/// 0 bis 1. Wird beim Ziehen des Schiebereglers von der Seite gesetzt.
	/// </summary>
	[ObservableProperty]
	public partial double Progress { get; set; }

	/// <summary>
	/// True, solange ein Hörbuch läuft – dann zeigt die Player-Seite zusätzlich den Fortschritt im ganzen Buch.
	/// </summary>
	[ObservableProperty]
	public partial bool IsAudiobook { get; set; }

	/// <summary>
	/// 0 bis 1 über das ganze Buch. Wird beim Ziehen des Buch-Schiebereglers von der Seite gesetzt.
	/// </summary>
	[ObservableProperty]
	public partial double BookProgress { get; set; }

	[ObservableProperty]
	public partial string BookProgressText { get; set; } = "";

	[ObservableProperty]
	public partial bool IsShuffleEnabled { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(RepeatIcon), nameof(IsRepeatOn))]
	public partial RepeatMode RepeatMode { get; set; }

	public string RepeatIcon => RepeatMode == RepeatMode.One ? Icons.RepeatOne : Icons.Repeat;

	public bool IsRepeatOn => RepeatMode != RepeatMode.Off;

	/// <summary>
	/// Unten auf der Player-Seite, z. B. "Black Rainbow · Spiritbox"; leer, wenn nichts mehr folgt.
	/// </summary>
	[ObservableProperty]
	public partial string NextUpText { get; set; } = "";

	[RelayCommand]
	private Task TogglePlayPauseAsync() => _player.State switch
	{
		PlaybackState.Playing or PlaybackState.Buffering => _player.PauseAsync(),
		PlaybackState.Ended => RestartAsync(),
		_ => _player.ResumeAsync(),
	};

	[RelayCommand]
	private Task NextAsync() => _player.NextAsync();

	[RelayCommand]
	private Task ToggleShuffleAsync() => _player.SetShuffleAsync(!_player.IsShuffleEnabled);

	/// <summary>
	/// Aus → alle wiederholen → einen Titel wiederholen → aus.
	/// </summary>
	[RelayCommand]
	private Task CycleRepeatAsync() => _player.SetRepeatModeAsync(_player.RepeatMode switch
	{
		RepeatMode.Off => RepeatMode.All,
		RepeatMode.All => RepeatMode.One,
		_ => RepeatMode.Off,
	});

	[RelayCommand]
	private Task OpenQueueAsync() => Shell.Current.GoToAsync(nameof(QueuePage));

	/// <summary>
	/// Den laufenden Titel zu einer Playlist hinzufügen (nicht bei Hörbüchern).
	/// </summary>
	[RelayCommand]
	private Task AddToPlaylistAsync() =>
		_player.CurrentTrack is { } track && !IsAudiobook ? _playlists.AddToPlaylistAsync([track]) : Task.CompletedTask;

	[RelayCommand]
	private Task PreviousAsync() => _player.PreviousAsync();

	[RelayCommand]
	private void StartSeek() => _isSeeking = true;

	[RelayCommand]
	private async Task CompleteSeekAsync()
	{
		if (_player.Duration is { } duration)
		{
			await _player.SeekAsync(duration * Progress);
		}

		_isSeeking = false;
	}

	[RelayCommand]
	private void StartBookSeek() => _isSeekingBook = true;

	[RelayCommand]
	private async Task CompleteBookSeekAsync()
	{
		if (_tracker.CurrentBook is { } book)
		{
			var (index, position) = book.PositionAt(BookProgress);
			await _player.SeekAsync(index, position);
		}

		_isSeekingBook = false;
	}

	// Während des Ziehens schon anzeigen, wo man landen wird.
	partial void OnBookProgressChanged(double value)
	{
		if (_isSeekingBook && _tracker.CurrentBook is { } book)
		{
			var (index, position) = book.PositionAt(value);
			BookProgressText = Formats.BookProgress(book, index, position);
		}
	}

	[RelayCommand]
	private Task OpenPlayerAsync() => Shell.Current.GoToAsync(nameof(PlayerPage));

	[RelayCommand]
	private Task ClosePlayerAsync() => Shell.Current.GoToAsync("..");

	private async Task RestartAsync()
	{
		await _player.SeekAsync(TimeSpan.Zero);
		await _player.ResumeAsync();
	}

	private void Refresh()
	{
		var track = _player.CurrentTrack;
		HasTrack = track is not null;
		Title = track?.Title ?? "";
		Artist = track?.Artist;
		PlayPauseText = _player.State is PlaybackState.Playing or PlaybackState.Buffering ? Icons.Pause : Icons.Play;
		UpdateCover();
		UpdatePosition();
		UpdateQueueInfo();

		if (HasTrack && !_timer.IsRunning)
		{
			_timer.Start();
		}
		else if (!HasTrack && _timer.IsRunning)
		{
			_timer.Stop();
		}
	}

	/// <summary>
	/// Eingebettetes Cover bevorzugen, sonst das vom Server. Nur neu setzen, wenn es sich geändert hat,
	/// sonst flackert das Bild bei jedem Statuswechsel.
	/// </summary>
	private void UpdateCover()
	{
		var track = _player.CurrentTrack;
		var artwork = track is null ? null : _player.Artwork;
		var key = $"{track?.Id}|{artwork?.Length}";
		if (key == _coverKey)
		{
			return;
		}

		_coverKey = key;
		Cover = artwork is not null
			? ImageSource.FromStream(() => new MemoryStream(artwork))
			: track?.CoverUri is { } uri ? ImageSource.FromUri(uri) : null;
	}

	private void UpdateQueueInfo()
	{
		IsShuffleEnabled = _player.IsShuffleEnabled;
		RepeatMode = _player.RepeatMode;
		var upcoming = _player.UpcomingIndices;
		NextUpText = upcoming.Count > 0 && _player.Queue[upcoming[0]] is { } next
			? next.Artist is null ? next.Title : $"{next.Title} · {next.Artist}"
			: "";
	}

	private void UpdatePosition()
	{
		if (_isSeeking)
		{
			return;
		}

		var position = _player.Position;
		var duration = _player.Duration ?? TimeSpan.Zero;
		PositionText = Format(position);
		DurationText = Format(duration);
		Progress = duration > TimeSpan.Zero ? Math.Clamp(position / duration, 0, 1) : 0;
		UpdateBookProgress(position);
	}

	private void UpdateBookProgress(TimeSpan position)
	{
		var book = _tracker.CurrentBook;
		var index = book is not null && _player.CurrentTrack is { } track ? book.IndexOfTrack(track.Id) : -1;
		IsAudiobook = index >= 0;
		if (!IsAudiobook || _isSeekingBook)
		{
			return;
		}

		BookProgress = book!.FractionAt(index, position);
		BookProgressText = Formats.BookProgress(book, index, position);
	}

	internal static string Format(TimeSpan time) =>
		time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");
}
