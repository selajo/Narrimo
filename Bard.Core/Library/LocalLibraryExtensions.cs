using Bard.Core.Models;

namespace Bard.Core.Library;

public static class LocalLibraryExtensions
{
    /// <summary>
    /// Cover des ersten Titels, in dem eins eingebettet ist. Nicht jede Datei eines Albums hat eins,
    /// z. B. wenn die Titel aus verschiedenen Quellen stammen.
    /// </summary>
    public static async Task<byte[]?> GetAlbumCoverAsync(this ILocalLibrary library, IEnumerable<Track> tracks, int size, CancellationToken cancellationToken = default)
    {
        foreach (var track in tracks)
        {
            if (await library.GetCoverThumbnailAsync(track, size, cancellationToken) is { } cover)
            {
                return cover;
            }
        }

        return null;
    }
}
