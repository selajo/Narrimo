using Bard.App.Resources.Strings;
using Bard.Core.Audiobooks;
using Bard.Core.Lyrics;
using Bard.Core.Models;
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
	private readonly LyricsProvider _lyrics;
	private readonly IDispatcherTimer _timer;
	private string? _coverKey;
	private byte[]? _coverArtwork;
	private Uri? _coverUri;
	private bool _isSeeking;
	private bool _isSeekingBook;

	private const string ShowLyricsKey = "ShowLyrics";
	private CancellationTokenSource? _lyricsLoad;
	private string? _lyricsTrackId;
	private SongLyrics? _currentLyrics;

	public PlayerViewModel(IPlayer player, AudiobookProgressTracker tracker, PlaylistService playlists, LyricsProvider lyrics)
	{
		_player = player;
		_tracker = tracker;
		_playlists = playlists;
		_lyrics = lyrics;
		_player.StateChanged += (_, _) => MainThread.BeginInvokeOnMainThread(Refresh);
		_player.TrackChanged += (_, _) => MainThread.BeginInvokeOnMainThread(Refresh);
		_player.QueueChanged += (_, _) => MainThread.BeginInvokeOnMainThread(UpdateQueueInfo);

		// Die Position meldet der Player nicht von selbst, deshalb zweimal pro Sekunde nachfragen.
		_timer = Application.Current!.Dispatcher.CreateTimer();
		_timer.Interval = TimeSpan.FromMilliseconds(500);
		_timer.Tick += (_, _) => UpdatePosition();

		ShowLyrics = Preferences.Get(ShowLyricsKey, false);
		Refresh();
	}

	/// <summary>
	/// Songtext statt Cover zeigen. Bleibt gespeichert, damit der Player beim nächsten Öffnen genauso aussieht.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsLyricsVisible))]
	public partial bool ShowLyrics { get; set; }

	/// <summary>
	/// Bei Hörbüchern gibt es keinen Songtext.
	/// </summary>
	public bool IsLyricsVisible => ShowLyrics && !IsAudiobook;

	/// <summary>
	/// True, solange der Player einen Titel noch öffnet. Dann soll der UI-Thread frei bleiben,
	/// weil Media3 darüber den Start meldet.
	/// </summary>
	public bool IsStarting => _player.State is PlaybackState.Idle or PlaybackState.Buffering;

	[ObservableProperty]
	public partial IReadOnlyList<LyricsLineItem> LyricsLines { get; set; } = [];

	/// <summary>
	/// "Wird geladen …" bzw. "Kein Songtext"; leer, sobald Zeilen da sind.
	/// </summary>
	[ObservableProperty]
	public partial string LyricsMessage { get; set; } = "";

	[ObservableProperty]
	public partial bool IsLyricsSynced { get; set; }

	/// <summary>
	/// Index der gerade gesungenen Zeile in <see cref="LyricsLines"/>; -1 vor der ersten Zeile oder bei reinem Text.
	/// Die Seite scrollt bei jeder Änderung dorthin.
	/// </summary>
	[ObservableProperty]
	public partial int CurrentLyricsIndex { get; set; } = -1;

	[RelayCommand]
	private void ToggleLyrics()
	{
		ShowLyrics = !ShowLyrics;
		Preferences.Set(ShowLyricsKey, ShowLyrics);
	}

	partial void OnShowLyricsChanged(bool value)
	{
		LoadLyricsIfNeeded();
		UpdateTimerInterval();
	}

	/// <summary>
	/// Antippen einer Zeile springt im Titel dorthin (nur bei synchronisiertem Text).
	/// </summary>
	public async Task SeekToLineAsync(LyricsLineItem line)
	{
		if (line.Start is { } start)
		{
			await _player.SeekAsync(start);
			UpdatePosition();
		}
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
	[NotifyPropertyChangedFor(nameof(IsLyricsVisible))]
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

		LoadLyricsIfNeeded();
	}

	/// <summary>
	/// Lädt den Songtext erst, wenn er auch angezeigt wird; bei einem anderen Titel wird der alte verworfen.
	/// </summary>
	private void LoadLyricsIfNeeded()
	{
		var track = _player.CurrentTrack;
		if (track?.Id == _lyricsTrackId && (_lyricsTrackId is not null || !IsLyricsVisible))
		{
			return;
		}

		_lyricsLoad?.Cancel();
		_lyricsLoad = null;
		_lyricsTrackId = null;
		_currentLyrics = null;
		LyricsLines = [];
		IsLyricsSynced = false;
		CurrentLyricsIndex = -1;
		LyricsMessage = "";

		if (track is null || !IsLyricsVisible)
		{
			return;
		}

		_lyricsTrackId = track.Id;
		LyricsMessage = AppResources.LyricsLoading;
		_lyricsLoad = new CancellationTokenSource();
		_ = LoadLyricsAsync(track, _lyricsLoad.Token);
	}

	private async Task LoadLyricsAsync(Track track, CancellationToken cancellationToken)
	{
		SongLyrics? lyrics;
		try
		{
			// Erst den Player loslegen lassen: Seine Befehle laufen über den UI-Thread, und das Lesen der Datei
			// stört ihn beim Öffnen. Sonst startet der Titel spürbar später (gemessen gut 0,2 s).
			var waited = TimeSpan.Zero;
			while (IsStarting && waited < MaxLyricsWait)
			{
				await Task.Delay(LyricsPollInterval, cancellationToken);
				waited += LyricsPollInterval;
			}

			lyrics = await Task.Run(() => _lyrics.GetAsync(track, cancellationToken), cancellationToken);
		}
		catch (OperationCanceledException)
		{
			return;
		}
		catch (Exception ex)
		{
			// Ein kaputter Songtext darf den Player nicht stören.
			System.Diagnostics.Debug.WriteLine($"Songtext für {track.Id} nicht lesbar: {ex}");
			lyrics = null;
		}

		if (cancellationToken.IsCancellationRequested)
		{
			return;
		}

		_currentLyrics = lyrics;
		IsLyricsSynced = lyrics?.IsSynced == true;
		CurrentLyricsIndex = -1;
		LyricsLines = lyrics?.Lines.Select(l => new LyricsLineItem(l, IsLyricsSynced)).ToList() ?? [];
		LyricsMessage = lyrics is null ? AppResources.LyricsNotFound : "";
		UpdateTimerInterval();
		UpdateLyricsLine(_player.Position);
	}

	/// <summary>
	/// Hebt die gerade gesungene Zeile hervor.
	/// </summary>
	private void UpdateLyricsLine(TimeSpan position)
	{
		if (_currentLyrics is not { IsSynced: true } lyrics || !IsLyricsVisible)
		{
			return;
		}

		// Etwas vorgreifen: Die Position wird nur alle paar hundert Millisekunden abgefragt.
		var index = lyrics.LineIndexAt(position + LyricsLead);
		if (index == CurrentLyricsIndex || index >= LyricsLines.Count)
		{
			return;
		}

		if (CurrentLyricsIndex >= 0 && CurrentLyricsIndex < LyricsLines.Count)
		{
			LyricsLines[CurrentLyricsIndex].IsCurrent = false;
		}

		if (index >= 0)
		{
			LyricsLines[index].IsCurrent = true;
		}

		CurrentLyricsIndex = index;
	}

	private static readonly TimeSpan LyricsLead = TimeSpan.FromMilliseconds(150);
	internal static readonly TimeSpan LyricsPollInterval = TimeSpan.FromMilliseconds(100);
	internal static readonly TimeSpan MaxLyricsWait = TimeSpan.FromSeconds(3);

	/// <summary>
	/// Mitlaufender Songtext braucht die Position öfter als der Schieberegler.
	/// </summary>
	private void UpdateTimerInterval() =>
		_timer.Interval = TimeSpan.FromMilliseconds(IsLyricsVisible && IsLyricsSynced ? 200 : 500);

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
		_coverArtwork = artwork;
		_coverUri = track?.CoverUri;
		Cover = CreateCover();
	}

	/// <summary>
	/// Eine eigene ImageSource für das aktuelle Cover. Für Ansichten, die es zur selben Zeit wie andere zeigen
	/// (der Mini-Player steckt in jeder Seite): Lädt dieselbe ImageSource mehrfach gleichzeitig, bricht MAUI den
	/// vorigen Ladevorgang ab und eine Ansicht bleibt leer.
	/// </summary>
	public ImageSource? CreateCover() =>
		_coverArtwork is { } artwork ? ImageSource.FromStream(() => new MemoryStream(artwork))
		: _coverUri is { } uri ? ImageSource.FromUri(uri)
		: null;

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
		UpdateLyricsLine(position);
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
