using Bard.Core.Models;

namespace Bard.Core.Audiobooks;

/// <param name="Folder">Ordner relativ zum Speicher, z. B. "Audiobooks/Eragon 2/".</param>
public sealed record AudiobookFile(string Folder, string FileName, Track Track);

public static class AudiobookGrouper
{
    /// <summary>
    /// Fasst Dateien zu Hörbüchern zusammen: ein Ordner = ein Buch, Kapitel nach Dateiname sortiert.
    /// Liegt der Ordner in einem Unterordner (Audiobooks/Reihe/Buch/), wird der Unterordner zur Reihe.
    /// </summary>
    public static IReadOnlyList<Audiobook> Group(IEnumerable<AudiobookFile> files) =>
        files
            .GroupBy(f => f.Folder.Trim('/'))
            .Select(group =>
            {
                var segments = group.Key.Split('/', StringSplitOptions.RemoveEmptyEntries);
                var title = segments.Length > 0 ? segments[^1] : group.Key;
                var series = segments.Length >= 3 ? segments[^2] : null;
                var tracks = group
                    .OrderBy(f => f.FileName, NaturalStringComparer.Instance)
                    .Select(f => f.Track)
                    .ToList();
                return new Audiobook(group.Key, title, series, tracks);
            })
            .OrderBy(b => b.Series ?? b.Title, NaturalStringComparer.Instance)
            .ThenBy(b => b.Title, NaturalStringComparer.Instance)
            .ToList();
}
