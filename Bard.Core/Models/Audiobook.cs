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

    /// <summary>
    /// Anteil (0 bis 1) des ganzen Buchs, der bis zu dieser Stelle gehört ist.
    /// </summary>
    public double FractionAt(int trackIndex, TimeSpan position) =>
        Duration > TimeSpan.Zero ? Math.Clamp(ElapsedAt(trackIndex, position) / Duration, 0, 1) : 0;

    /// <summary>
    /// Umkehrung von <see cref="FractionAt"/>: In welchem Kapitel und an welcher Stelle liegt dieser Anteil des Buchs?
    /// </summary>
    public (int TrackIndex, TimeSpan Position) PositionAt(double fraction)
    {
        var target = Duration * Math.Clamp(fraction, 0, 1);
        for (var i = 0; i < Tracks.Count; i++)
        {
            var length = Tracks[i].Duration ?? TimeSpan.Zero;
            if (target < length || i == Tracks.Count - 1)
            {
                return (i, target < length ? target : length);
            }

            target -= length;
        }

        return (0, TimeSpan.Zero);
    }

    /// <summary>
    /// Z. B. "37 % · Kapitel 12/162 · noch 8 h 5 min".
    /// </summary>
    public string DescribeProgress(int trackIndex, TimeSpan position)
    {
        var remaining = Duration - ElapsedAt(trackIndex, position);
        var percent = (int)(FractionAt(trackIndex, position) * 100);
        return $"{percent} % · Kapitel {trackIndex + 1}/{Tracks.Count} · noch {FormatDuration(remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining)}";
    }

    /// <summary>
    /// "8 h 5 min" bzw. "42 min".
    /// </summary>
    public static string FormatDuration(TimeSpan duration) =>
        duration.TotalHours >= 1 ? $"{(int)duration.TotalHours} h {duration.Minutes} min" : $"{duration.Minutes} min";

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
