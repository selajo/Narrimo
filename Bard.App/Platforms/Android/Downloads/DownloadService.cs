using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;

namespace Bard.App.Downloads;

/// <summary>
/// Hält die App am Leben, solange Downloads laufen. Die eigentliche Arbeit macht der DownloadManager;
/// der Service zeigt nur die Fortschritts-Benachrichtigung als Foreground-Notification.
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeDataSync)]
public class DownloadService : Service
{
    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        // startForeground muss nach startForegroundService immer aufgerufen werden, sonst beendet Android die App.
        var notification = AndroidDownloadNotifications.CurrentProgress
            ?? new NotificationCompat.Builder(this, AndroidDownloadNotifications.ChannelId)
                .SetSmallIcon(Android.Resource.Drawable.StatSysDownload)!
                .SetContentTitle("Download")!
                .Build()!;

        StartForeground(AndroidDownloadNotifications.ProgressNotificationId, notification, ForegroundService.TypeDataSync);
        return StartCommandResult.NotSticky;
    }
}
