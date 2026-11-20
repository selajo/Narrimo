using Android.App;
using Android.Content;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using Bard.App.Services;
using Bard.Core.Downloads;
using DownloadManager = Bard.Core.Downloads.DownloadManager;
using DownloadStatus = Bard.Core.Downloads.DownloadStatus;
using Bard.App.Resources.Strings;

namespace Bard.App.Downloads;

/// <summary>
/// Zeigt laufende Downloads als Benachrichtigung mit Fortschrittsbalken. Solange etwas lädt,
/// läuft der <see cref="DownloadService"/> als Foreground-Service, damit Android die App nicht beendet.
/// </summary>
public sealed class AndroidDownloadNotifications : IDownloadNotifications
{
    public const string ChannelId = "downloads";
    public const int ProgressNotificationId = 1001;

    private readonly Context _context = Android.App.Application.Context;
    private readonly DownloadManager _downloads;
    private bool _serviceRunning;

    public AndroidDownloadNotifications(DownloadManager downloads)
    {
        _downloads = downloads;
        CreateChannel();
        downloads.StatusChanged += (_, status) => MainThread.BeginInvokeOnMainThread(() => Show(status));
    }

    /// <summary>
    /// Die Benachrichtigung, mit der der Service in den Vordergrund geht.
    /// </summary>
    internal static Notification? CurrentProgress { get; private set; }

    public async Task RequestPermissionAsync()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            await MainThread.InvokeOnMainThreadAsync(Permissions.RequestAsync<Permissions.PostNotifications>);
        }
    }

    private void Show(DownloadStatus status)
    {
        switch (status.Phase)
        {
            case DownloadPhase.Running:
                CurrentProgress = BuildProgress(status);
                if (!_serviceRunning)
                {
                    StartService();
                }
                else
                {
                    Notify(ProgressNotificationId, CurrentProgress);
                }

                break;

            case DownloadPhase.Completed:
                Notify(ResultId(status), BuildResult(status, Android.Resource.Drawable.StatSysDownloadDone, status.BytesTotal > 0
                    ? status.Total == 1
                        ? string.Format(AppResources.NotificationDownloadedSize, Formats.Megabytes(status.BytesTotal))
                        : string.Format(AppResources.NotificationDownloadedTracksSize, Formats.TrackCount(status.Total), Formats.Megabytes(status.BytesTotal))
                    : string.Format(AppResources.NotificationDownloaded, Formats.TrackCount(status.Total))));
                break;

            case DownloadPhase.Failed:
                Notify(ResultId(status), BuildResult(status, Android.Resource.Drawable.StatNotifyError, string.Format(AppResources.DownloadFailed, status.Error)));
                break;
        }

        if (!status.IsActive && !_downloads.HasActiveDownloads && _serviceRunning)
        {
            _serviceRunning = false;
            _context.StopService(new Intent(_context, typeof(DownloadService)));
        }
    }

    private void StartService()
    {
        try
        {
            ContextCompat.StartForegroundService(_context, new Intent(_context, typeof(DownloadService)));
            _serviceRunning = true;
        }
        catch (Exception ex)
        {
            // Z. B. wenn die App gerade im Hintergrund ist: dann wenigstens die Benachrichtigung zeigen.
            System.Diagnostics.Debug.WriteLine($"Download-Service konnte nicht starten: {ex}");
            Notify(ProgressNotificationId, CurrentProgress!);
        }
    }

    private Notification BuildProgress(DownloadStatus status) =>
        new NotificationCompat.Builder(_context, ChannelId)
            .SetSmallIcon(Android.Resource.Drawable.StatSysDownload)!
            .SetContentTitle(status.Name)!
            .SetContentText(Formats.DownloadProgress(status))!
            .SetProgress(ProgressMax, ProgressValue(status), false)!
            .SetOngoing(true)!
            .SetOnlyAlertOnce(true)!
            .SetSilent(true)!
            .SetContentIntent(OpenAppIntent())!
            .AddAction(0, AppResources.Cancel, CancelIntent(status.Id))!
            .Build()!;

    private const int ProgressMax = 1000;

    // Nach Bytes, wenn bekannt – dann bewegt sich der Balken auch innerhalb eines langen Titels.
    private static int ProgressValue(DownloadStatus status) =>
        status.BytesTotal > 0
            ? (int)(Math.Min(status.BytesDone, status.BytesTotal) * ProgressMax / status.BytesTotal)
            : status.Total > 0 ? status.Done * ProgressMax / status.Total : 0;

    private Notification BuildResult(DownloadStatus status, int icon, string text) =>
        new NotificationCompat.Builder(_context, ChannelId)
            .SetSmallIcon(icon)!
            .SetContentTitle(status.Name)!
            .SetContentText(text)!
            .SetAutoCancel(true)!
            .SetContentIntent(OpenAppIntent())!
            .Build()!;

    private PendingIntent OpenAppIntent()
    {
        var intent = _context.PackageManager!.GetLaunchIntentForPackage(_context.PackageName!)!;
        return PendingIntent.GetActivity(_context, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    private PendingIntent CancelIntent(string downloadId)
    {
        var intent = new Intent(_context, typeof(CancelDownloadReceiver)).PutExtra(CancelDownloadReceiver.DownloadIdExtra, downloadId);
        return PendingIntent.GetBroadcast(_context, downloadId.GetHashCode(), intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    private void Notify(int id, Notification notification) => NotificationManagerCompat.From(_context)!.Notify(id, notification);

    private static int ResultId(DownloadStatus status) => 2000 + (status.Id.GetHashCode() & 0xFFFF);

    private void CreateChannel()
    {
        var channel = new NotificationChannel(ChannelId, AppResources.Downloads, NotificationImportance.Low)
        {
            Description = AppResources.DownloadsChannelDescription,
        };
        ((NotificationManager)_context.GetSystemService(Context.NotificationService)!).CreateNotificationChannel(channel);
    }
}
