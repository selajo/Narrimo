using Android.App;
using Android.Content;
using Android.Content.PM;
using AndroidX.Media3.Common;
using AndroidX.Media3.ExoPlayer;
using AndroidX.Media3.ExoPlayer.Source;
using AndroidX.Media3.Session;
using Bard.Core.Playback;

namespace Bard.App.Playback;

/// <summary>
/// Hält den ExoPlayer und die MediaSession. Media3 kümmert sich damit automatisch um
/// Foreground-Service, Medien-Benachrichtigung, Sperrbildschirm und Bluetooth-Tasten.
/// </summary>
[Service(Exported = true, ForegroundServiceType = ForegroundService.TypeMediaPlayback)]
[IntentFilter(["androidx.media3.session.MediaSessionService"])]
public class PlaybackService : MediaSessionService
{
    private MediaSession? _session;

    public override void OnCreate()
    {
        base.OnCreate();

        var audioAttributes = new AudioAttributes.Builder()
            .SetUsage(C.UsageMedia)!
            .SetContentType(C.AudioContentTypeMusic)!
            .Build();

        var player = new ExoPlayerBuilder(this)
            .SetAudioAttributes(audioAttributes, true)! // true = Audio-Fokus selbst verwalten
            .SetHandleAudioBecomingNoisy(true)! // Pause, wenn Kopfhörer abgezogen werden
            .SetWakeMode(C.WakeModeNetwork)!
            .Build()!;
        player.AddListener(new PlayOrderKeeper(player));

        _session = new MediaSession.Builder(this, player).Build();
    }

    public override MediaSession? OnGetSession(MediaSession.ControllerInfo? controllerInfo) => _session;

    public override void OnTaskRemoved(Intent? rootIntent)
    {
        // App aus der Übersicht weggewischt: nur weiterlaufen, wenn gerade etwas abgespielt wird.
        var player = _session?.Player;
        if (player is null || !player.PlayWhenReady || player.MediaItemCount == 0)
        {
            StopSelf();
        }
    }

    /// <summary>
    /// Hält die Abspielreihenfolge bei Zufallswiedergabe sinnvoll:
    /// <list type="bullet">
    /// <item>ExoPlayer mischt bei neuer Warteschlange die ganze Liste, der aktuelle Titel landet dabei irgendwo in der
    /// Mitte – alles "davor" würde ohne Wiederholung nie gespielt. Deshalb neu mischen, mit dem aktuellen Titel vorn.</item>
    /// <item>Beim Einschalten behält ExoPlayer die alte Reihenfolge; dann ebenfalls neu mischen, sonst ergäbe jedes
    /// Einschalten dieselbe Liste.</item>
    /// <item>Mit "Als Nächstes abspielen" eingereihte Titel fügt ExoPlayer an zufälliger Stelle ein; sie kommen
    /// direkt hinter den aktuellen.</item>
    /// </list>
    /// </summary>
    private sealed class PlayOrderKeeper(IExoPlayer player) : Java.Lang.Object, IPlayerListener
    {
        // Player.TIMELINE_CHANGE_REASON_PLAYLIST_CHANGED; die andere Ursache (SOURCE_UPDATE) kommt bei jedem
        // Titelwechsel, sobald dessen Länge bekannt ist – dort neu zu mischen würde "Als nächstes" ständig ändern.
        private const int PlaylistChanged = 0;
        private const int RepeatModeOff = 0;
        private const int IndexUnset = -1;

        /// <summary>
        /// Eingereihte Titel nach der Uid ihres Timeline-Fensters; die bleibt beim Verschieben gleich.
        /// </summary>
        private readonly PlayNextQueue<Java.Lang.Object> _playNext = new();

        void IPlayerListener.OnShuffleModeEnabledChanged(bool shuffleModeEnabled) => Reorder(reshuffle: true);

        // Auch nach dem Setzen der ShuffleOrder; Reorder ändert dann nichts mehr, weil schon alles passt.
        void IPlayerListener.OnTimelineChanged(Timeline? timeline, int reason)
        {
            if (reason != PlaylistChanged || timeline is null)
            {
                return;
            }

            var windows = Windows(timeline);
            var isNewQueue = _playNext.Update(windows.Select(w => w.Uid!).ToList(), player.CurrentMediaItemIndex,
                i => AndroidPlayer.IsPlayNext(windows[i].MediaItem));
            Reorder(reshuffle: isNewQueue);
        }

        void IPlayerListener.OnMediaItemTransition(MediaItem? mediaItem, int reason)
        {
            if (player.CurrentTimeline is { } timeline && player.CurrentMediaItemIndex is >= 0 and var current
                && current < timeline.WindowCount)
            {
                _playNext.Played(timeline.GetWindow(current, new Timeline.Window())!.Uid!);
            }
        }

        private void Reorder(bool reshuffle)
        {
            var count = player.MediaItemCount;
            var current = player.CurrentMediaItemIndex;
            if (!player.ShuffleModeEnabled || count < 2 || current < 0 || player.CurrentTimeline is not { } timeline)
            {
                return;
            }

            var existing = ShuffleOrderOf(timeline);
            var order = reshuffle ? PlayOrder.ShuffleFromCurrent(count, current, Random.Shared) : existing;
            order = PlayOrder.PutNext(order, current, _playNext.IndicesIn(Windows(timeline).Select(w => w.Uid!).ToList()));
            if (!order.SequenceEqual(existing))
            {
                player.ShuffleOrder = new ShuffleOrderDefaultShuffleOrder(order, Random.Shared.NextInt64());
            }
        }

        private static List<Timeline.Window> Windows(Timeline timeline) =>
            Enumerable.Range(0, timeline.WindowCount).Select(i => timeline.GetWindow(i, new Timeline.Window())!).ToList();

        private static int[] ShuffleOrderOf(Timeline timeline)
        {
            var order = new List<int>(timeline.WindowCount);
            var index = timeline.GetFirstWindowIndex(true);
            while (index != IndexUnset && order.Count < timeline.WindowCount)
            {
                order.Add(index);
                index = timeline.GetNextWindowIndex(index, RepeatModeOff, true);
            }

            return [.. order];
        }
    }

    public override void OnDestroy()
    {
        _session?.Player?.Release();
        _session?.Release();
        _session = null;
        base.OnDestroy();
    }
}
