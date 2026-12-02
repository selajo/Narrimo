using Bard.Core.Downloads;

namespace Bard.Core.Library;

/// <summary>
/// Bettet ein selbst ausgesuchtes Cover in Dateien auf dem Gerät ein (z. B. alle Titel eines lokalen Albums)
/// und ersetzt dabei ein vorhandenes. Fremde Dateien darf die App erst nach einer Rückfrage ändern;
/// gefragt wird einmal für alle zusammen.
/// </summary>
public sealed class LocalCoverWriter(IMediaFileWriter writer)
{
    /// <returns>Wie viele Dateien das Cover jetzt haben und wie viele die App nicht ändern durfte.
    /// Dateien in unbekanntem Format zählen bei keinem von beiden.</returns>
    public async Task<CoverRepairResult> EmbedAsync(IReadOnlyList<Uri> files, CoverImage cover, CancellationToken cancellationToken = default)
    {
        var embedded = 0;
        var denied = new List<Uri>();
        foreach (var uri in files)
        {
            switch (await TryEmbedAsync(uri, cover, cancellationToken))
            {
                case true:
                    embedded++;
                    break;
                case null:
                    denied.Add(uri);
                    break;
            }
        }

        if (denied.Count > 0 && await writer.RequestWriteAccessAsync([.. denied]))
        {
            foreach (var uri in denied.ToList())
            {
                switch (await TryEmbedAsync(uri, cover, cancellationToken))
                {
                    case true:
                        embedded++;
                        denied.Remove(uri);
                        break;
                    case false:
                        denied.Remove(uri);
                        break;
                }
            }
        }

        return new CoverRepairResult(embedded, denied.Count);
    }

    /// <returns>True, wenn das Cover eingebettet wurde; null, wenn die App die Datei nicht ändern darf.</returns>
    private Task<bool?> TryEmbedAsync(Uri uri, CoverImage cover, CancellationToken cancellationToken) =>
        Task.Run<bool?>(
            () =>
            {
                try
                {
                    using var audio = writer.OpenReadWrite(uri);
                    return CoverEmbedder.Embed(audio, cover, replace: true);
                }
                catch (UnauthorizedAccessException)
                {
                    return null;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {                    // Format unbekannt, Datei nicht lesbar oder inzwischen gelöscht.
                    return false;
                }
            },
            cancellationToken);
}
