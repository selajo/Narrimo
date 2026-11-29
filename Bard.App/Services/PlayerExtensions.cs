using Bard.App.Resources.Strings;
using Bard.Core.Models;
using Bard.Core.Playback;

namespace Bard.App.Services;

public static class PlayerExtensions
{
	/// <summary>
	/// "Als Nächstes abspielen" aus einem Menü: reiht den Titel ein und bestätigt das mit einem kurzen Hinweis,
	/// weil sich sonst sichtbar nichts tut.
	/// </summary>
	public static async Task PlayNextWithHintAsync(this IPlayer player, Track track)
	{
		await player.PlayNextAsync(track);
		await PlaylistService.ToastAsync(string.Format(AppResources.QueuedPlayNext, track.Title));
	}
}
