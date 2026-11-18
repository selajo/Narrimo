namespace Bard.Core.Downloads;

/// <summary>
/// Legt Dateien so ab, dass andere Apps sie sehen (Android: MediaStore, Ordner Music/).
/// </summary>
public interface IMediaFileWriter
{
    /// <param name="folder">Relativer Ordner, z. B. "Music/Bard/Spiritbox/Tsunami Sea/".</param>
    Task<Uri> SaveAsync(Stream content, string folder, string fileName, string mimeType, CancellationToken cancellationToken = default);

    /// <summary>
    /// False, wenn die Datei inzwischen gelöscht wurde.
    /// </summary>
    bool Exists(Uri uri);

    /// <summary>
    /// Löscht die Datei. Ist sie schon weg, passiert nichts.
    /// </summary>
    Task DeleteAsync(Uri uri);
}
