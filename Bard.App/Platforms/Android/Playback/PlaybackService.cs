using Android.App;
using Android.Content;
using Android.Content.PM;
using AndroidX.Media3.Common;
using AndroidX.Media3.ExoPlayer;
using AndroidX.Media3.Session;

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
            .Build();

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

    public override void OnDestroy()
    {
        _session?.Player?.Release();
        _session?.Release();
        _session = null;
        base.OnDestroy();
    }
}
