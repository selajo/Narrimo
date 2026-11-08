using SQLite;

namespace Bard.Core.Audiobooks;

/// <summary>
/// Wo man in einem Hörbuch zuletzt war. Ein Hörbuch kann aus mehreren Dateien bestehen,
/// deshalb wird neben der Position auch der aktuelle Titel gespeichert.
/// </summary>
public sealed class AudiobookProgress
{
    [PrimaryKey]
    public string BookId { get; set; } = "";

    public string TrackId { get; set; } = "";

    public long PositionMs { get; set; }

    public DateTime UpdatedAtUtc { get; set; }

    [Ignore]
    public TimeSpan Position => TimeSpan.FromMilliseconds(PositionMs);
}
