namespace Bard.Core.Library;

/// <summary>
/// Liest Cover-Bilder, die neben den Audiodateien im Ordner liegen (z. B. "cover.jpg").
/// Android erlaubt das nur in einem Ordner, den man einmal über den Systemdialog freigegeben hat.
/// </summary>
public interface IFolderCovers
{
    /// <summary>
    /// Name des freigegebenen Ordners (z. B. "Audiobooks"); null, solange keiner freigegeben ist.
    /// </summary>
    string? GrantedFolderName { get; }

    /// <summary>
    /// Lässt einen Ordner auswählen und merkt sich die Freigabe dauerhaft. False, wenn abgebrochen wurde.
    /// </summary>
    Task<bool> PickFolderAsync();

    /// <summary>
    /// Ein Bild aus <paramref name="folder"/> als kleines Vorschaubild (JPEG), oder null, wenn es keins gibt
    /// oder der Ordner nicht im freigegebenen Bereich liegt.
    /// </summary>
    /// <param name="folder">Ordner relativ zum Speicher, z. B. "Audiobooks/Eragon 2/".</param>
    Task<byte[]?> GetCoverThumbnailAsync(string folder, int size, CancellationToken cancellationToken = default);
}
