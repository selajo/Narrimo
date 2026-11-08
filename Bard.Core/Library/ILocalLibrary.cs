using Bard.Core.Models;

namespace Bard.Core.Library;

/// <summary>
/// Liefert die Musik, die auf dem Gerät liegt (Android: MediaStore).
/// </summary>
public interface ILocalLibrary
{
    /// <summary>
    /// Fragt bei Bedarf die Berechtigung zum Lesen der Musik an. Gibt false zurück, wenn sie verweigert wurde.
    /// </summary>
    Task<bool> RequestAccessAsync();

    Task<IReadOnlyList<Track>> GetTracksAsync(CancellationToken cancellationToken = default);
}
