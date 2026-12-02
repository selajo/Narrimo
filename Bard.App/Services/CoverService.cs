using Bard.App.Controls;
using Bard.App.Resources.Strings;
using Bard.Core.Downloads;
using Bard.Core.Library;

namespace Bard.App.Services;

/// <summary>
/// Wessen Cover geändert wird: ein lokales Album oder ein Hörbuch.
/// </summary>
/// <param name="Title">Für die Suche und als Überschrift der Auswahl.</param>
/// <param name="Artist">Hebt bei der Suche passende Treffer nach oben; null, wenn unbekannt.</param>
/// <param name="Files">Alle Dateien, in die das Cover eingebettet wird.</param>
/// <param name="Applied">Danach aufgerufen, damit die Seite das Cover gleich zeigt.</param>
public sealed record CoverTarget(string Title, string? Artist, IReadOnlyList<Uri> Files, bool IsAudiobook, Action<CoverImage> Applied);

/// <summary>
/// Cover eines lokalen Albums oder Hörbuchs ändern: im Internet suchen oder ein Bild vom Gerät nehmen,
/// dann in alle Dateien einbetten und das Ergebnis melden.
/// </summary>
public sealed class CoverService(LocalCoverWriter writer, IImageConverter images)
{
	/// <summary>
	/// Größte Kantenlänge eines selbst gewählten Bilds (wie bei den Treffern der Suche),
	/// weil das Bild in jeder Datei steckt.
	/// </summary>
	private const int MaxCoverSize = 1200;

	/// <summary>
	/// Auswahl von unten: "Cover suchen" oder "Cover aus Bild wählen".
	/// </summary>
	public async Task ChangeAsync(CoverTarget target)
	{
		var search = AppResources.SearchCover;
		var pick = AppResources.PickCoverImage;
		var action = await Dialogs.ChooseAsync(
			target.Title,
			new SheetAction(search, Icons.ImageSearch),
			new SheetAction(pick, Icons.Image));
		if (action == search)
		{
			await SearchAsync(target);
		}
		else if (action == pick)
		{
			await PickAsync(target);
		}
	}

	/// <summary>
	/// Öffnet die Cover-Suche (MusicBrainz).
	/// </summary>
	public Task SearchAsync(CoverTarget target)
	{
		var query = new Dictionary<string, object>
		{
			["Album"] = target.Title,
			["Apply"] = new Func<CoverImage, Task<bool>>(cover => EmbedAsync(target, cover)),
		};
		if (target.Artist is { } artist)
		{
			query["Artist"] = artist;
		}

		if (target.IsAudiobook)
		{
			query["Placeholder"] = AppResources.CoverSearchPlaceholderAudiobook;
			query["ApplyMessage"] = AppResources.CoverApplyMessageAudiobook;
		}

		return Shell.Current.GoToAsync(nameof(CoverSearchPage), query);
	}

	/// <summary>
	/// Ein Bild vom Gerät auswählen (Androids Dateiauswahl, auch Ordner) und einbetten.
	/// </summary>
	public async Task PickAsync(CoverTarget target)
	{
		FileResult? file;
		try
		{
			file = await FilePicker.Default.PickAsync(new PickOptions
			{
				PickerTitle = AppResources.PickCoverImage,
				FileTypes = FilePickerFileType.Images,
			});
		}
		catch (Exception)
		{
			file = null;
		}

		if (file is null
			|| !await Dialogs.ConfirmAsync(AppResources.CoverApplyTitle, ApplyMessage(target), AppResources.CoverApplyAccept))
		{
			return;
		}

		var cover = await Dialogs.RunBusyAsync(AppResources.CoverSaving, () => Task.Run(async () =>
		{
			try
			{
				await using var stream = await file.OpenReadAsync();
				using var buffer = new MemoryStream();
				await stream.CopyToAsync(buffer);
				return images.ToCover(buffer.ToArray(), MaxCoverSize);
			}
			catch (Exception)
			{
				return null;
			}
		}));

		if (cover is null)
		{
			await Dialogs.AlertAsync(AppResources.CoverNotSavedTitle, AppResources.CoverImageUnreadable);
			return;
		}

		await EmbedAsync(target, cover);
	}

	/// <returns>True, wenn das Cover in mindestens einer Datei gelandet ist.</returns>
	private async Task<bool> EmbedAsync(CoverTarget target, CoverImage cover)
	{
		var result = await Dialogs.RunBusyAsync(AppResources.CoverSaving, () => writer.EmbedAsync(target.Files, cover));
		if (result.Embedded == 0)
		{
			await Dialogs.AlertAsync(
				AppResources.CoverNotSavedTitle,
				result.Denied > 0 ? AppResources.CoverWriteDenied
				: target.IsAudiobook ? AppResources.CoverUnsupportedFilesAudiobook
				: AppResources.CoverUnsupportedFiles);
			return false;
		}

		target.Applied(cover);
		if (result.Denied > 0)
		{
			await Dialogs.AlertAsync(AppResources.CoverNotSavedTitle, string.Format(AppResources.CoverPartiallySaved, result.Embedded, target.Files.Count));
		}
		else
		{
			await PlaylistService.ToastAsync(AppResources.CoverSaved);
		}

		return true;
	}

	private static string ApplyMessage(CoverTarget target) =>
		target.IsAudiobook ? AppResources.CoverApplyMessageAudiobook : AppResources.CoverApplyMessage;
}
