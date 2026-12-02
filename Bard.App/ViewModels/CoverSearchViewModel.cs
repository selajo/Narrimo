using Bard.App.Resources.Strings;
using Bard.App.Services;
using Bard.Core.Downloads;
using Bard.Core.Library;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bard.App.ViewModels;

/// <summary>
/// Ein Treffer der Cover-Suche. Antippen übernimmt das Cover.
/// </summary>
public partial class CoverCandidateItem(CoverCandidate candidate, Func<CoverCandidateItem, Task> choose) : ObservableObject
{
	public CoverCandidate Candidate { get; } = candidate;

	public ImageSource Thumbnail { get; } = new UriImageSource { Uri = candidate.ThumbnailUri, CacheValidity = TimeSpan.FromDays(1) };

	/// <summary>
	/// Künstler und z. B. "2015 · US · CD" in einer Zeile.
	/// </summary>
	public string Subtitle { get; } = string.Join(" · ", new[] { candidate.Artist, candidate.Details }.Where(s => !string.IsNullOrEmpty(s)));

	[RelayCommand]
	private Task ChooseAsync() => choose(this);
}

/// <summary>
/// Sucht im Internet (MusicBrainz) ein Cover für ein lokales Album oder Hörbuch. Was mit dem gewählten Cover passiert,
/// entscheidet die aufrufende Seite über den Parameter "Apply"; liefert der true, geht es zurück.
/// Mit "Placeholder" und "ApplyMessage" passt sie die Texte an (Standard: Album).
/// </summary>
public partial class CoverSearchViewModel(MusicBrainzCoverSearch search, IImageConverter images) : ObservableObject, IQueryAttributable
{
	private string? _artist;
	private string _applyMessage = AppResources.CoverApplyMessage;
	private Func<CoverImage, Task<bool>>? _apply;
	private CancellationTokenSource? _searching;

	[ObservableProperty]
	public partial string SearchText { get; set; } = "";

	/// <summary>
	/// Platzhalter im Suchfeld, z. B. "Albumtitel" oder "Hörbuchtitel".
	/// </summary>
	[ObservableProperty]
	public partial string Placeholder { get; set; } = AppResources.CoverSearchPlaceholder;

	[ObservableProperty]
	public partial List<CoverCandidateItem> Results { get; set; } = [];

	[ObservableProperty]
	public partial bool IsSearching { get; set; }

	/// <summary>
	/// Solange das Cover geladen und eingebettet wird, liegt eine Sperre über der Seite.
	/// </summary>
	[ObservableProperty]
	public partial bool IsSaving { get; set; }

	/// <summary>
	/// Hinweis statt Trefferliste: keine Treffer oder Verbindungsfehler.
	/// </summary>
	[ObservableProperty]
	public partial string? EmptyText { get; set; }

	/// <summary>
	/// Kantenlänge der Cover im Raster; die Seite setzt sie passend zur Bildschirmbreite.
	/// </summary>
	[ObservableProperty]
	public partial double CoverSize { get; set; } = 160;

	public void ApplyQueryAttributes(IDictionary<string, object> query)
	{
		// Shell ruft das erneut auf, wenn die Seite nach einem Dialog wieder sichtbar wird;
		// dann soll die Trefferliste bleiben.
		if (_apply is not null)
		{
			return;
		}

		SearchText = query.TryGetValue("Album", out var album) ? album as string ?? "" : "";
		_artist = query.TryGetValue("Artist", out var artist) ? artist as string : null;
		if (query.TryGetValue("Placeholder", out var placeholder) && placeholder is string placeholderText)
		{
			Placeholder = placeholderText;
		}

		if (query.TryGetValue("ApplyMessage", out var message) && message is string messageText)
		{
			_applyMessage = messageText;
		}

		_apply = query.TryGetValue("Apply", out var apply) ? apply as Func<CoverImage, Task<bool>> : null;
		SearchCommand.Execute(null);
	}

	[RelayCommand]
	private async Task SearchAsync()
	{
		_searching?.Cancel();
		var searching = _searching = new CancellationTokenSource();
		var text = SearchText.Trim();
		if (text.Length == 0)
		{
			return;
		}

		IsSearching = true;
		EmptyText = null;
		Results = [];
		try
		{
			var found = await search.SearchAsync(text, _artist, searching.Token);
			Results = found.Select(c => new CoverCandidateItem(c, ChooseAsync)).ToList();
			EmptyText = Results.Count == 0 ? string.Format(AppResources.CoverSearchNoResults, text) : null;
		}
		catch (OperationCanceledException) when (searching.IsCancellationRequested)
		{
			// Neue Suche gestartet oder Seite verlassen.
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
		{
			EmptyText = AppResources.CoverSearchFailed;
		}
		finally
		{
			if (_searching == searching)
			{
				IsSearching = false;
			}
		}
	}

	/// <summary>
	/// Beim Verlassen der Seite eine laufende Suche abbrechen.
	/// </summary>
	public void CancelSearch() => _searching?.Cancel();

	private async Task ChooseAsync(CoverCandidateItem item)
	{
		if (_apply is null || IsSaving
			|| !await Dialogs.ConfirmAsync(AppResources.CoverApplyTitle, _applyMessage, AppResources.CoverApplyAccept))
		{
			return;
		}

		IsSaving = true;
		try
		{
			CoverImage? cover;
			try
			{
				cover = await search.DownloadAsync(item.Candidate, images);
			}
			catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
			{
				cover = null;
			}

			if (cover is null)
			{
				await Dialogs.AlertAsync(AppResources.CoverNotSavedTitle, AppResources.CoverDownloadFailed);
				return;
			}

			if (await _apply(cover))
			{
				await Shell.Current.GoToAsync("..");
			}
		}
		finally
		{
			IsSaving = false;
		}
	}
}
