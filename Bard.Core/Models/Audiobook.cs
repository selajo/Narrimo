namespace Bard.Core.Models;

/// <summary>
/// Ein Hörbuch: ein Ordner mit Kapiteln (Dateien) in Abspielreihenfolge.
/// </summary>
public sealed record Audiobook(string Id, string Title, string? Series, IReadOnlyList<Track> Tracks)
{
    public TimeSpan Duration => Tracks.Aggregate(TimeSpan.Zero, (sum, t) => sum + (t.Duration ?? TimeSpan.Zero));

    /// <summary>
    /// Bisher gehörte Zeit, wenn man in Kapitel <paramref name="trackIndex"/> bei <paramref name="position"/> steht.
    /// </summary>
    public TimeSpan ElapsedAt(int trackIndex, TimeSpan position) =>
        Tracks.Take(trackIndex).Aggregate(TimeSpan.Zero, (sum, t) => sum + (t.Duration ?? TimeSpan.Zero)) + position;

    public int IndexOfTrack(string trackId)
    {
        for (var i = 0; i < Tracks.Count; i++)
        {
            if (Tracks[i].Id == trackId)
            {
                return i;
            }
        }

        return -1;
    }
}
