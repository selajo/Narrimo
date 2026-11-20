using System.Collections.ObjectModel;
using Bard.Core.Library;
using Bard.Core.Models;
using Bard.Core.Playback;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Bard.App.Resources.Strings;
using Bard.App.Services;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein Titel in der Warteschlange. Antippen springt dorthin.
/// </summary>
public partial class QueueItem(Track track, int index, bool isCurrent, bool isPrevious, Func<QueueItem, Task> play) : ObservableObject
{
	public Track Track { get; } = track;

	/// <summary>
	/// Position in <see cref="IPlayer.Queue"/> (nicht in der angezeigten, evtl. gemischten Reihenfolge).
	/// </summary>
	public int Index { get; } = index;

	public bool IsCurrent { get; } = isCurrent;

	/// <summary>
	/// Schon gespielt; wird etwas blasser angezeigt.
	/// </summary>
	public bool IsPrevious { get; } = isPrevious;

	public string Subtitle { get; } = string.Join(" · ", new[] { track.Artist, track.Album }.Where(s => !string.IsNullOrWhiteSpace(s)));

	public string DurationText { get; } = track.Duration is { } duration ? PlayerViewModel.Format(duration) : "";

	/// <summary>
	/// Vom Server oder aus der Datei; wird im Hintergrund nachgereicht.
	/// </summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNoCover))]
	public partial ImageSource? Cover { get; set; }

	public bool HasNoCover => Cover is null;

	[RelayCommand]
	private Task PlayAsync() => play(this);
}

/// <summary>
/// Überschrift eines Abschnitts ("Zuvor", "Jetzt läuft", "Als nächstes") als eigene Zeile in der Liste.
/// Bewusst keine gruppierte CollectionView: dort bricht Android das Ziehen ab, sobald ein Titel die Abschnittsgrenze überquert.
/// </summary>
/// <param name="Info">Z. B. "12 Titel · 43 min · Zufallswiedergabe"; leer bei "Jetzt läuft".</param>
public sealed record QueueHeader(string Name, string Info);

/// <summary>
/// Wählt die Vorlage für Überschriften bzw. Titel in der Warteschlange.
/// </summary>
public sealed class QueueRowTemplateSelector : DataTemplateSelector
{
	public DataTemplate? HeaderTemplate { get; set; }

	public DataTemplate? TrackTemplate { get; set; }

	protected override DataTemplate OnSelectTemplate(object item, BindableObject container) =>
		(item is QueueHeader ? HeaderTemplate : TrackTemplate)!;
}

/// <summary>
/// Was schon lief, was gerade läuft und was als Nächstes kommt – in der echten Abspielreihenfolge,
/// bei Zufallswiedergabe also gemischt.
/// </summary>
public partial class QueueViewModel(IPlayer player, ILocalLibrary library) : ObservableObject
{
	private const int CoverSize = 160;

	/// <summary>
	/// Cover aus Dateien je Album, damit sie beim Aktualisieren der Liste nicht neu gelesen werden.
	/// </summary>
	private readonly Dictionary<string, byte[]?> _fileCovers = [];

	/// <summary>
	/// Media3 meldet beim Umsortieren jede einzelne Verschiebung; die Liste soll erst danach einmal neu aufgebaut werden.
	/// </summary>
	private static readonly TimeSpan RefreshDelay = TimeSpan.FromMilliseconds(200);

	private CancellationTokenSource? _coverLoading;
	private bool _refreshPending;

	/// <summary>
	/// Während gezogen wird: kein Neuaufbau der Liste, sonst bricht Android das Ziehen ab.
	/// </summary>
	private bool _isDragging;

	/// <summary>
	/// Überschriften (<see cref="QueueHeader"/>) und Titel (<see cref="QueueItem"/>) in einer flachen Liste.
	/// </summary>
	public ObservableCollection<object> Rows { get; } = [];

	/// <summary>
	/// Der laufende Titel.
	/// </summary>
	public QueueItem? Current { get; private set; }

	/// <summary>
	/// Überschrift "Jetzt läuft"; die Seite scrollt sie nach oben, "Zuvor" liegt darüber.
	/// </summary>
	public QueueHeader? CurrentHeader { get; private set; }

	/// <summary>
	/// Anzahl der Titel unter "Als nächstes"; die Seite braucht sie für den Leerraum am Ende.
	/// </summary>
	public int UpcomingCount { get; private set; }

	/// <summary>
	/// Nach jedem Neuaufbau der Liste. True, wenn ein anderer Titel läuft als beim letzten Mal
	/// (oder die Seite gerade geöffnet wurde) – dann soll die Seite wieder zum laufenden Titel scrollen.
	/// </summary>
	public event EventHandler<bool>? Refreshed;

	/// <summary>
	/// Kurz bevor die Liste geleert und neu aufgebaut wird; die Seite merkt sich hier die Scrollposition.
	/// </summary>
	public event EventHandler? Refreshing;

	private string? _shownCurrentId;

	/// <summary>
	/// Beim Anzeigen der Seite: Liste aufbauen und bei Titelwechsel oder neuer Reihenfolge aktualisieren.
	/// </summary>
	public void Attach()
	{
		player.TrackChanged += OnPlayerChanged;
		player.QueueChanged += OnPlayerChanged;
		Refresh();
	}

	public void Detach()
	{
		player.TrackChanged -= OnPlayerChanged;
		player.QueueChanged -= OnPlayerChanged;
		_coverLoading?.Cancel();
		_shownCurrentId = null;
		_coversEnabled = false;
	}

	/// <summary>
	/// Cover erst laden, wenn die Seite fertig hereingeglitten ist (siehe QueuePage); bis dahin bleiben die Platzhalter.
	/// </summary>
	private bool _coversEnabled;

