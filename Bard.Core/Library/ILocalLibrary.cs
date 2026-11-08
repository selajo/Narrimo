using Bard.Core.Models;

namespace Bard.Core.Library;

/// <summary>
/// Liefert die Musik, die auf dem Gerät liegt (Android: MediaStore).
/// </summary>
public interface ILocalLibrary
{
    Task<IReadOnlyList<Track>> GetTracksAsync(CancellationToken cancellationToken = default);
}
