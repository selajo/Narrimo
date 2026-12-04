using Android.Content;
using AndroidX.Media3.Common;
using AndroidX.Media3.Session;
using Bard.Core.Models;
using Bard.Core.Playback;
using IPlayer = Bard.Core.Playback.IPlayer;

namespace Bard.App.Playback;

/// <summary>
/// Steuert den <see cref="PlaybackService"/> über einen Media3-MediaController.
/// Alle Aufrufe müssen vom Main-Thread kommen (Vorgabe von Media3).
/// </summary>
public sealed class AndroidPlayer : IPlayer
{
    private const int StateBuffering = 2;
    private const int StateEnded = 4;

    // Player.REPEAT_MODE_* und C.INDEX_UNSET aus Media3.
    private const int RepeatModeOff = 0;
    private const int RepeatModeOne = 1;
    private const int RepeatModeAll = 2;
    private const int IndexUnset = -1;

    /// <summary>
    /// Markiert mit "Als Nächstes abspielen" eingereihte Titel; der <see cref="PlaybackService"/> hält sie
    /// damit auch bei Zufallswiedergabe direkt hinter dem aktuellen.
    /// </summary>
    internal const string PlayNextExtra = "bard.playNext";

    private readonly Context _context = Android.App.Application.Context;
    private Task<MediaController>? _connecting;
    private MediaController? _controller;

    /// <summary>
    /// Die Titel der Warteschlange nach ID. Die Reihenfolge kommt immer aus Media3 (MediaId = Track.Id),
    /// damit sie auch direkt nach dem Umsortieren stimmt.
    /// </summary>
    private readonly Dictionary<string, Track> _tracks = [];

    public PlaybackState State { get; private set; } = PlaybackState.Idle;

    public Track? CurrentTrack =>
        _controller?.CurrentMediaItem?.MediaId is { } id ? _tracks.GetValueOrDefault(id) : null;

    public TimeSpan Position => _controller is { } c ? TimeSpan.FromMilliseconds(c.CurrentPosition) : TimeSpan.Zero;

    // Media3 meldet eine unbekannte Länge als C.TIME_UNSET (negativ).
    public TimeSpan? Duration => _controller is { Duration: > 0 } c ? TimeSpan.FromMilliseconds(c.Duration) : null;

    public bool HasNext => _controller?.HasNextMediaItem ?? false;

    public IReadOnlyList<Track> Queue
    {
        get
        {
            if (_controller is not { } c)
            {
                return [];
            }

            var queue = new List<Track>(c.MediaItemCount);
            for (var i = 0; i < c.MediaItemCount; i++)
            {
                if (c.GetMediaItemAt(i)?.MediaId is not { } id || !_tracks.TryGetValue(id, out var track))
                {
                    return []; // z. B. nach einem App-Neustart, während der Dienst noch eine alte Liste hält
                }

                queue.Add(track);
            }

            return queue;
        }
    }

    public int CurrentIndex => CurrentTrack is null ? -1 : _controller!.CurrentMediaItemIndex;

    public IReadOnlyList<int> UpcomingIndices => WalkPlayOrder(forward: true);

    public IReadOnlyList<int> PreviousIndices
    {
        get
        {
            var indices = WalkPlayOrder(forward: false);
            indices.Reverse();
            return indices;
        }
    }

    /// <summary>
    /// Media3 kennt die Abspielreihenfolge (auch die gemischte) über die Timeline; die laufen wir vom aktuellen Titel aus ab.
    /// </summary>
    private List<int> WalkPlayOrder(bool forward)
    {
        if (_controller is not { } c || CurrentIndex < 0 || c.CurrentTimeline is not { } timeline)
        {
            return [];
        }

        int Step(int i) => forward
            ? timeline.GetNextWindowIndex(i, RepeatModeOff, c.ShuffleModeEnabled)
            : timeline.GetPreviousWindowIndex(i, RepeatModeOff, c.ShuffleModeEnabled);

        var indices = new List<int>();
        var index = Step(CurrentIndex);
        while (index != IndexUnset && index < c.MediaItemCount && indices.Count < c.MediaItemCount)
        {
            indices.Add(index);
            index = Step(index);
        }

        return indices;
    }

    public bool IsShuffleEnabled => _controller?.ShuffleModeEnabled ?? false;

    public RepeatMode RepeatMode => _controller?.RepeatMode switch
    {
        RepeatModeOne => RepeatMode.One,
        RepeatModeAll => RepeatMode.All,
        _ => RepeatMode.Off,
    };

