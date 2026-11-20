using Android.App;
using Android.Content;
using AndroidX.Core.App;
using Bard.App.Resources.Strings;
using Bard.App.Services;
using Bard.Core.Lyrics;

namespace Bard.App.Downloads;

/// <summary>
/// Benachrichtigung im eigenen Kanal "Songtexte", damit man sie unabhängig von den Downloads abschalten kann.
/// Kein Foreground-Service: Das Nachtragen dauert nur kurz, und bricht Android es ab, geht es beim nächsten Start weiter.
/// </summary>
public sealed class AndroidLyricsCacheNotifications : ILyricsCacheNotifications
{
    private const string ChannelId = "lyrics";
    private const int NotificationId = 1101;

    // Android verwirft zu schnelle Aktualisierungen derselben Benachrichtigung; die letzte kommt immer an.
    private static readonly TimeSpan MinUpdateInterval = TimeSpan.FromMilliseconds(300);

    private readonly Context _context = Android.App.Application.Context;
    private DateTime _lastUpdate = DateTime.MinValue;

    public AndroidLyricsCacheNotifications()
    {
        var channel = new NotificationChannel(ChannelId, AppResources.Lyrics, NotificationImportance.Low)
        {
            Description = AppResources.LyricsChannelDescription,
        };
        ((NotificationManager)_context.GetSystemService(Context.NotificationService)!).CreateNotificationChannel(channel);
    }

    public void ShowProgress(LyricsCacheResult progress)
    {
        if (progress.Done > 0 && !progress.IsComplete && DateTime.UtcNow - _lastUpdate < MinUpdateInterval)
        {
            return;
        }

        _lastUpdate = DateTime.UtcNow;
        Notify(new NotificationCompat.Builder(_context, ChannelId)
            .SetSmallIcon(Android.Resource.Drawable.StatSysDownload)!
            .SetContentTitle(AppResources.NotificationLyricsTitle)!
            .SetContentText(string.Format(AppResources.NotificationLyricsProgress, progress.Done, progress.Total))!
            .SetProgress(progress.Total, progress.Done, false)!
            .SetOngoing(true)!
            .SetOnlyAlertOnce(true)!
            .SetSilent(true)!
            .SetContentIntent(OpenAppIntent())!
            .Build()!);
    }

    public void ShowResult(LyricsCacheResult result)
    {
        var text = result.IsComplete
            ? string.Format(AppResources.NotificationLyricsDone, result.Found, result.Total)
            : string.Format(AppResources.NotificationLyricsStopped, result.Found, result.Done, result.Total);
        Notify(new NotificationCompat.Builder(_context, ChannelId)
            .SetSmallIcon(result.IsComplete ? Android.Resource.Drawable.StatSysDownloadDone : Android.Resource.Drawable.StatNotifyError)!
            .SetContentTitle(AppResources.NotificationLyricsDoneTitle)!
            .SetContentText(text)!
            .SetAutoCancel(true)!
            .SetSilent(true)!
            // Nur eine Info – verschwindet nach kurzer Zeit von selbst.
            .SetTimeoutAfter((long)TimeSpan.FromSeconds(10).TotalMilliseconds)!
            .SetContentIntent(OpenAppIntent())!
            .Build()!);
    }

    private PendingIntent OpenAppIntent()
    {
        var intent = _context.PackageManager!.GetLaunchIntentForPackage(_context.PackageName!)!;
        return PendingIntent.GetActivity(_context, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    private void Notify(Notification notification) => NotificationManagerCompat.From(_context)!.Notify(NotificationId, notification);
}
