namespace Bard.Core.Models;

public enum TrackSource
{
    Local,
    Subsonic,
    Downloaded,
}

/// <summary>
/// Ein abspielbarer Titel – egal ob lokale Datei, Subsonic-Stream oder Download.
/// Für den Player zählt nur <see cref="StreamUri"/>.
/// </summary>
public sealed record Track(
    string Id,
    string Title,
    string? Artist,
    string? Album,
    TimeSpan? Duration,
    Uri StreamUri,
    TrackSource Source,
    Uri? CoverUri = null);