    /// <summary>
    /// Zwischengespeichert: Das Cover aus Java zu kopieren dauert bei großen Bildern deutlich über 100 ms. Früher geschah das
    /// bei jedem Statuswechsel (auch Play/Pause) auf dem UI-Thread; jetzt nur, wenn sich die Metadaten ändern, und im Hintergrund.
    /// </summary>
    public byte[]? Artwork { get; private set; }

    // Zählt Metadaten-Änderungen, damit eine langsame Kopie für einen alten Titel kein neueres Cover überschreibt.
    private int _artworkVersion;
    private string? _artworkMediaId;

    /// <summary>
    /// Liest das Cover des aktuellen Titels neu. Muss auf dem UI-Thread laufen (der MediaController verlangt das);
    /// nur das Kopieren der Bytes geschieht im Hintergrund. Danach meldet <see cref="TrackChanged"/> das neue Cover.
    /// </summary>
    private void RefreshArtwork()
    {
        var version = ++_artworkVersion;

        // Anderer Titel: das alte Cover sofort verwerfen, sonst stünde es kurz beim neuen Titel.
        var mediaId = _controller?.CurrentMediaItem?.MediaId;
        if (mediaId != _artworkMediaId)
        {
            _artworkMediaId = mediaId;
            Artwork = null;
        }

        if (_controller?.MediaMetadata is not { } metadata)
        {
            Artwork = null;
            return;
        }

        var copyArtwork = ArtworkCopier(metadata.ArtworkData);
        _ = Task.Run(copyArtwork).ContinueWith(
            copy => MainThread.BeginInvokeOnMainThread(() =>
            {
                if (version != _artworkVersion || !copy.IsCompletedSuccessfully || SameBytes(Artwork, copy.Result))
                {
                    return;
                }

                Artwork = copy.Result;
                TrackChanged?.Invoke(this, EventArgs.Empty);
            }),
            TaskScheduler.Default);
    }

    private static bool SameBytes(byte[]? a, byte[]? b) =>
        a is null || b is null ? a == b : a.AsSpan().SequenceEqual(b);

    /// <summary>
    /// Bereitet auf dem UI-Thread die Kopie des Covers vor; die zurückgegebene Funktion kopiert im Hintergrund und muss
    /// genau einmal laufen. Die Bindung liefert das Cover als IList&lt;byte&gt; über einem Java-Array. LINQ-ToArray holt
    /// darauf jedes Byte einzeln über JNI (bei 330 KB gut 0,3 s), deshalb das ganze Array auf einmal kopieren.
    /// <para>
    /// Der Wrapper der Bindung ist dafür ungeeignet: Für dasselbe Java-Array liefert sie dasselbe Objekt (Peer-Tabelle),
    /// und bei einem Titelwechsel laufen zwei Kopien gleichzeitig (MediaItemTransition und MediaMetadataChanged). Gibt die
    /// eine den Wrapper frei, während die andere noch kopiert, oder sammelt die GC ihn ein, stürzt GetByteArrayRegion mit
    /// einem Null-Zeiger ab (SIGSEGV, nur im Release-Build; 1.0 und 1.2). Deshalb bekommt jede Kopie eine eigene globale
    /// Referenz, die nur sie freigibt.
    /// </para>
    /// </summary>
    private static Func<byte[]?> ArtworkCopier(IList<byte>? data)
    {
        if (data is not Android.Runtime.IJavaObject javaArray)
        {
            return () => data switch
            {
                null => null,
                byte[] bytes => bytes,
                _ => [.. data],
            };
        }

        var handle = javaArray.Handle;
        var ownRef = handle == IntPtr.Zero ? IntPtr.Zero : Android.Runtime.JNIEnv.NewGlobalRef(handle);
        GC.KeepAlive(javaArray);

        return () =>
        {
            if (ownRef == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                return Android.Runtime.JNIEnv.GetArray<byte>(ownRef);
            }
            finally
            {
                Android.Runtime.JNIEnv.DeleteGlobalRef(ownRef);
            }
        };
    }

    public event EventHandler? StateChanged;

    public event EventHandler? TrackChanged;

    public event EventHandler? QueueChanged;

    public event EventHandler<Track?>? PlaybackFailed;

    private readonly FailedTrackSkipper _skipper = new();

