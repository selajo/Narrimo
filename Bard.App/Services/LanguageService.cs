using System.Globalization;
using Bard.App.Resources.Strings;
using Bard.Core.Library;

namespace Bard.App.Services;

/// <summary>
/// Sprache der App: wie das System, Deutsch oder Englisch – gespeichert in den Preferences und beim Start angewendet.
/// Die Texte stehen in Resources/Strings/AppResources*.resx; Englisch ist der Rückfall für alle anderen Sprachen.
/// </summary>
public static class LanguageService
{
	public const string FollowSystem = "";
	public const string German = "de";
	public const string English = "en";

	private const string LanguageKey = "Language";

	// Beim ersten Zugriff festgehalten, also bevor Apply die Kultur überschreibt.
	private static readonly CultureInfo SystemCulture = CultureInfo.CurrentCulture;
	private static readonly CultureInfo SystemUICulture = CultureInfo.CurrentUICulture;

	/// <summary>
	/// <see cref="FollowSystem"/>, <see cref="German"/> oder <see cref="English"/>.
	/// </summary>
	public static string Current => Preferences.Get(LanguageKey, FollowSystem);

	/// <summary>
	/// Speichert und wendet an. Bereits angezeigte Seiten behalten ihre Texte; dafür baut der Aufrufer die Oberfläche neu auf.
	/// </summary>
	public static void Set(string language)
	{
		Preferences.Set(LanguageKey, language);
		Apply();
	}

	/// <summary>
	/// Für Monats- und Tagesnamen mitten im Text: in der Sprache der Texte, auch wenn das Gerät eine dritte Sprache hat
	/// (Französisch auf dem Gerät → englische Texte → englische Monatsnamen).
	/// </summary>
	public static CultureInfo TextCulture
	{
		get
		{
			var language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == German ? German : English;
			return CultureInfo.CurrentCulture.TwoLetterISOLanguageName == language ? CultureInfo.CurrentCulture : CultureInfo.GetCultureInfo(language);
		}
	}

	public static void Apply()
	{
		var (culture, uiCulture) = Current == FollowSystem ? (SystemCulture, SystemUICulture) : Cultures(Current);

		// Die Default-Werte gelten auch für Hintergrund-Threads (z. B. Download-Benachrichtigungen).
		CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = culture;
		CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = uiCulture;

		LibraryGrouper.UnknownAlbum = AppResources.UnknownAlbum;
		LibraryGrouper.UnknownArtist = AppResources.UnknownArtist;
		LibraryGrouper.VariousArtists = AppResources.VariousArtists;
	}

	/// <summary>
	/// Zahlen und Uhrzeiten möglichst weiter wie in der Region des Geräts (Englisch auf einem deutschen Handy: "en-DE",
	/// also 24-Stunden-Uhr und Dezimalkomma), Texte in der gewählten Sprache.
	/// </summary>
	private static (CultureInfo Culture, CultureInfo UICulture) Cultures(string language)
	{
		if (SystemCulture.TwoLetterISOLanguageName == language)
		{
			return (SystemCulture, SystemCulture);
		}

		var culture = CultureInfo.GetCultureInfo(language);
		try
		{
			var region = new RegionInfo(SystemCulture.Name).TwoLetterISORegionName;
			culture = CultureInfo.GetCultureInfo($"{language}-{region}");
		}
		catch (ArgumentException)
		{
			// Keine Region (z. B. neutrale Kultur) oder die Kombination gibt es nicht: dann die reine Sprache.
		}

		return (culture, CultureInfo.GetCultureInfo(language));
	}
}
