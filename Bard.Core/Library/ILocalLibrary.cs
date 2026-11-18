using Bard.Core.Models;

namespace Bard.Core.Library;

/// <summary>
/// Liefert die Musik und Hörbücher, die auf dem Gerät liegen (Android: MediaStore).
/// </summary>
public interface ILocalLibrary
{
    /// <summary>
    /// Fragt bei Bedarf die Berechtigung zum Lesen der Musik an. Gibt false zurück, wenn sie verweigert wurde.
    /// </summary>
    Task<bool> RequestAccessAsync();

    Task<IReadOnlyList<Track>> GetTracksAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Audiobook>> GetAudiobooksAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// In die Datei eingebettetes Cover als kleines Vorschaubild (JPEG), oder null, wenn es keins gibt.
    /// </summary>
    Task<byte[]?> GetCoverThumbnailAsync(Track track, int size, CancellationToken cancellationToken = default);
}