    /// <summary>
    /// Media3 bleibt nach einem Fehler (z. B. gelöschte Datei: "Source error") stehen, ohne dass man etwas sieht.
    /// Deshalb melden und zum nächsten Titel springen; <see cref="FailedTrackSkipper"/> verhindert eine Endlosschleife.
    /// </summary>
    private void OnPlayerError()
    {
        if (_controller is not { } c)
        {
            return;
        }

        PlaybackFailed?.Invoke(this, CurrentTrack);
        if (_skipper.ShouldSkip(c.MediaItemCount, c.HasNextMediaItem))
        {
            c.SeekToNextMediaItem();
            c.Prepare();
            c.Play();
        }
    }

    public async Task PlayAsync(IReadOnlyList<Track> queue, int startIndex = 0, TimeSpan? startAt = null)
    {
        var controller = await GetControllerAsync();

        _tracks.Clear();
        foreach (var track in queue)
        {
            _tracks[track.Id] = track;
        }

        controller.SetMediaItems(queue.Select(t => ToMediaItem(t)).ToList(), startIndex, (long)(startAt?.TotalMilliseconds ?? 0));
        controller.Prepare();
        controller.Play();
    }

    public async Task<bool> RestoreAsync(IReadOnlyList<Track> queue, int startIndex, TimeSpan startAt)
    {
        var controller = await GetControllerAsync();
        if (controller.MediaItemCount > 0)
        {
            // Der Dienst hält noch eine Liste – meist genau die gespeicherte. Deren Titel bekannt machen, damit
            // Queue und CurrentTrack sie zeigen können; fremde IDs bleiben einfach unbekannt.
            foreach (var track in queue)
            {
                _tracks.TryAdd(track.Id, track);
            }

            UpdateState();
            OnTrackOrMetadataChanged();
            QueueChanged?.Invoke(this, EventArgs.Empty);
            return false;
        }

        _tracks.Clear();
        foreach (var track in queue)
        {
            _tracks[track.Id] = track;
        }

        // Vorbereiten, aber nicht abspielen: So sind Länge und eingebettetes Cover gleich da.
        controller.SetMediaItems(queue.Select(t => ToMediaItem(t)).ToList(), startIndex, (long)startAt.TotalMilliseconds);
        controller.Prepare();
        return true;
    }

    public async Task PlayNextAsync(Track track)
    {
        var controller = await GetControllerAsync();
        if (controller.MediaItemCount == 0 || controller.CurrentMediaItemIndex < 0)
        {
            await PlayAsync([track]);
            return;
        }

        _tracks[track.Id] = track;
        var index = PlayOrder.InsertIndex(controller.CurrentMediaItemIndex, controller.MediaItemCount,
            i => IsPlayNext(controller.GetMediaItemAt(i)));
        controller.AddMediaItem(index, ToMediaItem(track, playNext: true));

        // Warteschlange war schon zu Ende: dann gleich mit dem neuen Titel weitermachen.
        if (controller.PlaybackState == StateEnded)
        {
            controller.SeekTo(index, 0);
            controller.Play();
        }
    }

    internal static bool IsPlayNext(MediaItem? item) => item?.MediaMetadata?.Extras?.GetBoolean(PlayNextExtra) == true;

    private static MediaItem ToMediaItem(Track track, bool playNext = false)
    {
        var metadata = new MediaMetadata.Builder()
            .SetTitle(track.Title)!
            .SetArtist(track.Artist)!
            .SetAlbumTitle(track.Album)!;
        if (track.CoverUri is not null)
        {
            metadata.SetArtworkUri(Android.Net.Uri.Parse(track.CoverUri.AbsoluteUri));
        }

        if (playNext)
        {
            var extras = new Android.OS.Bundle();
            extras.PutBoolean(PlayNextExtra, true);
            metadata.SetExtras(extras);
        }

        return new MediaItem.Builder()
            .SetMediaId(track.Id)!
            .SetUri(track.StreamUri.AbsoluteUri)!
            .SetMediaMetadata(metadata.Build())!
            .Build()!;
    }

    public async Task PauseAsync() => (await GetControllerAsync()).Pause();

    public async Task ResumeAsync() => (await GetControllerAsync()).Play();

    public async Task SeekAsync(TimeSpan position) => (await GetControllerAsync()).SeekTo((long)position.TotalMilliseconds);

    public async Task SeekAsync(int trackIndex, TimeSpan position) =>
        (await GetControllerAsync()).SeekTo(trackIndex, (long)position.TotalMilliseconds);

