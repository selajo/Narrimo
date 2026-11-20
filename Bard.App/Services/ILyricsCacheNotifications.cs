using Bard.Core.Lyrics;

namespace Bard.App.Services;

/// <summary>
/// Zeigt außerhalb der App an, dass im Hintergrund Songtexte für Downloads gesucht werden
/// (Android: Benachrichtigung mit Fortschrittsbalken, am Ende das Ergebnis).
/// </summary>
public interface ILyricsCacheNotifications
{
	void ShowProgress(LyricsCacheResult progress);

	void ShowResult(LyricsCacheResult result);
}
