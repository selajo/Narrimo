using Android.Content;
using Bard.Core.Downloads;

namespace Bard.App.Downloads;

/// <summary>
/// Empfängt den "Abbrechen"-Knopf aus der Download-Benachrichtigung.
/// </summary>
[BroadcastReceiver(Exported = false)]
public class CancelDownloadReceiver : BroadcastReceiver
{
    public const string AlbumIdExtra = "albumId";

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (intent?.GetStringExtra(AlbumIdExtra) is { } albumId)
        {
            IPlatformApplication.Current?.Services.GetService<DownloadManager>()?.Cancel(albumId);
        }
    }
}