    public async Task NextAsync() => (await GetControllerAsync()).SeekToNext();

    public async Task PreviousAsync() => (await GetControllerAsync()).SeekToPrevious();

    public async Task StopAsync() => (await GetControllerAsync()).Stop();

    public async Task SetSpeedAsync(float speed) => (await GetControllerAsync()).SetPlaybackSpeed(speed);

    /// <summary>
    /// Verschiebt die Titel so, dass sie in <paramref name="playOrder"/> liegen. Ohne Zufall ist die Reihenfolge
    /// der Liste die Abspielreihenfolge; Media3 verschiebt dabei auch den laufenden Titel ohne Unterbrechung.
    /// </summary>
    public async Task ReorderAsync(IReadOnlyList<int> playOrder)
    {
        var controller = await GetControllerAsync();
        controller.ShuffleModeEnabled = false;

        // positions[k] = ursprünglicher Index des Titels, der jetzt an Stelle k liegt.
        var positions = Enumerable.Range(0, controller.MediaItemCount).ToList();
        for (var target = 0; target < playOrder.Count; target++)
        {
            var from = positions.IndexOf(playOrder[target]);
            if (from >= 0 && from != target)
            {
                controller.MoveMediaItem(from, target);
                positions.RemoveAt(from);
                positions.Insert(target, playOrder[target]);
            }
        }
    }

    public async Task SetShuffleAsync(bool enabled) => (await GetControllerAsync()).ShuffleModeEnabled = enabled;

    public async Task SetRepeatModeAsync(RepeatMode mode) => (await GetControllerAsync()).RepeatMode = mode switch
    {
        RepeatMode.One => RepeatModeOne,
        RepeatMode.All => RepeatModeAll,
        _ => RepeatModeOff,
    };

    private Task<MediaController> GetControllerAsync() => _connecting ??= ConnectAsync();

    private async Task<MediaController> ConnectAsync()
    {
        var token = new SessionToken(_context, new ComponentName(_context, Java.Lang.Class.FromType(typeof(PlaybackService))));
        var future = new MediaController.Builder(_context, token).BuildAsync()!;
        var controller = (MediaController)(await future.AsTask(_context))!;
        controller.AddListener(new Listener(this));
        _controller = controller;
        // Läuft schon etwas (App neu geöffnet, Wiedergabe lief im Hintergrund weiter), dessen Cover holen.
        RefreshArtwork();
        return controller;
    }

    /// <summary>
    /// Titel und Infos sofort melden; das Cover folgt, sobald es kopiert ist (zweites <see cref="TrackChanged"/>).
    /// </summary>
    private void OnTrackOrMetadataChanged()
    {
        RefreshArtwork();
        TrackChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateState()
    {
        if (_controller is not { } c)
        {
            return;
        }

        var state = c.PlaybackState switch
        {
            StateEnded => PlaybackState.Ended,
            _ when c.IsPlaying => PlaybackState.Playing,
            StateBuffering => PlaybackState.Buffering,
            _ when c.MediaItemCount == 0 => PlaybackState.Idle,
            _ => PlaybackState.Paused,
        };

        if (state != State)
        {
            State = state;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class Listener(AndroidPlayer owner) : Java.Lang.Object, IPlayerListener
    {
        void IPlayerListener.OnIsPlayingChanged(bool isPlaying)
        {
            if (isPlaying)
            {
                owner._skipper.OnPlaying();
            }

            owner.UpdateState();
        }

        void IPlayerListener.OnPlayerError(PlaybackException? error) => owner.OnPlayerError();

        void IPlayerListener.OnPlaybackStateChanged(int playbackState) => owner.UpdateState();

        void IPlayerListener.OnMediaItemTransition(MediaItem? mediaItem, int reason) => owner.OnTrackOrMetadataChanged();

        void IPlayerListener.OnMediaMetadataChanged(MediaMetadata? mediaMetadata) => owner.OnTrackOrMetadataChanged();

        void IPlayerListener.OnTimelineChanged(Timeline? timeline, int reason) => owner.QueueChanged?.Invoke(owner, EventArgs.Empty);

        void IPlayerListener.OnShuffleModeEnabledChanged(bool shuffleModeEnabled) => owner.QueueChanged?.Invoke(owner, EventArgs.Empty);

        void IPlayerListener.OnRepeatModeChanged(int repeatMode) => owner.QueueChanged?.Invoke(owner, EventArgs.Empty);
    }
}
