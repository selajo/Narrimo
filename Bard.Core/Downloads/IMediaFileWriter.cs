namespace Bard.Core.Downloads;

/// <summary>
/// Legt Dateien so ab, dass andere Apps sie sehen (Android: MediaStore, Ordner Music/).
/// </summary>
public interface IMediaFileWriter
{
    /// <param name="folder">Relativer Ordner, z. B. "Music/Bard/Spiritbox/Tsunami Sea/".</param>
    Task<Uri> SaveAsync(Stream content, string folder, string fileName, string mimeType, CancellationToken cancellationToken = default);

    /// <summary>
    /// Öffnet eine vorhandene Datei nur zum Lesen (suchbar).
    /// </summary>
    Stream OpenRead(Uri uri);

    /// <summary>
    /// Öffnet eine vorhandene Datei zum Lesen und Ändern (suchbar), z. B. um ein Cover nachzutragen.
    /// </summary>
    /// <exception cref="UnauthorizedAccessException">Die App darf die Datei nicht ändern, z. B. weil sie aus einer
    /// früheren Installation stammt; siehe <see cref="RequestWriteAccessAsync"/>.</exception>
    Stream OpenReadWrite(Uri uri);

    /// <summary>
    /// Lässt einmal für alle Dateien bestätigen, dass die App sie ändern darf (Android: Systemdialog).
    /// </summary>
    /// <returns>True, wenn zugestimmt wurde.</returns>
    Task<bool> RequestWriteAccessAsync(IReadOnlyList<Uri> uris);

    /// <summary>
    /// False, wenn die Datei inzwischen gelöscht wurde.
    /// </summary>
    bool Exists(Uri uri);

    /// <summary>
    /// Löscht die Datei. Ist sie schon weg, passiert nichts.
    /// </summary>
    Task DeleteAsync(Uri uri);
}