	public void EnableCovers()
	{
		_coversEnabled = true;
		StartCoverLoading();
	}

	private void StartCoverLoading()
	{
		_coverLoading?.Cancel();
		if (!_coversEnabled || Current is null)
		{
			return;
		}

		// Der laufende und die nächsten Titel zuerst, weil man die beim Öffnen sieht.
		var items = Rows.OfType<QueueItem>().ToList();
		var current = items.IndexOf(Current);
		_coverLoading = new CancellationTokenSource();
		_ = LoadCoversAsync([.. items.Skip(current), .. Enumerable.Reverse(items.Take(current))], _coverLoading.Token);
	}

	/// <summary>
	/// Ein Titel wurde beim Ziehen um einen Platz verschoben; angewendet wird erst mit <see cref="CommitReorderAsync"/>.
	/// </summary>
	public void NoteReorder() => _isDragging = true;

	/// <summary>
	/// Nach dem Loslassen: die angezeigte Reihenfolge der Titel wird zur Abspielreihenfolge. Was über dem laufenden
	/// Titel liegt, gilt als gespielt; was darunter liegt, kommt als Nächstes. Die Überschriften zählen dabei nicht –
	/// wurde eine davon verschoben, rückt der anschließende Neuaufbau sie wieder an ihren Platz.
	/// </summary>
	public async Task CommitReorderAsync()
	{
		if (!_isDragging)
		{
			return;
		}

		_isDragging = false;
		var playOrder = Rows.OfType<QueueItem>().Select(i => i.Index).ToList();
		if (playOrder.Count == player.Queue.Count)
		{
			await player.ReorderAsync(playOrder);
		}

		ScheduleRefresh();
	}

	private void OnPlayerChanged(object? sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(ScheduleRefresh);

	private void ScheduleRefresh()
	{
		if (_refreshPending)
		{
			return;
		}

		_refreshPending = true;
		Application.Current!.Dispatcher.DispatchDelayed(RefreshDelay, () =>
		{
			_refreshPending = false;
			if (_isDragging)
			{
				// Nach dem Loslassen baut CommitReorderAsync die Liste ohnehin neu auf.
				return;
			}

			Refresh();
		});
	}

	private void Refresh()
	{
		var queue = player.Queue;
		var currentIndex = player.CurrentIndex;
		Refreshing?.Invoke(this, EventArgs.Empty);
		Rows.Clear();
		Current = null;
		CurrentHeader = null;
		UpcomingCount = 0;
		if (currentIndex < 0 || currentIndex >= queue.Count)
		{
			Refreshed?.Invoke(this, false);
			return;
		}

		var previous = player.PreviousIndices.Select(i => new QueueItem(queue[i], i, isCurrent: false, isPrevious: true, PlayAsync)).ToList();
		var upcoming = player.UpcomingIndices.Select(i => new QueueItem(queue[i], i, isCurrent: false, isPrevious: false, PlayAsync)).ToList();
		Current = new QueueItem(queue[currentIndex], currentIndex, isCurrent: true, isPrevious: false, PlayAsync);

		if (previous.Count > 0)
		{
			Rows.Add(new QueueHeader(AppResources.HeaderPrevious, Describe(previous)));
			previous.ForEach(Rows.Add);
		}

		CurrentHeader = new QueueHeader(AppResources.HeaderPlayingNow, "");
		Rows.Add(CurrentHeader);
		Rows.Add(Current);
		UpcomingCount = upcoming.Count;
		if (upcoming.Count > 0)
		{
			Rows.Add(new QueueHeader(AppResources.HeaderUpNext, Describe(upcoming, withModes: true)));
			upcoming.ForEach(Rows.Add);
		}

		StartCoverLoading();

		var currentChanged = Current.Track.Id != _shownCurrentId;
		_shownCurrentId = Current.Track.Id;
		Refreshed?.Invoke(this, currentChanged);
	}

	private string Describe(IReadOnlyList<QueueItem> items, bool withModes = false)
	{
		var duration = TimeSpan.FromTicks(items.Sum(i => i.Track.Duration?.Ticks ?? 0));
		return string.Join(" · ", new[]
		{
			Formats.TrackCount(items.Count),
			duration > TimeSpan.Zero ? Formats.ShortDuration(duration) : null,
			withModes && player.IsShuffleEnabled ? AppResources.ShuffleMode : null,
			withModes && player.RepeatMode == RepeatMode.All ? AppResources.RepeatAllHint : null,
		}.Where(s => s is not null));
	}

	private Task PlayAsync(QueueItem item) => player.SeekAsync(item.Index, TimeSpan.Zero);

	/// <summary>
	/// Server-Cover direkt per Adresse, sonst das in der Datei eingebettete (einmal je Album).
	/// Der laufende und die nächsten Titel zuerst, weil man die beim Öffnen sieht.
	/// </summary>
	private async Task LoadCoversAsync(IReadOnlyList<QueueItem> items, CancellationToken cancellationToken)
	{
		try
		{
			foreach (var item in items)
			{
				if (item.Track.CoverUri is { } uri)
				{
					item.Cover = ImageSource.FromUri(uri);
					continue;
				}

				var key = $"{item.Track.Folder}|{item.Track.Album}";
				if (!_fileCovers.TryGetValue(key, out var cover))
				{
					cover = await library.GetCoverThumbnailAsync(item.Track, CoverSize, cancellationToken);
					_fileCovers[key] = cover;
				}

				if (cover is not null)
				{
					item.Cover = ImageSource.FromStream(() => new MemoryStream(cover));
				}
			}
		}
		catch (Exception)
		{
			// Liste neu aufgebaut oder Cover nicht lesbar: dann bleibt der Platzhalter.
		}
	}
}
