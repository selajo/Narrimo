namespace Bard.Core.Models;

public enum TrackSource
{
    Local,
    Subsonic,
    Downloaded,
}

/// <summary>
/// Ein abspielbarer Titel – egal ob lokale Datei, Subsonic-Stream oder Download.
/// Für den Player zählt nur <see cref="StreamUri"/>. <see cref="Folder"/> ist bei lokalen Dateien
/// der Ordner relativ zum Speicher (z. B. "Music/Bard/Spiritbox/Tsunami Sea/").
/// <see cref="AlbumArtist"/>, <see cref="TrackNumber"/> und <see cref="DiscNumber"/> braucht nur die lokale Bibliothek,
/// um Titel zu Alben zusammenzufassen. <see cref="Genre"/> und <see cref="Year"/> (Erscheinungsjahr) zählt der Jahresrückblick.
/// <see cref="SizeBytes"/> kennt nur die lokale Bibliothek (für die Download-Übersicht), ebenso <see cref="FileName"/>
/// (für die Reihenfolge zusammengeführter Alben).
/// </summary>
public sealed record Track(
    string Id,
    string Title,
    string? Artist,
    string? Album,
    TimeSpan? Duration,
    Uri StreamUri,
    TrackSource Source,
    Uri? CoverUri = null,
    string? Folder = null,
    string? AlbumArtist = null,
    int? TrackNumber = null,
    int? DiscNumber = null,
    string? Genre = null,
    int? Year = null,
    long? SizeBytes = null,
    string? FileName = null);
