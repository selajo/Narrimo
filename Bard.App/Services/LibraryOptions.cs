using CommunityToolkit.Mvvm.Messaging;

namespace Bard.App.Services;

/// <summary>
/// Geht an die Bibliothek, wenn sich eine der <see cref="LibraryOptions"/> ändert, damit sie ihre Alben neu bildet.
/// </summary>
public sealed record LibraryOptionsChanged;

/// <summary>
/// Wie die lokale Bibliothek Titel zu Alben zusammenfasst – gespeichert in den Preferences.
/// </summary>
public static class LibraryOptions
{
	private const string MergeSinglesKey = "MergeSingles";

	/// <summary>
	/// Vorab-Singles im Ordner ihres Albums in dieses einsortieren (siehe LibraryGrouper.GroupAlbums).
	/// </summary>
	public static bool MergeSingles
	{
		get => Preferences.Get(MergeSinglesKey, false);
		set
		{
			if (value == MergeSingles)
			{
				return;
			}

			Preferences.Set(MergeSinglesKey, value);
			WeakReferenceMessenger.Default.Send(new LibraryOptionsChanged());
		}
	}
}
