namespace Bard.App.Services;

/// <summary>
/// Zeigt den Download-Fortschritt außerhalb der App an (Android: Benachrichtigung mit Abbrechen-Knopf).
/// Die Implementierung hört selbst auf die Ereignisse des DownloadManager.
/// </summary>
public interface IDownloadNotifications
{
	Task RequestPermissionAsync();
}
