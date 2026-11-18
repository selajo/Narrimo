using Android.Content;
using Bard.Core.Downloads;

namespace Bard.App.Downloads;

/// <summary>
/// Empfängt den "Abbrechen"-Knopf aus der Download-Benachrichtigung.
/// </summary>
[BroadcastReceiver(Exported = false)]
public class CancelDownloadReceiver : BroadcastReceiver
{
    public const string DownloadIdExtra = "downloadId";

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (intent?.GetStringExtra(DownloadIdExtra) is { } downloadId)
        {
            IPlatformApplication.Current?.Services.GetService<DownloadManager>()?.Cancel(downloadId);
        }
    }
}
