using Bard.Core.Models;

namespace Bard.Core.Downloads;

public interface IDownloadService
{
    /// <summary>
    /// Lädt einen Titel herunter und gibt die lokale Datei-URI zurück.
    /// </summary>
    Task<Uri> DownloadAsync(Track track, IProgress<double>? progress = null, CancellationToken cancellationToken = default);

    bool IsDownloaded(string trackId);
}
