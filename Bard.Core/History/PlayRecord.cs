using Bard.Core.Models;
using SQLite;

namespace Bard.Core.History;

/// <summary>
/// Eine Wiedergabe für den Jahresrückblick. Titel, Künstler usw. werden mitgespeichert,
/// damit der Rückblick auch dann noch stimmt, wenn die Datei längst gelöscht oder der Server weg ist.
/// </summary>
public sealed class PlayRecord
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    public string TrackId { get; set; } = "";

    public string Title { get; set; } = "";

    public string? Artist { get; set; }

    public string? Album { get; set; }

    public string? AlbumArtist { get; set; }

    public string? Genre { get; set; }

    /// <summary>
    /// Erscheinungsjahr laut Tags.
    /// </summary>
    public int? Year { get; set; }

    public TrackSource Source { get; set; }

    /// <summary>
    /// Kurz angespielt und dann zu einem anderen Titel gewechselt – zählt nicht als Wiedergabe,
    /// wird aber für "am häufigsten übersprungen" aufbewahrt.
    /// </summary>
    public bool Skipped { get; set; }

    /// <summary>
    /// Adresse der Datei bzw. des Streams; bei lokalen Dateien lässt sich daraus das Cover lesen.
    /// </summary>
    public string? StreamUri { get; set; }

    /// <summary>
    /// Cover-ID auf dem Subsonic-Server (die Cover-Adresse selbst enthält Zugangsdaten und wird nicht gespeichert).
    /// </summary>
    public string? CoverArtId { get; set; }

    /// <summary>
    /// Wann die Wiedergabe begonnen hat.
    /// </summary>
    [Indexed]
    public DateTime PlayedAtUtc { get; set; }

    /// <summary>
    /// Wie lange tatsächlich gehört wurde (ohne Pausen, Spulen zählt nicht mit).
    /// </summary>
    public long ListenedMs { get; set; }

    [Ignore]
    public TimeSpan Listened => TimeSpan.FromMilliseconds(ListenedMs);
}
