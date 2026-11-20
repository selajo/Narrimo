using Bard.App.Resources.Strings;
using Bard.Core.Backup;

namespace Bard.App.Services;

/// <summary>
/// Sichern und Wiederherstellen von Hörverlauf, Playlisten und Hörbuch-Fortschritt als Datei (in den Einstellungen),
/// damit nach einer Neuinstallation nichts verloren ist.
/// </summary>
public sealed class BackupService(AppBackup backup, PlaylistService playlists)
{
	public async Task SaveAsync()
	{
		using var stream = new MemoryStream();
		await backup.WriteAsync(stream);
		stream.Position = 0;
		await PlaylistService.SaveFileAsync($"Bard-Backup-{DateTime.Now:yyyy-MM-dd}.json", stream);
	}

	public async Task RestoreAsync()
	{
		try
		{
			var file = await FilePicker.Default.PickAsync(new PickOptions
			{
				PickerTitle = AppResources.RestoreBackup,
				// Wie beim Playlist-Import: Dateimanager melden .json uneinheitlich, deshalb alles zeigen und den Inhalt prüfen.
				FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
				{
					[DevicePlatform.Android] = ["*/*"],
					[DevicePlatform.iOS] = ["public.json"],
					[DevicePlatform.WinUI] = [".json"],
				}),
			});
			if (file is null)
			{
				return;
			}

			await using var stream = await file.OpenReadAsync();
			var result = await backup.RestoreAsync(stream);
			if (result.Playlists > 0)
			{
				playlists.NotifyChanged();
			}

			await PlaylistService.ToastAsync(result.IsEmpty
				? AppResources.RestoreNothingNew
				: string.Format(AppResources.RestoredSummary, result.Plays, result.Playlists, result.AudiobookProgress));
		}
		catch (InvalidBackupException ex)
		{
			await Dialogs.AlertAsync(AppResources.RestoreFailed, ex.IsNewerVersion ? AppResources.BackupFromNewerVersion : AppResources.NotABackupFile);
		}
		catch (Exception ex)
		{
			await Dialogs.AlertAsync(AppResources.RestoreFailed, ex.Message);
		}
	}
}
