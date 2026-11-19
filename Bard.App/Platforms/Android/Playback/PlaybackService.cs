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
        player.AddListener(new ShuffleFromCurrentTrack(player));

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
    /// ExoPlayer mischt beim Einschalten der Zufallswiedergabe (oder bei neuer Warteschlange) die ganze Liste,
    /// der aktuelle Titel landet dabei irgendwo in der Mitte – alles "davor" würde ohne Wiederholung nie gespielt.
    /// Deshalb neu mischen, sodass der aktuelle Titel vorn steht und alle übrigen danach kommen.
    /// </summary>
    private sealed class ShuffleFromCurrentTrack(IExoPlayer player) : Java.Lang.Object, IPlayerListener
    {
        // Player.TIMELINE_CHANGE_REASON_PLAYLIST_CHANGED; die andere Ursache (SOURCE_UPDATE) kommt bei jedem
        // Titelwechsel, sobald dessen Länge bekannt ist – dort neu zu mischen würde "Als nächstes" ständig ändern.
        private const int PlaylistChanged = 0;

        // Immer neu mischen: ExoPlayer behält sonst die alte Reihenfolge, und jedes Einschalten ergäbe dieselbe Liste.
        void IPlayerListener.OnShuffleModeEnabledChanged(bool shuffleModeEnabled) => Reorder(force: true);

        // Nach SetMediaItems; das Setzen der ShuffleOrder löst das selbst wieder aus, deshalb die Prüfung in Reorder.
        void IPlayerListener.OnTimelineChanged(Timeline? timeline, int reason)
        {
            if (reason == PlaylistChanged)
            {
                Reorder(force: false);
            }
        }

        private void Reorder(bool force)
        {
            if (!player.ShuffleModeEnabled)
            {
                return;
            }

            var order = ShuffleFromCurrent.Create(player.MediaItemCount, player.CurrentMediaItemIndex,
                player.CurrentTimeline?.GetFirstWindowIndex(true), force, Random.Shared);
            if (order is not null)
            {
                player.ShuffleOrder = new ShuffleOrderDefaultShuffleOrder(order, Random.Shared.NextInt64());
            }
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
